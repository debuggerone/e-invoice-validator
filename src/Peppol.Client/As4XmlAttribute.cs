// Creates stable namespace-qualified attributes before XML signature calculation.

using System.Xml;

namespace Peppol.Client;

internal static class As4XmlAttribute
{
    private const string Xmlns = "http://www.w3.org/2000/xmlns/";

    public static void Set(XmlElement element, string prefix, string localName, string namespaceUri, string value)
    {
        var document = element.OwnerDocument ?? throw new InvalidOperationException("Element has no owner document.");
        var declaration = document.CreateAttribute("xmlns", prefix, Xmlns);
        declaration.Value = namespaceUri;
        element.SetAttributeNode(declaration);
        var attribute = document.CreateAttribute(prefix, localName, namespaceUri);
        attribute.Value = value;
        element.SetAttributeNode(attribute);
    }
}
