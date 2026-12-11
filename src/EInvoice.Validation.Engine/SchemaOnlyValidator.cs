using System.Xml.Linq;
using System.Xml.Schema;

namespace EInvoice.Validation;

/// <summary>Schema validation only; no invoice business rules are evaluated.</summary>
public sealed record SchemaOnlyResult(bool Complete, bool SchemaConformant, IReadOnlyList<Issue> Issues);

/// <summary>Runs the bounded XML Schema portion of the validation engine without a Schematron provider.</summary>
public sealed class SchemaOnlyValidator
{
    private readonly Validator validator;

    public SchemaOnlyValidator(XmlInputLimits? inputLimits = null, DiagnosticLimits? diagnosticLimits = null) =>
        validator = new Validator(new NoBusinessRules(), diagnosticLimits, inputLimits ?? new XmlInputLimits());

    /// <remarks>The caller supplies trusted schemas. A conformant result covers XML Schema only.</remarks>
    public SchemaOnlyResult Check(byte[] xml, XmlSchemaSet schemas)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(schemas);
        var result = validator.Validate(xml, schemas, ["schema-only"]);
        return result.RejectedDuringSchema ? new(true, false, result.Issues) :
            result.Complete ? new(true, result.IsValid, result.Issues) : new(false, false, result.Issues);
    }

    private sealed class NoBusinessRules : ISchematron
    {
        public XDocument Evaluate(byte[] xml, string trustedStylesheet) =>
            new(new XElement(XName.Get("schematron-output", "http://purl.oclc.org/dsdl/svrl")));
    }
}
