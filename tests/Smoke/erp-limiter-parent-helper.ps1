# Helper for the Windows Job Object parent-death test. Requires PowerShell 7.
param([string]$Limiter, [string]$Dotnet, [string]$Smoke, [string]$Marker)
$ErrorActionPreference = 'Stop'
$parent = [Diagnostics.Process]::GetCurrentProcess()
$start = [Diagnostics.ProcessStartInfo]::new($Limiter)
$start.UseShellExecute = $false
foreach ($value in @('60', '1073741824', '--parent', [string]$parent.Id,
        [string]$parent.StartTime.ToUniversalTime().Ticks, '--', $Dotnet, $Smoke, '--windows-worker-test', 'sleep', $Marker)) {
    $start.ArgumentList.Add($value)
}
$limiterProcess = [Diagnostics.Process]::Start($start)
$until = [DateTime]::UtcNow.AddSeconds(15)
while (-not (Test-Path -LiteralPath $Marker) -and -not $limiterProcess.HasExited -and [DateTime]::UtcNow -lt $until) { Start-Sleep -Milliseconds 50 }
if (-not (Test-Path -LiteralPath $Marker)) { throw 'Synthetic worker did not start.' }
# Exiting this process must close the limiter's job and terminate the worker.
