// Describes failures returned by SML operations.

using System.Net;
using System.Xml.Linq;

namespace Peppol.Discovery;

public enum SmlFault
{
    BadRequest, InternalError, NotFound, Unauthorized, Unknown
}

/// <summary>Classification of a SOAP fault from the participant or publisher SML management service.</summary>
public sealed class SmlOperationException : HttpRequestException
{
    public SmlFault Fault
    {
        get;
    }

    private SmlOperationException(SmlFault fault, HttpStatusCode status)
        : base($"SML management operation failed ({fault}).", null, status) => Fault = fault;

    internal static void RequireSuccess(XElement body, HttpResponseMessage response)
    {
        XNamespace soap = "http://schemas.xmlsoap.org/soap/envelope/";
        XNamespace locator = "http://busdox.org/serviceMetadata/locator/1.0/";
        var faults = body.Elements(soap + "Fault").Take(2).ToArray();
        if (faults.Length == 0)
        {
            response.EnsureSuccessStatusCode();
            return;
        }
        if (faults.Length != 1 || body.Elements().Skip(1).Any())
            throw new InvalidDataException("Ambiguous SOAP fault response.");
        var details = faults[0].Elements("detail").Elements().Take(2).ToArray();
        var fault = details.Length == 1 && details[0].Name.Namespace == locator
            ? details[0].Name.LocalName switch
            {
                "BadRequestFault" => SmlFault.BadRequest,
                "InternalErrorFault" => SmlFault.InternalError,
                "NotFoundFault" => SmlFault.NotFound,
                "UnauthorizedFault" => SmlFault.Unauthorized,
                _ => SmlFault.Unknown
            } : SmlFault.Unknown;
        throw new SmlOperationException(fault, response.StatusCode);
    }
}
