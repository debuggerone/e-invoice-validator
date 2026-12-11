using EInvoice.Validation;

namespace EInvoice.Testing;

/// <summary>Expected outcome for one caller-supplied validation case.</summary>
public enum ExpectedValidationOutcome { Valid, Rejected, Incomplete }

/// <summary>Test data remains owned and licensed by the caller.</summary>
public sealed record ValidationCase(string Id, byte[] Xml, ExpectedValidationOutcome Expected);

/// <summary>A case result without invoice contents or exception messages.</summary>
public sealed record ValidationCaseResult(string Id, ExpectedValidationOutcome Expected, ExpectedValidationOutcome? Actual, bool Matches, string? Error);

/// <summary>Runs bounded caller-supplied cases through a caller-supplied validator.</summary>
public static class ValidationCaseRunner
{
    public static IReadOnlyList<ValidationCaseResult> Run(IReadOnlyList<ValidationCase> cases, Func<byte[], Result> validate,
        int maxCases = 1000, long maxTotalBytes = 100_000_000)
    {
        ArgumentNullException.ThrowIfNull(cases);
        ArgumentNullException.ThrowIfNull(validate);
        if (maxCases is < 1 or > 10_000) throw new ArgumentOutOfRangeException(nameof(maxCases));
        if (maxTotalBytes is < 1 or > 100_000_000) throw new ArgumentOutOfRangeException(nameof(maxTotalBytes));
        if (cases.Count > maxCases) throw new ArgumentException("Case count exceeds the configured limit.", nameof(cases));
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var captured = new List<ValidationCase>(cases.Count);
        long total = 0;
        foreach (var item in cases)
        {
            ArgumentNullException.ThrowIfNull(item);
            if (string.IsNullOrWhiteSpace(item.Id) || item.Id.Length > 256 || !ids.Add(item.Id) || item.Xml is null ||
                item.Xml.Length > XmlInputLimits.HardMaxBytes || !Enum.IsDefined(item.Expected))
                throw new ArgumentException("A case has an invalid identifier, document or expectation.", nameof(cases));
            total += item.Xml.Length;
            if (total > maxTotalBytes) throw new ArgumentException("Case documents exceed the total byte budget.", nameof(cases));
            captured.Add(item with { Xml = (byte[])item.Xml.Clone() });
        }
        var results = new List<ValidationCaseResult>(captured.Count);
        foreach (var item in captured)
        {
            try
            {
                var result = validate(item.Xml);
                if (result is null) { results.Add(new(item.Id, item.Expected, null, false, "Validator returned no result.")); continue; }
                var actual = result.Outcome switch
                {
                    "valid" => ExpectedValidationOutcome.Valid,
                    "rejected" => ExpectedValidationOutcome.Rejected,
                    _ => ExpectedValidationOutcome.Incomplete
                };
                results.Add(new(item.Id, item.Expected, actual, actual == item.Expected, null));
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException or StackOverflowException))
            {
                results.Add(new(item.Id, item.Expected, null, false, "Validation could not be completed."));
            }
        }
        return results.AsReadOnly();
    }
}
