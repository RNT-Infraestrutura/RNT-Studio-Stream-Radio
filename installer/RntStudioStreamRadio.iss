; Instalador do RNT Studio Stream Radio (Inno Setup 6)
; Gerado pelo GitHub Actions (.github/workflows/build-windows.yml).
; Espera em ..\build\:  app\RntStudioStreamRadio.exe  e  ffmpeg\ffmpeg.exe (+ LICENSE)

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif

[Setup]
AppId={{6C1E4B2A-8E61-4E0B-9B57-2B6F7A1D0E31}
AppName=RNT Studio Stream Radio
AppVersion={#AppVersion}
AppPublisher=Novo Tempo - Infraestrutura
DefaultDirName={autopf}\RNT Studio Stream Radio
DefaultGroupName=RNT Studio Stream Radio
DisableProgramGroupPage=yes
OutputDir=..\build\installer
OutputBaseFilename=RntStudioStreamRadio-Setup-{#AppVersion}
Compression=lzma2
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
WizardStyle=modern
UninstallDisplayIcon={app}\RntStudioStreamRadio.exe
; Fecha o app (e o ffmpeg) antes de atualizar
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "ptbr"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[Tasks]
Name: "desktopicon"; Description: "Criar atalho na área de trabalho"; GroupDescription: "Atalhos:"

[Dirs]
; Configuração e logs: graváveis pelo operador (usuário comum)
Name: "{commonappdata}\RNT Studio Stream Radio"; Permissions: users-modify
Name: "{commonappdata}\RNT Studio Stream Radio\logs"; Permissions: users-modify

[Files]
Source: "..\build\app\RntStudioStreamRadio.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\build\ffmpeg\*"; DestDir: "{app}\ffmpeg"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{group}\RNT Studio Stream Radio"; Filename: "{app}\RntStudioStreamRadio.exe"
Name: "{group}\Logs do RNT Studio Stream Radio"; Filename: "{commonappdata}\RNT Studio Stream Radio\logs"
Name: "{autodesktop}\RNT Studio Stream Radio"; Filename: "{app}\RntStudioStreamRadio.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\RntStudioStreamRadio.exe"; Description: "Abrir o RNT Studio Stream Radio agora"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM RntStudioStreamRadio.exe"; Flags: runhidden; RunOnceId: "KillApp"
; Encerra só o ffmpeg desta instalação (não mexe em outros ffmpeg da máquina)
Filename: "powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -Command ""Get-Process ffmpeg -ErrorAction SilentlyContinue | Where-Object {{ $_.Path -like '{app}\ffmpeg\*' } | Stop-Process -Force"""; Flags: runhidden; RunOnceId: "KillFfmpeg"

; A configuração em %ProgramData%\RNT Studio Stream Radio é mantida na desinstalação (reinstalar não perde a passphrase).
