# Exercise a separate CLI process from a 32-bit Windows PowerShell host.
param(
    [Parameter(Mandatory=$true)][string]$Cli,
    [Parameter(Mandatory=$true)][string]$RulePackage,
    [Parameter(Mandatory=$true)][string]$RuleVersion,
    [Parameter(Mandatory=$true)][string]$InvoiceJson,
    [Parameter(Mandatory=$true)][string]$OutputXml
)
$ErrorActionPreference = 'Stop'
if ([IntPtr]::Size -ne 4) { throw 'Run this investigation from a 32-bit PowerShell host.' }
foreach ($path in @($Cli, $RulePackage, $InvoiceJson)) {
    if ($path -notmatch '^(?:[A-Za-z]:\\|\\\\[^\\]+\\[^\\]+\\)') { throw 'Input paths must be absolute.' }
}
if ($OutputXml -notmatch '^(?:[A-Za-z]:\\|\\\\[^\\]+\\[^\\]+\\)') { throw 'The output path must be absolute.' }
# Call the portable executable directly, avoiding shell command-line interpolation.
& $Cli 'issue-xml' $RulePackage $RuleVersion $InvoiceJson $OutputXml
if ($LASTEXITCODE -ne 0) { throw "Invoice issuance failed with exit code $LASTEXITCODE." }
