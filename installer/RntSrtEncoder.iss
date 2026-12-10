; Instalador do RNT SRT Encoder (Inno Setup 6)
; Gerado pelo GitHub Actions (.github/workflows/build-windows.yml).
; Espera em ..\build\:  app\RntSrtEncoder.exe  e  ffmpeg\ffmpeg.exe (+ LICENSE)

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif

[Setup]
AppId={{6C1E4B2A-8E61-4E0B-9B57-2B6F7A1D0E31}
AppName=RNT SRT Encoder
AppVersion={#AppVersion}
AppPublisher=Novo Tempo - Infraestrutura
DefaultDirName={autopf}\RNT SRT Encoder
DefaultGroupName=RNT SRT Encoder
DisableProgramGroupPage=yes
OutputDir=..\build\installer
OutputBaseFilename=RntSrtEncoder-Setup-{#AppVersion}
Compression=lzma2
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
WizardStyle=modern
UninstallDisplayIcon={app}\RntSrtEncoder.exe
; Fecha o app (e o ffmpeg) antes de atualizar
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "ptbr"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[Tasks]
Name: "desktopicon"; Description: "Criar atalho na área de trabalho"; GroupDescription: "Atalhos:"

[Dirs]
; Configuração e logs: graváveis pelo operador (usuário comum)
Name: "{commonappdata}\RNT SRT Encoder"; Permissions: users-modify
Name: "{commonappdata}\RNT SRT Encoder\logs"; Permissions: users-modify

[Files]
Source: "..\build\app\RntSrtEncoder.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\build\ffmpeg\*"; DestDir: "{app}\ffmpeg"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{group}\RNT SRT Encoder"; Filename: "{app}\RntSrtEncoder.exe"
Name: "{group}\Logs do RNT SRT Encoder"; Filename: "{commonappdata}\RNT SRT Encoder\logs"
Name: "{autodesktop}\RNT SRT Encoder"; Filename: "{app}\RntSrtEncoder.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\RntSrtEncoder.exe"; Description: "Abrir o RNT SRT Encoder agora"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM RntSrtEncoder.exe"; Flags: runhidden; RunOnceId: "KillApp"
; Encerra só o ffmpeg desta instalação (não mexe em outros ffmpeg da máquina)
Filename: "powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -Command ""Get-Process ffmpeg -ErrorAction SilentlyContinue | Where-Object {{ $_.Path -like '{app}\ffmpeg\*' } | Stop-Process -Force"""; Flags: runhidden; RunOnceId: "KillFfmpeg"

; A configuração em %ProgramData%\RNT SRT Encoder é mantida na desinstalação (reinstalar não perde a passphrase).
