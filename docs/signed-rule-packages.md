# Signed rule packages

The operator provisions and protects an RSA key pair independently of the package. Store the unencrypted private PEM in a secure location of the operator’s choice, with access restricted to the signer. For this project’s own operational data, use the ignored project-local `var/` directory. Rotate and revoke keys through the deployment's trusted key-management process; do not obtain the trust key from the package being verified. Encrypted PEM keys are not supported by this CLI.

From the project directory, create a detached binary RSA-PSS/SHA-256 signature over the exact manifest bytes:

```sh
dotnet run --project src/EInvoice.Cli -- rules-sign var/packages/example var/keys/rules-private.pem var/packages/example.sig
```

The command verifies the resulting signature and all package asset hashes before writing the signature. Verify a received package with a trusted public PEM before distributing or using it:

```sh
dotnet run --project src/EInvoice.Cli -- rules-verify var/packages/example var/keys/rules-public.pem var/packages/example.sig
```

To authenticate the package as part of invoice validation, use `einvoice validate-signed <package-root> <version> <invoice.xml> <public-key.pem> <signature-file>`. SDK consumers can use `EInvoiceSdk.FromSignedRulePackage` with an independently trusted RSA key and the detached signature bytes.

Package loading limits the manifest to 16 MB, the snapshot to 4,096 assets and 512 MB total, and each asset to 64 MB. Verification fails on an invalid signature, manifest, declared asset or package structure. These commands do not distribute artifacts, enforce key rotation or prevent rollback to an older valid signed package. Load the package with `PortableRulePackage.LoadSigned` and the independently trusted public key when executing it; the ordinary `Load` method does not authenticate a signature. The loaded registry retains verified snapshots, so later disk changes cannot alter its schema and stylesheet bytes. A separate CLI verification does not bind a later load to the earlier verification; use `LoadSigned` at load time. Publish complete versions atomically and protect the private key with OS permissions.

Portable registries retain verified bytes. Custom Schematron engines must implement `ISnapshotSchematron` and resolve all resources exclusively from the supplied snapshot. Engines implementing only `IVerifiedSchematron` cannot safely execute a portable snapshot and fail closed. The existing interfaces remain usable for registries without snapshots.
