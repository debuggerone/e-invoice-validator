using EInvoice.SDK.Invoices;

namespace EInvoice.Core;

/// <summary>An explicitly selected invoice format adapter; registration does not establish conformance.</summary>
public interface IInvoiceFormatAdapter
{
    string Id { get; }
    InvoiceReadResult Read(byte[] input);
    byte[] Write(InvoiceDocument document);
}

/// <summary>An immutable map of application-supplied format adapters.</summary>
public sealed class InvoiceFormatRegistry
{
    private readonly IReadOnlyDictionary<string, IInvoiceFormatAdapter> adapters;

    public InvoiceFormatRegistry(IEnumerable<IInvoiceFormatAdapter> adapters)
    {
        ArgumentNullException.ThrowIfNull(adapters);
        var selected = new Dictionary<string, IInvoiceFormatAdapter>(StringComparer.Ordinal);
        foreach (var adapter in adapters)
        {
            ArgumentNullException.ThrowIfNull(adapter);
            var id = adapter.Id;
            if (string.IsNullOrWhiteSpace(id) || id.Length > 128 || !selected.TryAdd(id, adapter))
                throw new ArgumentException("Format identifiers must be nonempty, unique, and at most 128 characters.", nameof(adapters));
        }
        this.adapters = new System.Collections.ObjectModel.ReadOnlyDictionary<string, IInvoiceFormatAdapter>(selected);
    }

    public IReadOnlyCollection<string> Formats => adapters.Keys.ToArray();

    /// <summary>Returns the exact selected adapter; unknown identifiers never fall back.</summary>
    public IInvoiceFormatAdapter Get(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        return adapters.TryGetValue(id, out var adapter) ? adapter : throw new KeyNotFoundException("The requested invoice format is not registered.");
    }
}
