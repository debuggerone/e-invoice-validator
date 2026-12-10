// Manages certificates that can be rotated during operation.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Peppol.Client;

/// <summary>
/// Holds one validated private-key certificate and hands out leases. Rotation
/// keeps an old certificate alive until its last in-flight lease ends. The
/// provider owns certificates supplied to it; callers must not dispose them.
/// Secret loading and network/profile policy are supplied by the deployment.
/// </summary>
public sealed class RotatingCertificateProvider : IDisposable
{
    internal sealed class Entry(X509Certificate2 certificate)
    {
        public X509Certificate2 Certificate { get; } = certificate;
        public int Leases;
        public bool Retired;
    }
    private readonly object _gate = new();
    private readonly Action<X509Certificate2> _validate;
    private readonly HashSet<X509Certificate2> _owned = new(ReferenceEqualityComparer.Instance);
    private Entry? _current;
    private bool _disposed;

    public RotatingCertificateProvider(X509Certificate2 certificate, Action<X509Certificate2> validate)
    {
        _validate = validate ?? throw new ArgumentNullException(nameof(validate));
        Validate(certificate);
        _current = new Entry(certificate);
        _owned.Add(certificate);
    }

    public Lease Acquire()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var entry = _current ?? throw new InvalidOperationException("Signing certificate unavailable.");
            var now = DateTime.UtcNow;
            if (now < entry.Certificate.NotBefore.ToUniversalTime() || now >= entry.Certificate.NotAfter.ToUniversalTime())
                throw new CryptographicException("Signing certificate is outside its validity interval.");
            checked
            {
                entry.Leases++;
            }
            return new Lease(this, entry);
        }
    }

    /// <summary>Transfers ownership of the replacement certificate on success.</summary>
    public void Rotate(X509Certificate2 replacement)
    {
        Validate(replacement);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_owned.Add(replacement))
                throw new ArgumentException("Replacement is already owned by this provider.", nameof(replacement));
            var previous = _current;
            _current = new Entry(replacement);
            if (previous is not null)
                Retire(previous);
        }
    }

    /// <summary>Stops issuing leases immediately after compromise or withdrawal.</summary>
    public void Withdraw()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var previous = _current;
            _current = null;
            if (previous is not null)
                Retire(previous);
        }
    }

    private void Validate(X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        if (!certificate.HasPrivateKey)
            throw new CryptographicException("A private-key certificate is required.");
        _validate(certificate);
    }
    private void Retire(Entry entry)
    {
        entry.Retired = true;
        if (entry.Leases == 0)
            DisposeEntry(entry);
    }
    private void DisposeEntry(Entry entry)
    {
        _owned.Remove(entry.Certificate);
        entry.Certificate.Dispose();
    }
    private void Release(Entry entry)
    {
        lock (_gate)
        {
            entry.Leases--;
            if (entry.Retired && entry.Leases == 0)
                DisposeEntry(entry);
        }
    }
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            if (_current is not null)
            {
                Retire(_current);
                _current = null;
            }
        }
    }

    public sealed class Lease : IDisposable
    {
        private RotatingCertificateProvider? _owner;
        private readonly Entry _entry;
        internal Lease(RotatingCertificateProvider owner, Entry entry)
        {
            _owner = owner;
            _entry = entry;
        }
        public X509Certificate2 Certificate => _owner is not null ? _entry.Certificate : throw new ObjectDisposedException(nameof(Lease));
        public void Dispose()
        {
            var owner = Interlocked.Exchange(ref _owner, null);
            owner?.Release(_entry);
        }
    }
}
