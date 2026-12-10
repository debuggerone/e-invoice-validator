// Implements the XML signature transform for AS4 attachment content.

using System.Security.Cryptography;
using System.Security.Cryptography.Xml;
using System.Xml;

namespace Peppol.Client;

/// <summary>
/// SwA Attachment-Content-Signature-Transform for a binary MIME payload after
/// transfer decoding. The caller must pass the exact unencrypted binary part.
/// </summary>
public sealed class As4AttachmentContentSignatureTransform : Transform
{
    public const string AlgorithmUri = "http://docs.oasis-open.org/wss/oasis-wss-SwAProfile-1.1#Attachment-Content-Signature-Transform";
    private Stream? _input;
    public As4AttachmentContentSignatureTransform() => Algorithm = AlgorithmUri;
    public override Type[] InputTypes => new[] { typeof(Stream) };
    public override Type[] OutputTypes => new[] { typeof(Stream) };
    public override void LoadInnerXml(XmlNodeList nodeList)
    {
        if (nodeList is not null && nodeList.Count != 0)
            throw new CryptographicException("Attachment transform parameters are unsupported.");
    }
    protected override XmlNodeList? GetInnerXml() => null;
    public override void LoadInput(object obj) => _input = obj as Stream ?? throw new CryptographicException("Attachment transform requires a binary stream.");
    public override object GetOutput() => _input ?? throw new CryptographicException("Attachment transform has no input.");
    public override object GetOutput(Type type) => type == typeof(Stream) ? GetOutput() : throw new CryptographicException("Unsupported attachment transform output.");
}
