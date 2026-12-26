[Setup]
AppId=Jpixel.Desktop.Aman
AppName=Jpixel
AppVersion=1.0.0
DefaultDirName={localappdata}\Programs\Jpixel
DefaultGroupName=Jpixel
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
MinVersion=10.0.19041
OutputDir=dist
OutputBaseFilename=Jpixel-Setup
Compression=lzma2
SolidCompression=yes
UninstallDisplayIcon={app}\Jpixel.exe

[Files]
Source: "dist\Jpixel.exe"; DestDir: "{app}"; Flags: ignoreversion

Source: "src\vendor\*-LICENSE.txt"; DestDir: "{app}\licenses"; Flags: ignoreversion

[Icons]
Name: "{group}\Jpixel"; Filename: "{app}\Jpixel.exe"

[Run]
Filename: "{app}\Jpixel.exe"; Description: "Launch Jpixel"; Flags: nowait postinstall skipifsilent

