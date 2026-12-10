// Checks exclusive canonicalization of inherited inclusive namespaces.

using System.Reflection;
using System.Text;
using System.Xml;
using Peppol.Client;
using Xunit;

namespace Peppol.Client.Tests;

public sealed class As4CanonicalizationTests
{
    [Fact]
    public void IncludesRequestedNamespaceInheritedFromAncestor()
    {
        var document = new XmlDocument { PreserveWhitespace = true };
        document.LoadXml("<r xmlns:e='urn:e' xmlns:p='urn:inherited' xmlns:ds='http://www.w3.org/2000/09/xmldsig#' xmlns:ec='http://www.w3.org/2001/10/xml-exc-c14n#'><e:Messaging><e:Test>ok</e:Test></e:Messaging><ds:Transform><ec:InclusiveNamespaces PrefixList='p'/></ds:Transform></r>");
        var message = (XmlElement)document.GetElementsByTagName("Messaging", "urn:e")[0]!;
        var method = (XmlElement)document.GetElementsByTagName("Transform", "http://www.w3.org/2000/09/xmldsig#")[0]!;
        var canonicalize = typeof(As4SignedMessageVerifier).GetMethod("Canonicalize", BindingFlags.NonPublic | BindingFlags.Static)!;
        using var output = (Stream)canonicalize.Invoke(null, [message, method])!;
        using var reader = new StreamReader(output, Encoding.UTF8);
        Assert.Equal("<e:Messaging xmlns:e=\"urn:e\" xmlns:p=\"urn:inherited\"><e:Test>ok</e:Test></e:Messaging>", reader.ReadToEnd());
    }
}
