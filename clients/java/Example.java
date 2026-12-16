import java.nio.file.*;
import java.nio.charset.StandardCharsets;
import java.time.Duration;
import java.util.*;

public class Example {
    public static void main(String[] args) throws Exception {
        var client = new InvoiceClient(System.getenv("INVOICE_URL"), System.getenv("EINVOICE_API_KEY"));
        var xml = Files.readAllBytes(Path.of(System.getenv("INVOICE_XML")));
        var timeout = Duration.ofSeconds(30);
        var file = client.request(Operations.convert, xml, "application/xml", Map.of(), "target=UblInvoice", false, timeout);
        try (var stream = file.body()) {
            if (file.statusCode() != 200 || !Arrays.equals(xml, stream.readAllBytes())) throw new Exception("XML mismatch");
        }
        var batch = client.request(Operations.validateBatch, System.getenv("BATCH_JSON").getBytes(StandardCharsets.UTF_8),
            "application/json", Map.of(), "", false, timeout);
        try (var rows = InvoiceClient.rows(batch)) {
            if (rows.lines().filter(line -> line.contains("\"outcome\"")).count() != 2) throw new Exception("Incomplete batch");
        }
    }
}
