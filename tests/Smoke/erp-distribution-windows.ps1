# Run after integration on a disposable Windows test account using synthetic rule assets.
param(
    [Parameter(Mandatory=$true)][string]$Installer,
    [Parameter(Mandatory=$true)][string]$RulePackage,
    [Parameter(Mandatory=$true)][string]$RuleVersion,
    [Parameter(Mandatory=$true)][string]$InvoiceJson
)
$ErrorActionPreference = 'Stop'
$testRoot = Join-Path (Join-Path $PSScriptRoot '../../var/ci') ('einvoice-install-test-' + [Guid]::NewGuid().ToString('N'))
$installRoot = Join-Path $testRoot 'app'
New-Item -ItemType Directory -Path $testRoot | Out-Null
try {
    $process = Start-Process -FilePath $Installer -ArgumentList @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', ('/DIR="' + $installRoot + '"')) -Wait -PassThru
    if ($process.ExitCode -ne 0) { throw 'Silent installation failed.' }
    $cli = Join-Path $installRoot 'einvoice.cmd'
    $output = Join-Path $testRoot 'invoice.xml'
    & $cli 'issue-xml' $RulePackage $RuleVersion $InvoiceJson $output
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $output)) { throw 'Installed CLI issuance failed.' }
    if ([Environment]::Is64BitOperatingSystem) {
        $powerShell32 = Join-Path $env:SystemRoot 'SysWOW64\WindowsPowerShell\v1.0\powershell.exe'
        $probe = Join-Path $PSScriptRoot '..\..\examples\Legacy32\Issue-Invoice.ps1'
        $exe = Join-Path $installRoot 'cli\EInvoice.Cli.exe'
        & $powerShell32 -NoProfile -File $probe -Cli $exe -RulePackage $RulePackage -RuleVersion $RuleVersion -InvoiceJson $InvoiceJson -OutputXml (Join-Path $testRoot 'legacy.xml')
        if ($LASTEXITCODE -ne 0) { throw '32-bit process integration failed.' }
    }
    $uninstaller = Join-Path $installRoot 'unins000.exe'
    $process = Start-Process -FilePath $uninstaller -ArgumentList @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART') -Wait -PassThru
    if ($process.ExitCode -ne 0) { throw 'Silent uninstallation failed.' }
}
finally { if (Test-Path -LiteralPath $testRoot) { Remove-Item -LiteralPath $testRoot -Recurse -Force } }
