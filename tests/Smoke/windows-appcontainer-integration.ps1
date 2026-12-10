$ErrorActionPreference = 'Stop'
$targetFramework = if ($env:EINVOICE_TEST_FRAMEWORK) { $env:EINVOICE_TEST_FRAMEWORK } else { 'net10.0' }
if ($targetFramework -notin @('net10.0','net11.0')) { throw 'Unsupported test target framework' }
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class AppContainerIntegration {
    [DllImport("userenv.dll", CharSet=CharSet.Unicode)] public static extern int CreateAppContainerProfile(string name, string display, string description, IntPtr capabilities, uint count, out IntPtr sid);
    [DllImport("userenv.dll", CharSet=CharSet.Unicode)] public static extern int DeleteAppContainerProfile(string name);
    [DllImport("advapi32.dll", CharSet=CharSet.Unicode, SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)] public static extern bool ConvertSidToStringSid(IntPtr sid, out IntPtr text);
    [DllImport("advapi32.dll")] public static extern IntPtr FreeSid(IntPtr sid);
    [DllImport("kernel32.dll")] public static extern IntPtr LocalFree(IntPtr pointer);
}
'@
$name='EInvoice.Validation.Integration.'+[Guid]::NewGuid().ToString('N')
$sid=[IntPtr]::Zero
$text=[IntPtr]::Zero
$sid2=[IntPtr]::Zero
$text2=[IntPtr]::Zero
$name2='EInvoice.Validation.Integration.'+[Guid]::NewGuid().ToString('N')
$status=[AppContainerIntegration]::CreateAppContainerProfile($name,$name,'CI isolation test',[IntPtr]::Zero,0,[ref]$sid)
if($status -ne 0) { throw ('CreateAppContainerProfile failed: 0x{0:X8}' -f $status) }
try {
    if(-not [AppContainerIntegration]::ConvertSidToStringSid($sid,[ref]$text)) { throw 'ConvertSidToStringSid failed' }
    $sidText=[Runtime.InteropServices.Marshal]::PtrToStringUni($text)
    $status2=[AppContainerIntegration]::CreateAppContainerProfile($name2,$name2,'CI isolation test',[IntPtr]::Zero,0,[ref]$sid2)
    if($status2 -ne 0) { throw ('Second CreateAppContainerProfile failed: 0x{0:X8}' -f $status2) }
    if(-not [AppContainerIntegration]::ConvertSidToStringSid($sid2,[ref]$text2)) { throw 'Second ConvertSidToStringSid failed' }
    $sidText2=[Runtime.InteropServices.Marshal]::PtrToStringUni($text2)
    $scratch=Join-Path $env:GITHUB_WORKSPACE 'var/ci/appcontainer-scratch'
    $scratch2=Join-Path $env:GITHUB_WORKSPACE 'var/ci/appcontainer-scratch-2'
    $canary=Join-Path $env:GITHUB_WORKSPACE 'var/ci/appcontainer-host-canary'
    New-Item -ItemType Directory -Force $scratch,$scratch2 | Out-Null
    [IO.File]::WriteAllText($canary,'synthetic host secret')
    $assemblyRoot=Join-Path $env:GITHUB_WORKSPACE (Join-Path 'tests/Smoke/bin/Debug' $targetFramework)
    # The per-job SID receives read access to binaries and a separate writable scratch directory.
    foreach($path in @($env:DOTNET_ROOT,$assemblyRoot)) {
        & icacls $path /grant "*${sidText}:(OI)(CI)RX" /T /C | Out-Null
        if($LASTEXITCODE -ne 0) { throw "Unable to grant read access: $path" }
        & icacls $path /grant "*${sidText2}:(OI)(CI)RX" /T /C | Out-Null
        if($LASTEXITCODE -ne 0) { throw "Unable to grant second profile read access: $path" }
    }
    & icacls $scratch /grant "*${sidText}:(OI)(CI)M" /T /C | Out-Null
    if($LASTEXITCODE -ne 0) { throw 'Unable to grant scratch access' }
    & icacls $scratch2 /grant "*${sidText2}:(OI)(CI)M" /T /C | Out-Null
    if($LASTEXITCODE -ne 0) { throw 'Unable to grant second scratch access' }
    & icacls $scratch /deny "*${sidText2}:(OI)(CI)M" | Out-Null
    if($LASTEXITCODE -ne 0) { throw 'Unable to deny second profile access to first scratch' }
    & icacls $scratch2 /deny "*${sidText}:(OI)(CI)M" | Out-Null
    if($LASTEXITCODE -ne 0) { throw 'Unable to deny first profile access to second scratch' }
    [IO.File]::WriteAllText((Join-Path $scratch 'other-job-canary'),'first')
    [IO.File]::WriteAllText((Join-Path $scratch2 'other-job-canary'),'second')
    $env:EINVOICE_TEST_APPCONTAINER_SID=$sidText
    $env:EINVOICE_TEST_APPCONTAINER_LAUNCHER=Join-Path $env:GITHUB_WORKSPACE (Join-Path (Join-Path 'src/EInvoice.Validation.AppContainer/bin/Debug' $targetFramework) 'EInvoice.Validation.AppContainer.exe')
    $env:EINVOICE_TEST_APPCONTAINER_SCRATCH=$scratch
    $env:EINVOICE_TEST_APPCONTAINER_CANARY=$canary
    $env:EINVOICE_TEST_APPCONTAINER_SID2=$sidText2
    $env:EINVOICE_TEST_APPCONTAINER_SCRATCH2=$scratch2
    dotnet run --project tests/Smoke --framework $targetFramework --no-build -- --appcontainer-only
    if($LASTEXITCODE -ne 0) { throw "AppContainer integration failed ($LASTEXITCODE)" }
} finally {
    $deleted2=0
    if($text2 -ne [IntPtr]::Zero) { [void][AppContainerIntegration]::LocalFree($text2) }
    if($sid2 -ne [IntPtr]::Zero) { [void][AppContainerIntegration]::FreeSid($sid2); $deleted2=[AppContainerIntegration]::DeleteAppContainerProfile($name2) }
    if($text -ne [IntPtr]::Zero) { [void][AppContainerIntegration]::LocalFree($text) }
    if($sid -ne [IntPtr]::Zero) { [void][AppContainerIntegration]::FreeSid($sid) }
    $deleted=[AppContainerIntegration]::DeleteAppContainerProfile($name)
    if($deleted2 -ne 0) { throw ('Delete second AppContainer profile failed: 0x{0:X8}' -f $deleted2) }
    if($deleted -ne 0) { throw ('DeleteAppContainerProfile failed: 0x{0:X8}' -f $deleted) }
}
