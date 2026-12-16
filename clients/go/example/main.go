package main

import (
    "bytes"
    "context"
    "example.org/invoice"
    "io"
    "net/url"
    "os"
    "time"
)

func main() {
    ctx, cancel := context.WithTimeout(context.Background(), 30*time.Second)
    defer cancel()
    base, key := os.Getenv("INVOICE_URL"), os.Getenv("EINVOICE_API_KEY")
    data, err := os.ReadFile(os.Getenv("INVOICE_XML"))
    if err != nil { panic(err) }
    file, err := invoice.Request(ctx, base, key, "convert", data, "application/xml", nil, url.Values{"target":{"UblInvoice"}}, false)
    if err != nil { panic(err) }
    defer file.Body.Close()
    output, err := io.ReadAll(file.Body)
    if err != nil || file.StatusCode != 200 || !bytes.Equal(output, data) { panic("XML mismatch") }
    result, err := invoice.Request(ctx, base, key, "validateBatch", []byte(os.Getenv("BATCH_JSON")), "application/json", nil, nil, false)
    if err != nil { panic(err) }
    count := 0
    err = invoice.Rows(result, func(row map[string]any) error {
        if row["outcome"] == nil { panic("missing outcome") }
        count++
        return nil
    })
    if err != nil || count != 2 { panic("Incomplete batch") }
}
