// Reports that a recipient cannot be served by the access point.

namespace Peppol.Client;

/// <summary>Recipient and capability are not serviced; an AS4 host must map this to the Peppol EBMS:0004/PEPPOL:NOT_SERVICED signal.</summary>
public sealed class UnservicedRecipientException : Exception
{
    public string MessageId
    {
        get;
    }
    public UnservicedRecipientException(string messageId) : base("The recipient is not serviced for this document type and process.") => MessageId = messageId;
}
