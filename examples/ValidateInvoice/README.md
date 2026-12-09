# Invoice validation example

Run with a trusted, locally provisioned rule package and the exact supported rule version:

```
dotnet run --project examples/ValidateInvoice -- /path/to/rules 2026-Q4 /path/to/invoice.xml
```

Exit code 0 means validation completed and found no errors, 1 means validation completed and found errors, and 2 means validation could not be completed. The selected rule package determines the applicable profiles and versions. Do not accept rule packages from the invoice sender.
