# Check fail-closed signing input validation without a certificate or signing tool.
$ErrorActionPreference = 'Stop'
$root = Join-Path (Join-Path $PSScriptRoot '../../var/ci') ('signing-policy-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $root -Force | Out-Null
try {
    $installer = Join-Path $root 'installer.exe'
    $tool = Join-Path $root 'signtool.exe'
    [IO.File]::WriteAllBytes($installer, [byte[]](77, 90, 1, 2))
    [IO.File]::WriteAllBytes($tool, [byte[]](77, 90, 3, 4))
    $sign = Join-Path $PSScriptRoot '../../scripts/sign-erp-installer.ps1'
    foreach ($case in @(
        @{ Thumbprint = 'bad'; TimestampUrl = 'https://example.invalid' },
        @{ Thumbprint = ('A' * 40); TimestampUrl = 'http://example.invalid' },
        @{ Thumbprint = ('A' * 40); TimestampUrl = 'https://user@example.invalid' }
    )) {
        $failed = $false
        try { & $sign -Installer $installer -SignTool $tool -Thumbprint $case.Thumbprint -TimestampUrl $case.TimestampUrl }
        catch { $failed = $true }
        if (-not $failed -or [Convert]::ToHexString([IO.File]::ReadAllBytes($installer)) -ne '4D5A0102') {
            throw 'Signing accepted invalid inputs or changed the installer.'
        }
    }
}
finally { if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force } }
