using Peppol.Core;
namespace Peppol.Discovery;
public static class SmpPath {
 public static string Build(Participant participant, string documentScheme, string documentId) =>
 Uri.EscapeDataString(participant.Scheme+"::"+participant.Value)+"/services/"+Uri.EscapeDataString(documentScheme+"::"+documentId);
}
