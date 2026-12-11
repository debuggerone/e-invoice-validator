// Verifies portable rule packages against configured signatures.

using System.Security.Cryptography;

namespace EInvoice.Validation;

/// <summary>Externally provisioned public key and detached signature for a portable package.</summary>
public sealed class SignedRuleTrust
{
    private readonly byte[] publicKey, signature;
    public SignedRuleTrust(byte[] publicKey, byte[] signature)
    {
        ArgumentNullException.ThrowIfNull(publicKey);
        ArgumentNullException.ThrowIfNull(signature);
        if (publicKey.Length is 0 or > 8192 || signature.Length is 0 or > 8192)
            throw new InvalidDataException("Invalid rule trust material size");
        this.publicKey = (byte[])publicKey.Clone();
        this.signature = (byte[])signature.Clone();
        using var key = RSA.Create();
        key.ImportSubjectPublicKeyInfo(this.publicKey, out var read);
        if (read != this.publicKey.Length || key.KeySize < 2048)
            throw new InvalidDataException("Invalid rule trust public key");
    }
    /// <summary>Read a bounded operator-provisioned trust file without following links in its path.</summary>
    public static byte[] ReadProtectedFile(string path, int maximumBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!Path.IsPathFullyQualified(path) || maximumBytes is < 1 or > 16384)
            throw new ArgumentException("Invalid trusted file path or byte limit");
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath) ?? throw new InvalidDataException("Invalid trusted file path");
        using var stream = SecureRuleFile.Open(directory, Path.GetFileName(fullPath));
        if (stream.Length is <= 0 || stream.Length > maximumBytes)
            throw new InvalidDataException("Invalid trust material size");
        var bytes = new byte[checked((int)stream.Length)];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1)
            throw new InvalidDataException("Trust material changed during reading");
        return bytes;
    }
    public ProfileRuleRegistry Load(string packageRoot)
        => LoadWithIdentity(packageRoot).Registry;

    /// <summary>Authenticates the package and returns the identity of its exact verified manifest.</summary>
    public LoadedRulePackage LoadWithIdentity(string packageRoot)
    {
        using var key = RSA.Create();
        key.ImportSubjectPublicKeyInfo(publicKey, out _);
        return PortableRulePackage.LoadSignedWithIdentity(packageRoot, key, signature);
    }
}
