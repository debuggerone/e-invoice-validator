// Independent phase4 peer; test keys and plaintext HTTP are confined to loopback.
package org.einvoice.interop;

import java.io.ByteArrayInputStream;
import java.io.File;
import java.net.InetSocketAddress;
import java.nio.charset.Charset;
import java.nio.file.Files;
import java.nio.file.Path;
import java.security.KeyStore;
import java.security.cert.CertificateFactory;
import java.security.cert.X509Certificate;
import com.sun.net.httpserver.HttpServer;
import com.helger.base.debug.GlobalDebug;
import com.helger.base.io.iface.IHasInputStream;
import com.helger.http.header.HttpHeaderMap;
import com.helger.mime.IMimeType;
import com.helger.phase4.attachment.IAS4IncomingAttachmentFactory;
import com.helger.phase4.crypto.AS4CryptoFactoryInMemoryKeyStore;
import com.helger.phase4.incoming.AS4IncomingMessageMetadata;
import com.helger.phase4.incoming.AS4IncomingProfileSelectorConstant;
import com.helger.phase4.incoming.AS4IncomingReceiverConfiguration;
import com.helger.phase4.incoming.AS4RequestHandler;
import com.helger.phase4.incoming.IAS4ResponseAbstraction;
import com.helger.phase4.incoming.crypto.AS4IncomingSecurityConfiguration;
import com.helger.phase4.model.pmode.resolve.AS4DefaultPModeResolver;
import com.helger.phase4.peppol.Phase4PeppolSender;
import com.helger.phase4.sender.EAS4UserMessageSendResult;
import com.helger.xml.serialize.read.DOMReader;
import com.helger.servlet.mock.MockServletContext;
import com.helger.web.scope.mgr.WebScopeManager;

public final class Peer {
  private static final char[] PASSWORD = "interop-only".toCharArray();
  private static final String DOCUMENT = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2::Invoice##urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:billing:3.0::2.1";
  private static final String PROCESS = "urn:fdc:peppol.eu:2017:poacc:billing:01:1.0";

  private static AS4CryptoFactoryInMemoryKeyStore crypto(String path, String peer) throws Exception {
    KeyStore store = KeyStore.getInstance("PKCS12");
    try (var input = Files.newInputStream(Path.of(path))) { store.load(input, PASSWORD); }
    X509Certificate peerCert;
    try (var input = Files.newInputStream(Path.of(peer))) { peerCert = (X509Certificate) CertificateFactory.getInstance("X.509").generateCertificate(input); }
    store.setCertificateEntry("independent-peer", peerCert);
    return new AS4CryptoFactoryInMemoryKeyStore(store, "ap", PASSWORD, store);
  }

  private static final class Response implements IAS4ResponseAbstraction {
    byte[] bytes = new byte[0]; int status = 200; String mime = "application/soap+xml";
    public void setContent(byte[] value, Charset charset) { bytes = value; }
    public void setContent(HttpHeaderMap headers, IHasInputStream source) {
      try (var stream = source.getInputStream()) { bytes = stream.readAllBytes(); }
      catch (java.io.IOException ex) { throw new java.io.UncheckedIOException(ex); }
    }
    public void setMimeType(IMimeType type) { mime = type.getAsString(); }
    public void setStatus(int value) { status = value; }
  }

  public static void main(String[] args) throws Exception {
    if (args.length < 4 || (args[0].equals("send") && args.length < 5))
      throw new IllegalArgumentException("receive|send key.p12 peer.cer address [invoice.xml]");
    WebScopeManager.onGlobalBegin(MockServletContext.create());
    GlobalDebug.setDebugModeDirect(true);
    var factory = crypto(args[1], args[2]);
    if (args[0].equals("receive")) {
      int port = Integer.parseInt(args[3]);
      var server = HttpServer.create(new InetSocketAddress("127.0.0.1", port), 1);
      server.createContext("/as4", exchange -> {
        var response = new Response();
        try (var handler = new AS4RequestHandler(AS4IncomingMessageMetadata.createForRequest())) {
          handler.setCryptoFactory(factory);
          handler.setPModeResolver(new AS4DefaultPModeResolver("peppol"));
          handler.setIncomingProfileSelector(new AS4IncomingProfileSelectorConstant("peppol", true));
          handler.setIncomingAttachmentFactory(IAS4IncomingAttachmentFactory.DEFAULT_INSTANCE);
          handler.setIncomingSecurityConfiguration(AS4IncomingSecurityConfiguration.createDefaultInstance());
          handler.setIncomingReceiverConfiguration(new AS4IncomingReceiverConfiguration());
          var headers = new HttpHeaderMap();
          headers.addHeader("Content-Type", exchange.getRequestHeaders().getFirst("Content-Type"));
          byte[] request = exchange.getRequestBody().readNBytes(32 * 1024 * 1024 + 1);
          if (request.length > 32 * 1024 * 1024) throw new IllegalArgumentException("Request too large");
          Files.write(Path.of(args[4], "phase4-received.mime"), request);
          handler.handleRequest(new ByteArrayInputStream(request), headers, response);
          Files.write(Path.of(args[4], "phase4-signal.xml"), response.bytes);
          exchange.getResponseHeaders().set("Content-Type", response.mime);
          exchange.sendResponseHeaders(response.status, response.bytes.length);
          exchange.getResponseBody().write(response.bytes);
        } catch (Exception ex) { ex.printStackTrace(); exchange.sendResponseHeaders(500, -1); }
        finally { exchange.close(); }
      });
      server.start();
      System.out.println("READY"); System.out.flush();
    } else if (args[0].equals("send")) {
      X509Certificate recipient;
      try (var input = Files.newInputStream(Path.of(args[2]))) { recipient = (X509Certificate) CertificateFactory.getInstance("X.509").generateCertificate(input); }
      var payload = DOMReader.readXMLDOM(new File(args[4])).getDocumentElement();
      EAS4UserMessageSendResult result = Phase4PeppolSender.builder()
        .cryptoFactory(factory).checkReceiverAPCertificate(false)
        .documentTypeID(Phase4PeppolSender.IF.createDocumentTypeIdentifierWithDefaultScheme(DOCUMENT))
        .processID(Phase4PeppolSender.IF.createProcessIdentifierWithDefaultScheme(PROCESS))
        .senderParticipantID(Phase4PeppolSender.IF.createParticipantIdentifierWithDefaultScheme("9915:TESTSENDER"))
        .receiverParticipantID(Phase4PeppolSender.IF.createParticipantIdentifierWithDefaultScheme("9915:TESTRECEIVER"))
        .senderPartyID("POP000001").countryC1("AT").payload(payload)
        .receiverEndpointDetails(recipient, args[3]).sendMessageAndCheckForReceipt();
      if (!result.isSuccess()) throw new IllegalStateException("phase4 delivery failed: " + result);
      System.out.println("phase4 independently verified the AS4 receipt.");
    } else throw new IllegalArgumentException("Unknown peer mode");
  }
}
