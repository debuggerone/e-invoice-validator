// The official engine owns scenario order, fallback, levels and acceptance.
// Run only the two pinned upstream distributions, from a private per-request copy.
using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace EInvoice.KoSIT;

public sealed record KositAssessment(string Scenario, bool Accepted, byte[] Xml, string Html);

public sealed class KositValidator(string java, string jar, string configurationZip, string privateWorkRoot)
{
    public const string ValidatorSha256 = "799e64befca97d4080e03608c80b85dd5a5ecc5f4ae4f35d1116ec2855b9a7c9";
    public const string ConfigurationSha256 = "2530cd107c414511c5d0462ec10f886910395abfca820db82e83d70bf01221a8";
    private static readonly XNamespace Report = "http://www.xoev.de/de/validator/varl/1";
    private static readonly XNamespace Scenario = "http://www.xoev.de/de/validator/framework/1/scenarios";
    private readonly SemaphoreSlim capacity = new(1, 1);

    private static void CopyVerified(string source, string destination, string expected)
    {
        using var input = File.OpenRead(source);
        if (input.Length > 150_000_000) throw new InvalidDataException("Unexpected KoSIT distribution size.");
        using var file = File.Open(destination, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        input.CopyTo(file);
        file.Position = 0;
        if (Convert.ToHexStringLower(SHA256.HashData(file)) != expected)
            throw new InvalidDataException("Unsupported KoSIT distribution. Check the pinned JAR and configuration archive.");
    }

    public async Task<KositAssessment> ValidateAsync(byte[] xml, CancellationToken cancellation = default)
    {
        if (xml.Length is 0 or > 8_000_000) throw new InvalidDataException("Invalid KoSIT input size.");
        if (!Path.IsPathFullyQualified(java) || !Path.IsPathFullyQualified(privateWorkRoot))
            throw new ArgumentException("Absolute Java and work paths required.");
        var bytes = xml.ToArray();
        using (var source = XmlReader.Create(new MemoryStream(bytes, false), Settings(8_000_000)))
            while (source.Read()) if (source.Depth > 128) throw new InvalidDataException("Invoice exceeds depth limit.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(90));
        await capacity.WaitAsync(timeout.Token);
        var work = Path.Combine(privateWorkRoot, Guid.NewGuid().ToString("N"));
        try
        {
            if (OperatingSystem.IsWindows()) Directory.CreateDirectory(work);
            else Directory.CreateDirectory(work, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            string Local(string name) => Path.Combine(work, name);
            CopyVerified(jar, Local("validator.jar"), ValidatorSha256);
            CopyVerified(configurationZip, Local("configuration.zip"), ConfigurationSha256);
            ZipFile.ExtractToDirectory(Local("configuration.zip"), Local("config"));
            await File.WriteAllBytesAsync(Local("invoice.xml"), bytes, timeout.Token);
            var start = new ProcessStartInfo(java)
            {
                UseShellExecute = false, WorkingDirectory = work, RedirectStandardOutput = true, RedirectStandardError = true
            };
            start.Environment.Clear();
            if (OperatingSystem.IsWindows()) start.Environment["SystemRoot"] = Environment.GetEnvironmentVariable("SystemRoot");
            foreach (var arg in new[] { "-Xmx512m", "-Djava.io.tmpdir=" + work, "-Djavax.xml.accessExternalDTD=",
                "-Djavax.xml.accessExternalSchema=file", "-Djavax.xml.accessExternalStylesheet=file",
                "-jar", Local("validator.jar"), "-s", Local("config/scenarios.xml"), "-r", Local("config"),
                "-o", work, Local("invoice.xml") })
                start.ArgumentList.Add(arg);
            using var process = Process.Start(start) ?? throw new IOException("Unable to start KoSIT.");
            try
            {
                await Task.WhenAll(process.StandardOutput.BaseStream.CopyToAsync(Stream.Null, timeout.Token),
                    process.StandardError.BaseStream.CopyToAsync(Stream.Null, timeout.Token), process.WaitForExitAsync(timeout.Token));
            }
            finally
            {
                if (!process.HasExited) { process.Kill(true); await process.WaitForExitAsync(CancellationToken.None); }
            }
            var report = Local("invoice-report.xml");
            if (!File.Exists(report) || new FileInfo(report).Length > 32_000_000)
                throw new InvalidDataException("Missing or oversized KoSIT report.");
            return Assess(await File.ReadAllBytesAsync(report, timeout.Token), process.ExitCode);
        }
        finally
        {
            try { if (Directory.Exists(work)) Directory.Delete(work, true); }
            finally { capacity.Release(); }
        }
    }

    private static XmlReaderSettings Settings(long limit) => new()
    {
        DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = limit
    };

    private static KositAssessment Assess(byte[] bytes, int exit)
    {
        using var reader = XmlReader.Create(new MemoryStream(bytes, false), Settings(32_000_000));
        var root = XDocument.Load(reader).Root;
        if (root?.Name != Report + "report") throw new InvalidDataException("Unexpected KoSIT report.");
        var assessment = root.Elements(Report + "assessment").Single();
        bool accepted = assessment.Element(Report + "accept") != null;
        if (accepted == (assessment.Element(Report + "reject") != null) || exit != (accepted ? 0 : 1))
            throw new InvalidDataException("KoSIT assessment conflicts with the process result.");
        var definition = root.Element(Report + "scenarioMatched")?.Element(Scenario + "scenario");
        var name = definition?.Element(Scenario + "name")?.Value.Trim() ??
            (root.Element(Report + "noScenarioMatched") != null && !accepted ? "No scenario matched" :
                throw new InvalidDataException("Unsupported scenario report."));
        var levels = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var level in definition?.Descendants(Scenario + "customLevel") ?? [])
            foreach (var rule in level.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                levels[rule] = level.Attribute("level")!.Value;
        var html = new StringBuilder("<!doctype html><meta charset=utf-8><title>KoSIT</title><h1>")
            .Append(WebUtility.HtmlEncode(name)).Append("</h1><p>").Append(accepted ? "Accepted" : "Rejected")
            .Append("</p><table><tr><th>Rule</th><th>Level</th><th>Finding</th></tr>");
        foreach (var msg in root.Descendants(Report + "message"))
        {
            var code = (string?)msg.Attribute("code") ?? "";
            if (code == "PROCESSING_ERROR") throw new InvalidDataException("KoSIT processing failed.");
            var level = levels.GetValueOrDefault(code) ?? (string?)msg.Attribute("level");
            html.Append("<tr><td>").Append(WebUtility.HtmlEncode(code)).Append("</td><td>")
                .Append(WebUtility.HtmlEncode(level)).Append("</td><td>").Append(WebUtility.HtmlEncode(msg.Value)).Append("</td></tr>");
        }
        return new(name, accepted, bytes, html.Append("</table>").ToString());
    }
}
