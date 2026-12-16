"""Generate concrete regional API operations from the shipping route tables."""
from pathlib import Path
import re

ROOT = Path(__file__).resolve().parents[1]
START, END = "  # Begin national operations", "  # End national operations"


def routes():
    names = ["netherlands", "belgium", "denmark", "norway"]
    for source in ["EuropeanBilling", "InternationalBilling"]:
        text = (ROOT / f"src/EInvoice.Erp/{source}.cs").read_text().split("Routes { get; } =", 1)[1]
        names.extend(re.findall(r'\["([a-z-]+)"\]\s*=', text.split("}.", 1)[0]))
    options = dict(austria="", romania="", spain="office manager unit reason method start end language",
                   italy="sequence regime transmitter pec", hungary="appearance exchange index withoutMaster",
                   poland="originalOutsideKsef originalKsefNumber", switzerland="language creditorHouse debtorHouse",
                   **{"poland/ksef": "id", "oioubl/from-json": "sellerHouse buyerHouse"})
    for name in sorted(names + list(options)):
        swiss, ksef, domestic = name == "switzerland", name == "poland/ksef", name == "oioubl/from-json"
        path = "/v1/invoices/" + name + ("" if domestic else "/{operation}")
        operations = ("send, status, list, upo, download, inbox" if ksef else
                      "validate, read, render, from-json, pdf" if swiss else
                      "validate, from-json, from-xml, json, ubl, cii" + (", credit-note" if name == "poland" else ""))
        lines = [f"  {path}:", "    post:", "      operationId: " + re.sub(r"[-/]", "_", name) + "Invoice",
                 "      x-optional: true", "      security: [{ bearerAuth: [] }]", "      parameters:"]
        if not domestic:
            lines.append("        - { name: operation, in: path, required: true, schema: { type: string, enum: [" + operations + "] } }")
        params = options.get(name, "").split()
        if not (swiss or ksef or domestic):
            params.insert(0, "allowLossy")
        for key in params:
            kind = {"id": "array, items: { type: string }", "index": "integer", "exchange": "number"}.get(key,
                    "boolean" if key in ("withoutMaster", "allowLossy", "originalOutsideKsef") else "string")
            lines.append("        - { name: " + key + ", in: query, schema: { type: " + kind + " } }")
        lines.extend(["      requestBody:", "        required: " + ("false" if ksef else "true"), "        content:"])
        if not domestic and not swiss:
            lines.append("          application/xml: { schema: { type: string } }")
        if not ksef:
            lines.append("          application/json: { schema: { type: object } }")
        if swiss:
            lines.append("          text/plain: { schema: { type: string } }")
        lines += ["      responses:", "        '200':", "          description: Invoice operation result",
                  "          content:", "            application/json: { schema: {} }"] if not domestic else [
                  "      responses:", "        '200':", "          description: OIOUBL document", "          content:"]
        lines.extend(["            application/pdf: { schema: { type: string, format: binary } }",
                      "            text/plain: { schema: { type: string } }"] if swiss else
                     ["            application/xml: { schema: { type: string } }"])
        lines.extend(["        '400': { description: Invalid input }", "        '401': { $ref: '#/components/responses/Unauthorized' }",
                      "        '413': { description: Input exceeds the configured limit }",
                      "        '422': { description: Validation or conversion rejected, content: { application/json: { schema: {} }, application/problem+json: { schema: {} } } }",
                      "        '503': { description: Incomplete validation or overload }"])
        if ksef:
            lines.extend(["        '429': { description: KSeF rate limit }",
                          "        '502': { description: Reconcile submission or retry the failed lookup }"])
        yield path, "\n".join(lines)


def generated():
    return "\n".join([START, *(text for _, text in routes()), END])


if __name__ == "__main__":
    path = ROOT / "docs/openapi-erp-v1.yaml"
    current = path.read_text()
    if START in current:
        current = current.split(START)[0] + generated() + current.split(END)[1]
    else:
        current = current.replace("\ncomponents:", "\n" + generated() + "\ncomponents:")
    path.write_text(current)
