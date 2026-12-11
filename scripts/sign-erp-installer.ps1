# Sign a validated installer using a pre-provisioned Windows certificate store key.
param(
    [Parameter(Mandatory=$true)][string]$Installer,
    [Parameter(Mandatory=$true)][string]$SignTool,
    [Parameter(Mandatory=$true)][string]$Thumbprint,
    [Parameter(Mandatory=$true)][string]$TimestampUrl
)
$ErrorActionPreference = 'Stop'
if (-not [System.IO.Path]::IsPathFullyQualified($Installer) -or -not (Test-Path -LiteralPath $Installer -PathType Leaf) -or
    -not [System.IO.Path]::IsPathFullyQualified($SignTool) -or -not (Test-Path -LiteralPath $SignTool -PathType Leaf)) {
    throw 'Absolute existing installer and trusted SignTool paths are required.'
}
if ($Thumbprint -notmatch '^[0-9a-fA-F]{40}$') { throw 'A SHA-1 certificate thumbprint is required.' }
$uri = $null
if (-not [Uri]::TryCreate($TimestampUrl, [UriKind]::Absolute, [ref]$uri) -or $uri.Scheme -ne 'https' -or
    $uri.UserInfo -ne '' -or $uri.Fragment -ne '') { throw 'A trusted HTTPS RFC 3161 timestamp URL is required.' }
$certificate = Get-Item -LiteralPath ('Cert:\CurrentUser\My\' + $Thumbprint) -ErrorAction Stop
if (-not $certificate.HasPrivateKey -or -not ($certificate.EnhancedKeyUsageList | Where-Object { $_.Value -eq '1.3.6.1.5.5.7.3.3' })) {
    throw 'The selected certificate must have an accessible code-signing key.'
}
$existing = Get-AuthenticodeSignature -LiteralPath $Installer
if ($existing.Status -ne 'NotSigned') { throw 'The input installer must be unsigned.' }
& $SignTool sign /s My /sha1 $Thumbprint /fd SHA256 /tr $TimestampUrl /td SHA256 $Installer
if ($LASTEXITCODE -ne 0) { throw 'Installer signing failed.' }
& $SignTool verify /pa /all /v $Installer
if ($LASTEXITCODE -ne 0) { throw 'Installer signature verification failed.' }
$signature = Get-AuthenticodeSignature -LiteralPath $Installer
if ($signature.Status -ne 'Valid' -or $null -eq $signature.SignerCertificate -or
    $signature.SignerCertificate.Thumbprint -ne $Thumbprint -or $null -eq $signature.TimeStamperCertificate) {
    throw 'Installer signature, expected signer or timestamp verification failed.'
}
