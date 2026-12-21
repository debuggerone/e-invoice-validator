using System.Text.Json;
using EInvoice.SDK;
using EInvoice.SDK.Provisioning;
using EInvoice.SDK.Persistence;
using EInvoice.SDK.RuleUpdates;
using EInvoice.Validation;
using static IssuanceContext;

internal static class InstallationCommand
{
    internal static int? Run(string[] args)
    {
        if (args.Length == 4 && args[0] == "provision-offline")
        {
            var installed = OfflineAssetInstaller.Install(args[1], args[2], args[3]);
            Console.WriteLine(JsonSerializer.Serialize(new { outcome = "installed", destination = installed.Destination, fileCount = installed.FileCount, rulePackages = installed.RulePackages }));
            return 0;
        }
        if (args.Length == 2 && args[0] == "doctor")
        {
            var trust = IssuanceTrust(args[1]);
            if (CliSharedRules.ActivationConfigured() && trust.PublicKey is null)
                throw new InvalidOperationException("Activated rule discovery requires signed rule trust.");
            var package = trust.PublicKey is null ? PortableRulePackage.LoadWithIdentity(args[1]) :
                new SignedRuleTrust(Convert.FromBase64String(trust.PublicKey), Convert.FromBase64String(trust.Signature!)).LoadWithIdentity(args[1]);
            var sdk = new EInvoiceSdk(package.Registry);
            var activated = CliSharedRules.ActivationConfigured();
            var active = activated ? CliSharedCapture(args[1], package.Version).Active ??
                throw new InvalidOperationException("The active rule authorization is unavailable.") : null;
            var profiles = active is null ? sdk.AvailableProfileRegistrations :
                new[] { new ProfileRuleRegistration(active.Authorization.Profile, active.Authorization.Version, false) };
            var worker = ValidationWorker();
            var capabilities = sdk.GetCapabilities();
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                jsonContractVersions = capabilities.JsonContractVersions,
                xmlSyntaxes = capabilities.InvoiceSyntaxes,
                inputFormats = capabilities.InputFormats.Append("edifact"),
                outputFormats = capabilities.OutputFormats.Append("edifact"),
                profiles = profiles.Select(p => new { syntax = p.Identity.Syntax.ToString(), specificationId = p.Identity.SpecificationId,
                    processId = p.Identity.ProcessId, version = p.Version, ignoreProcessId = p.IgnoreProcessId }),
                profileSnapshot = active is null ? "startup" : "authorized-active",
                ruleManifestSha256 = active?.Authorization.ManifestSha256,
                ruleActivationSequence = active?.Authorization.Sequence,
                validationWorkerConfigured = !string.IsNullOrWhiteSpace(worker) && Path.IsPathFullyQualified(worker) && File.Exists(worker),
                signedRuleTrustConfigured = trust.PublicKey is not null,
                activationAuthorized = activated,
                hybridIssuanceRequiresCallerAssets = true,
                existingPdfConversionRequiresCallerTools = true,
                existingPdfEmbeddingRequiresCallerTools = true,
                pdfA3Levels = capabilities.PdfA3Levels,
                hybridJurisdictions = capabilities.HybridJurisdictions,
                hybridHtmlRenderingConfigured = ConfiguredAbsolutePath("EINVOICE_QPDF_PATH") &&
                    ConfiguredAbsolutePath("EINVOICE_VERAPDF_PATH") && ConfiguredAbsolutePath("EINVOICE_HYBRID_WORK_PATH"),
                pdfTools = new
                {
                    qpdf = ConfiguredFile("EINVOICE_QPDF_PATH"),
                    veraPdf = ConfiguredFile("EINVOICE_VERAPDF_PATH"),
                    ghostscript = ConfiguredFile("EINVOICE_GHOSTSCRIPT_PATH"),
                    pdfText = ConfiguredFile("EINVOICE_PDFTOTEXT_PATH"),
                    icc = ConfiguredFile("EINVOICE_HYBRID_ICC_PATH"),
                    font = ConfiguredFile("EINVOICE_HYBRID_FONT_PATH"),
                    workDirectory = ConfiguredDirectory("EINVOICE_HYBRID_WORK_PATH")
                },
                probesExecuted = false,
                batchXmlIssuance = true,
                sharedIdempotencyAvailable = true,
                offlineAssetProvisioning = true,
                offlineRuntimeProfiles = true,
                htmlRendering = true,
                supervisedErpCommands = true,
                transport = Array.Empty<string>()
            }));
            return 0;
        }
        return null;
    }
}
