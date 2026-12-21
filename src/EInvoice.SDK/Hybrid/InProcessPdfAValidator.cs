namespace EInvoice.SDK.Hybrid;

/// <summary>Connect a trusted in-process PDF/A-3 validation engine. Absence and engine failures fail closed.</summary>
public sealed class InProcessPdfAValidator(Func<Stream, bool>? validatePdfA3 = null) : IPdfAValidator
{
    public PdfAValidationResult Validate(byte[] pdf)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        if (validatePdfA3 is null)
            return new(false, false, ["No in-process PDF/A-3 validator is configured."]);
        try
        {
            using var source = new MemoryStream(pdf, writable: false);
            return validatePdfA3(source) ? new(true, true, []) : new(true, false, ["PDF/A-3 validation failed."]);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException or StackOverflowException))
        {
            return new(false, false, [$"PDF/A-3 validation could not complete ({ex.GetType().Name})."]);
        }
    }
}
