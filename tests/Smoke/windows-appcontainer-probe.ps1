$ErrorActionPreference = 'Stop'
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class AppContainerProbe {
    [DllImport("userenv.dll", CharSet = CharSet.Unicode)]
    public static extern int CreateAppContainerProfile(string name, string displayName, string description,
        IntPtr capabilities, uint capabilityCount, out IntPtr appContainerSid);
    [DllImport("userenv.dll", CharSet = CharSet.Unicode)]
    public static extern int DeleteAppContainerProfile(string name);
    [DllImport("advapi32.dll")]
    public static extern IntPtr FreeSid(IntPtr sid);
}
'@
$name = 'EInvoice.Validation.CI.' + [Guid]::NewGuid().ToString('N')
$sid = [IntPtr]::Zero
$status = [AppContainerProbe]::CreateAppContainerProfile($name, $name, 'Temporary CI capability probe', [IntPtr]::Zero, 0, [ref]$sid)
if ($status -ne 0) { throw ('CreateAppContainerProfile failed: 0x{0:X8}' -f $status) }
try {
    if ($sid -eq [IntPtr]::Zero) { throw 'CreateAppContainerProfile returned no SID.' }
    Write-Output 'AppContainer profile and SID creation succeeded for the CI account.'
} finally {
    if ($sid -ne [IntPtr]::Zero) { [void][AppContainerProbe]::FreeSid($sid) }
    $deleted = [AppContainerProbe]::DeleteAppContainerProfile($name)
    if ($deleted -ne 0) { throw ('DeleteAppContainerProfile failed: 0x{0:X8}' -f $deleted) }
}
