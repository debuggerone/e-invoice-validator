using System.Xml.Linq;

namespace EInvoice.Validation;

// Only the built-in engine receives package-owned immutable snapshots directly.
internal interface IBoundedSchematron
{
    XDocument EvaluateForValidation(byte[] xml, string stylesheet, IReadOnlyDictionary<string, string>? assets, int findingLimit);
    XDocument EvaluateForValidationSnapshot(byte[] xml, string stylesheet, IReadOnlyDictionary<string, byte[]> assets, int findingLimit);
}
