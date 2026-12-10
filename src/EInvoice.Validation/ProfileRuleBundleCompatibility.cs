// Preserves compatibility with the original rule bundle record API.

using System.Xml.Schema;

namespace EInvoice.Validation;

// Keep constructors and deconstruction available to clients compiled against the original records.
public sealed partial record ProfileRuleBundle
{
    public ProfileRuleBundle(
        ProfileIdentity Identity,
        string Version,
        XmlSchemaSet Schemas,
        IReadOnlyList<string> Stylesheets,
        bool IgnoreProcessId,
        IReadOnlyDictionary<string, string>? SeverityOverrides)
        : this(Identity, Version, Schemas, Stylesheets, IgnoreProcessId, SeverityOverrides, StylesheetAssets: null) { }

    public void Deconstruct(
        out ProfileIdentity Identity,
        out string Version,
        out XmlSchemaSet Schemas,
        out IReadOnlyList<string> Stylesheets,
        out bool IgnoreProcessId,
        out IReadOnlyDictionary<string, string>? SeverityOverrides)
    {
        Identity = this.Identity;
        Version = this.Version;
        Schemas = this.Schemas;
        Stylesheets = this.Stylesheets;
        IgnoreProcessId = this.IgnoreProcessId;
        SeverityOverrides = this.SeverityOverrides;
    }
}
