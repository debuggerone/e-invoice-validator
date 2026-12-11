# Exercise the signed installer and uninstaller on a disposable Windows account.
param([Parameter(Mandatory=$true)][string]$Installer)
$ErrorActionPreference = 'Stop'
$root = Join-Path (Join-Path $PSScriptRoot '../../var/ci') ('signed-install-' + [Guid]::NewGuid().ToString('N'))
$app = Join-Path $root 'app'
New-Item -ItemType Directory -Path $root -Force | Out-Null
try {
    $setup = Start-Process -FilePath $Installer -ArgumentList @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', ('/DIR="' + $app + '"')) -Wait -PassThru
    if ($setup.ExitCode -ne 0) { throw 'Signed installer failed.' }
    $cli = Join-Path $app 'einvoice.cmd'
    if (-not (Test-Path -LiteralPath $cli -PathType Leaf)) { throw 'Signed installer did not install the CLI.' }
    & $cli --help | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Signed installation did not start the CLI.' }
    $uninstaller = Join-Path $app 'unins000.exe'
    $removed = Start-Process -FilePath $uninstaller -ArgumentList @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART') -Wait -PassThru
    if ($removed.ExitCode -ne 0) { throw 'Signed installation could not be removed.' }
}
finally { if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force } }
