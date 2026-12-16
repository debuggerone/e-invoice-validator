import java.io.*;
import java.net.*;
import java.net.http.*;
import java.nio.charset.StandardCharsets;
import java.time.Duration;
import java.util.Map;

public final class InvoiceClient {
    private final HttpClient client = HttpClient.newHttpClient();
    private final String base, token;

    public InvoiceClient(String base, String token) {
        this.base = base.replaceFirst("/$", "");
        this.token = token;
    }

    public HttpResponse<InputStream> request(Operations op, byte[] input, String media,
            Map<String,String> path, String encodedQuery, boolean background, Duration timeout)
            throws IOException, InterruptedException {
        String route = op.path;
        for (var pair : path.entrySet())
            route = route.replace("{" + pair.getKey() + "}",
                URLEncoder.encode(pair.getValue(), StandardCharsets.UTF_8).replace("+", "%20"));
        var request = HttpRequest.newBuilder(URI.create(base + route + (encodedQuery.isEmpty() ? "" : "?" + encodedQuery)))
            .timeout(timeout).header("Authorization", "Bearer " + token).header("Content-Type", media)
            .method(op.method, input == null ? HttpRequest.BodyPublishers.noBody() : HttpRequest.BodyPublishers.ofByteArray(input));
        if (background) request.header("Prefer", "respond-async");
        return client.send(request.build(), HttpResponse.BodyHandlers.ofInputStream());
    }

    public static BufferedReader rows(HttpResponse<InputStream> response) throws IOException {
        if (response.statusCode() != 200 || !response.headers().firstValue("Content-Type").orElse("").startsWith("application/x-ndjson")) {
            try (var body = response.body()) { throw new IOException(response.statusCode() + " " + new String(body.readAllBytes(), StandardCharsets.UTF_8)); }
        }
        return new BufferedReader(new InputStreamReader(response.body(), StandardCharsets.UTF_8));
    }
}
