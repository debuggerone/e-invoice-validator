# Run after integration on Windows with synthetic inputs and PowerShell 7.
param([Parameter(Mandatory=$true)][string]$Limiter, [Parameter(Mandatory=$true)][string]$Dotnet,
      [Parameter(Mandatory=$true)][string]$Smoke)
$ErrorActionPreference = 'Stop'
$work = Join-Path (Join-Path $PSScriptRoot '../../var/ci') ('limiter-test-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work -Force | Out-Null
$marker = Join-Path $work 'worker.json'
$identity = $null
try {
    $helper = Join-Path $PSScriptRoot 'erp-limiter-parent-helper.ps1'
    $start = [Diagnostics.ProcessStartInfo]::new((Get-Process -Id $PID).Path)
    $start.UseShellExecute = $false
    foreach ($value in @('-NoProfile', '-File', $helper, '-Limiter', $Limiter, '-Dotnet', $Dotnet, '-Smoke', $Smoke, '-Marker', $marker)) {
        $start.ArgumentList.Add($value)
    }
    $parent = [Diagnostics.Process]::Start($start)
    if (-not $parent.WaitForExit(20000) -or $parent.ExitCode -ne 0) { throw 'Parent helper failed.' }
    $identity = Get-Content -LiteralPath $marker -Raw | ConvertFrom-Json
    $until = [DateTime]::UtcNow.AddSeconds(10)
    do {
        $worker = Get-Process -Id $identity.pid -ErrorAction SilentlyContinue
        if ($null -eq $worker -or $worker.StartTime.ToUniversalTime().Ticks -ne $identity.start) { break }
        Start-Sleep -Milliseconds 50
    } while ([DateTime]::UtcNow -lt $until)
    if ($null -ne $worker -and $worker.StartTime.ToUniversalTime().Ticks -eq $identity.start) { throw 'Worker survived parent exit.' }
}
finally {
    if ($null -ne $identity) {
        $worker = Get-Process -Id $identity.pid -ErrorAction SilentlyContinue
        if ($null -ne $worker -and $worker.StartTime.ToUniversalTime().Ticks -eq $identity.start) { Stop-Process -Id $identity.pid -Force }
    }
    if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force }
}
