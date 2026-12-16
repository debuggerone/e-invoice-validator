const { request, rows } = require("./invoice.js");
const { readFileSync } = require("node:fs");
const { INVOICE_URL: url, EINVOICE_API_KEY: key, INVOICE_XML, BATCH_JSON } = process.env;
(async () => {
    const body = readFileSync(INVOICE_XML);
    const file = await request(url, key, "convert", { body, query: new URLSearchParams({target: "UblInvoice"}) });
    if (!file.ok || !Buffer.from(await file.arrayBuffer()).equals(body)) throw new Error("XML mismatch");
    const result = await request(url, key, "validateBatch", { body: BATCH_JSON, media: "application/json" });
    let count = 0;
    for await (const item of rows(result)) if (item.outcome) count++;
    if (count !== 2) throw new Error("Incomplete batch");
})().catch(error => { console.error(error); process.exitCode = 1; });
