# REST clients

Each directory combines a generated operation table with a small native HTTP transport. Run `python3 clients/generate.py` from the checkout after editing the [OpenAPI document](../docs/openapi-erp-v1.yaml). The generator is versioned here. It embeds the contract digest and requires no network access. All operation IDs include their method and route. Configure optional routes on the server before calling them.

Set `INVOICE_URL` to the API origin and `EINVOICE_API_KEY` to its bearer token. From the repository root, `bash clients/examples.sh` exercises binary XML conversion and two streamed validation outcomes on the selected instance. The examples use Python 3, PHP 8.1+, JDK 17+, Go 1.22+, Node 22 and TypeScript 5.8.3. CI uses an ephemeral development instance. No packages are published.

Read the raw HTTP status and content type before consuming an invoice. JSON failures retain their original response body. Handle 202 by polling Location. Reconcile streamed rows by ID and index, retry missing items on interruption and check each outcome independently. Close the response stream to stop reading in Java, PHP or Python. Go accepts a context and TypeScript accepts an AbortSignal. Use a request deadline and close the reader on cancellation. See the [batch protocol](../docs/erp-json-integration.md#validate-a-portfolio-over-http).
