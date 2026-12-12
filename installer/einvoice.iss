; Compile with Stage, AppVersion and AppNumericVersion supplied to ISCC.
#ifndef Stage
#error Stage must identify the reviewed portable distribution directory
#endif
#ifndef AppVersion
#error AppVersion is required
#endif
#ifndef AppNumericVersion
#error AppNumericVersion is required
#endif
[Setup]
AppId={{90E5AFD9-9AF5-4C23-BB7A-5011134A32D2}
AppName=E-Invoice CLI
AppVersion={#AppVersion}
VersionInfoVersion={#AppNumericVersion}
VersionInfoProductVersion={#AppVersion}
DefaultDirName={localappdata}\Programs\EInvoiceCLI
PrivilegesRequired=lowest
DisableProgramGroupPage=yes
UninstallDisplayName=E-Invoice CLI
OutputBaseFilename=einvoice-cli-setup
OutputDir={#Stage}\..\installer-output
Compression=lzma2
SolidCompression=yes
#ifndef X86
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif
[Files]
Source: "{#Stage}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\E-Invoice\E-Invoice Reader"; Filename: "{app}\einvoice-server.cmd"; WorkingDir: "{app}"
