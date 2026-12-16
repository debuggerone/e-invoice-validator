from invoice import request, rows
from os import environ
from pathlib import Path

base, key = environ["INVOICE_URL"], environ["EINVOICE_API_KEY"]
invoice = Path(environ["INVOICE_XML"]).read_bytes()
with request(base, key, "convert", invoice, query={"target": "UblInvoice"}) as response:
    if response.status != 200 or response.read() != invoice:
        raise ValueError("XML mismatch")
with request(base, key, "validateBatch", environ["BATCH_JSON"].encode(), "application/json") as response:
    if len([item["outcome"] for item in rows(response)]) != 2:
        raise ValueError("Incomplete batch")
