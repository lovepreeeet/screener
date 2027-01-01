; PC-Touch Windows Installer Script (Inno Setup 6)
#define MyAppName "PC-Touch"
#define MyAppVersion "0.7.0"
#define MyAppPublisher "PC-Touch Open Project"
#define MyAppExeName "PC-Touch.exe"

[Setup]
AppId={{8F54A3E1-9E12-4F55-9A63-7A8D3C12E4B0}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
OutputDir=..\..\releases\windows
OutputBaseFilename=PC-Touch-Setup-x64
Compression=lzma2
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=dialog
WizardStyle=modern
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\{#MyAppExeName}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "firewall"; Description: "Allow PC-Touch LAN discovery and WSS on Windows Firewall (TCP 41952, UDP 41953)"; GroupDescription: "Networking:"
Name: "vdd"; Description: "Stage SignPath-signed Virtual Display Driver (MttVDD) for Mode B Extended Display"; GroupDescription: "Extended Display (Mode B):"

[Files]
Source: "..\builds\publish\ui\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\builds\publish\agent\*"; DestDir: "{app}\agent"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\builds\publish\service\*"; DestDir: "{app}\service"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\builds\native\*.dll"; DestDir: "{app}"; Flags: ignoreversion skipifsourcedoesntexist
Source: "..\builds\native\*.dll"; DestDir: "{app}\agent"; Flags: ignoreversion skipifsourcedoesntexist
Source: "redist\vc_redist.x64.exe"; DestDir: "{tmp}"; Flags: deleteafterinstall
Source: "redist\vdd-x64\*"; DestDir: "C:\VirtualDisplayDriver"; Flags: ignoreversion recursesubdirs createallsubdirs; Tasks: vdd
Source: "..\..\docs\installation\virtual-display.md"; DestDir: "{app}\docs"; Flags: ignoreversion
Source: "..\..\docs\installation\windows-install.md"; DestDir: "{app}\docs"; Flags: ignoreversion

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\Uninstall {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{tmp}\vc_redist.x64.exe"; Parameters: "/install /quiet /norestart"; StatusMsg: "Installing Microsoft Visual C++ Runtime (for any PC)..."; Flags: waituntilterminated
Filename: "pnputil.exe"; Parameters: "/add-driver ""C:\VirtualDisplayDriver\MttVDD.inf"" /install"; Flags: runhidden waituntilterminated; Tasks: vdd; StatusMsg: "Staging signed Virtual Display Driver (MttVDD)..."
Filename: "netsh"; Parameters: "advfirewall firewall delete rule name=""PC-Touch LAN WSS"""; Flags: runhidden; Tasks: firewall
Filename: "netsh"; Parameters: "advfirewall firewall delete rule name=""PC-Touch LAN Discovery"""; Flags: runhidden; Tasks: firewall
Filename: "netsh"; Parameters: "advfirewall firewall add rule name=""PC-Touch LAN WSS"" dir=in action=allow protocol=TCP localport=41952 remoteip=localsubnet profile=private,public"; Flags: runhidden; Tasks: firewall; StatusMsg: "Adding Windows Firewall rule (TCP 41952, local subnet only)..."
Filename: "netsh"; Parameters: "advfirewall firewall add rule name=""PC-Touch LAN Discovery"" dir=in action=allow protocol=UDP localport=41953 remoteip=localsubnet profile=private,public"; Flags: runhidden; Tasks: firewall; StatusMsg: "Adding Windows Firewall rule (UDP 41953, local subnet only)..."
Filename: "{app}\{#MyAppExeName}"; Description: "Launch {#MyAppName}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "netsh"; Parameters: "advfirewall firewall delete rule name=""PC-Touch LAN WSS"""; Flags: runhidden; RunOnceId: "DelFwTcp"
Filename: "netsh"; Parameters: "advfirewall firewall delete rule name=""PC-Touch LAN Discovery"""; Flags: runhidden; RunOnceId: "DelFwUdp"
