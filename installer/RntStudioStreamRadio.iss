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
; Plano B para fechar o app (e o ffmpeg): o normal é o app fechar sozinho a pedido do PrepareToInstall (ver [Code])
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

[UninstallDelete]
; instaladores baixados pela atualização automática (modo agendado, SYSTEM)
Type: filesandordirs; Name: "{app}\updates"

[UninstallRun]
; Tarefas agendadas da atualização automática (criadas no [Code], CriarTarefas)
Filename: "{sys}\schtasks.exe"; Parameters: "/Delete /TN ""RNT Studio Stream Radio\Atualizar"" /F"; Flags: runhidden; RunOnceId: "DelTaskAtualizar"
Filename: "{sys}\schtasks.exe"; Parameters: "/Delete /TN ""RNT Studio Stream Radio\Reabrir"" /F"; Flags: runhidden; RunOnceId: "DelTaskReabrir"
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM RntStudioStreamRadio.exe"; Flags: runhidden; RunOnceId: "KillApp"
; Encerra só o ffmpeg desta instalação (não mexe em outros ffmpeg da máquina)
Filename: "powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -Command ""Get-Process ffmpeg -ErrorAction SilentlyContinue | Where-Object {{ $_.Path -like '{app}\ffmpeg\*' } | Stop-Process -Force"""; Flags: runhidden; RunOnceId: "KillFfmpeg"

; A configuração em %ProgramData%\RNT Studio Stream Radio é mantida na desinstalação (reinstalar não perde a passphrase).

[Code]
{ Atualização sem PowerShell e sem o app precisar ser administrador:
  1. O app abre este instalador sem "runas"; o próprio Inno Setup pede a confirmação do Windows (UAC).
  2. PrepareToInstall (já como administrador) grava o pedido "atualizando" em ProgramData.
     O app em execução vê o pedido, para a transmissão com calma, grava "atualizando.ok" e fecha.
  3. No fim (só em modo silencioso, que é como o app chama), reabre o app com as credenciais do usuário
     que iniciou o instalador (ExecAsOriginalUser), nunca como administrador.
  Se o app não responder, o CloseApplications (Restart Manager) fecha o que sobrar. }

const
  MutexApp = 'Global\RntStudioStreamRadio';

var
  AppFechouParaAtualizar: Boolean;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Pasta, Pedido, Ok: String;
  I, Limite: Integer;
begin
  Result := '';
  Pasta := ExpandConstant('{commonappdata}\RNT Studio Stream Radio');
  Pedido := Pasta + '\atualizando';
  Ok := Pasta + '\atualizando.ok';
  DeleteFile(Ok);
  { com o app aberto espera até 30 s; sem sinal do app (primeira instalação), só 3 s }
  if CheckForMutexes(MutexApp) then Limite := 60 else Limite := 6;
  if ForceDirectories(Pasta) and SaveStringToFile(Pedido, GetDateTimeString('yyyy-mm-dd hh:nn:ss', '-', ':'), False) then
  begin
    for I := 1 to Limite do
    begin
      if FileExists(Ok) then
      begin
        AppFechouParaAtualizar := True;
        Break;
      end;
      Sleep(500);
    end;
    if AppFechouParaAtualizar then
      Sleep(1500);   { tempo para o processo do app terminar de sair }
  end;
  DeleteFile(Pedido);
  DeleteFile(Ok);
  if AppFechouParaAtualizar then
    Log('O app fechou a pedido do instalador.')
  else
    Log('O app não estava aberto ou não respondeu ao pedido para fechar.');
end;

{ ---------- Tarefas agendadas da atualização automática ----------
  Quem cria é o próprio app (Core/Tarefas.cs): grava o XML em UTF-16 e registra no log a mensagem do schtasks.
  "Atualizar": SYSTEM, a cada 15 min, roda o app com --atualizacao-agendada (sai na hora fora do horário escolhido).
  "Reabrir":   sem gatilho; reabre o app na sessão de quem estiver logado depois de uma atualização automática. }

procedure CriarTarefas;
var
  Codigo: Integer;
begin
  if Exec(ExpandConstant('{app}\RntStudioStreamRadio.exe'), '--registrar-tarefas', '', SW_HIDE, ewWaitUntilTerminated, Codigo) and (Codigo = 0) then
    Log('Tarefas agendadas criadas.')
  else
    Log('Falha ao criar as tarefas agendadas (código ' + IntToStr(Codigo) + '). Detalhes em logs\instalacao-*.log.');
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Codigo: Integer;
begin
  if CurStep = ssPostInstall then
    CriarTarefas;

  if (CurStep = ssDone) and AppFechouParaAtualizar and WizardSilent then
  begin
    if ExpandConstant('{param:AGENDADO|0}') = '1' then
    begin
      { instalador rodando como SYSTEM (tarefa "Atualizar"): reabre o app na sessão do usuário logado }
      if Exec(ExpandConstant('{sys}\schtasks.exe'), '/Run /TN "RNT Studio Stream Radio\Reabrir"', '', SW_HIDE, ewWaitUntilTerminated, Codigo) and (Codigo = 0) then
        Log('App reaberto pela tarefa Reabrir.')
      else
        Log('Não foi possível rodar a tarefa Reabrir (código ' + IntToStr(Codigo) + ').');
    end
    else if ExecAsOriginalUser(ExpandConstant('{app}\RntStudioStreamRadio.exe'), '', '', SW_SHOWNORMAL, ewNoWait, Codigo) then
      Log('App reaberto como o usuário original.')
    else
      Log('Não foi possível reabrir o app: ' + SysErrorMessage(Codigo));
  end;
end;
