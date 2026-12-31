; Instalador do T9Boost. Compilado pelo GitHub Actions:
;   ISCC /DVersao=0.1.0-beta.3 /DVersaoNumerica=0.1.0.0 /DOrigem=..\publish /DSaida=..\dist T9Boost.iss
#ifndef Versao
  #error Informe /DVersao
#endif

[Setup]
AppId={{6C2E3F0B-7D0A-4B7E-9C55-2F4C1B7E9A19}
AppName=T9Boost
AppVersion={#Versao}
AppVerName=T9Boost {#Versao}
AppPublisher=T9Boost
AppPublisherURL=https://github.com/restrit0/t9boost
AppUpdatesURL=https://github.com/restrit0/t9boost/releases
VersionInfoVersion={#VersaoNumerica}
VersionInfoProductTextVersion={#Versao}
VersionInfoDescription=Instalador do T9Boost
DefaultDirName={autopf}\T9Boost
DisableDirPage=no
DisableProgramGroupPage=yes
DisableWelcomePage=no
UsePreviousTasks=no
; Windows 11 ou mais recente, 64 bits.
MinVersion=10.0.22000
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
; O próprio T9Boost é avisado para fechar em PrepareToInstall; o Windows não precisa encerrar nada à força.
CloseApplications=no
RestartApplications=no
SetupMutex=T9BoostInstalador
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern dynamic
WizardImageFile=wizard-large.bmp
WizardSmallImageFile=wizard-small.bmp
SetupIconFile=..\assets\t9boost.ico
UninstallDisplayIcon={app}\T9Boost.exe
UninstallDisplayName=T9Boost
OutputDir={#Saida}
OutputBaseFilename=T9Boost-Setup
SetupLogging=yes

[Languages]
Name: "ptbr"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[Tasks]
Name: "area"; Description: "Criar ícone na Área de Trabalho"; Flags: checkedonce
Name: "inicializacao"; Description: "Abrir o T9Boost e o painel flutuante com o Windows"

[Files]
Source: "{#Origem}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\AVISOS-DE-TERCEIROS.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\T9Boost"; Filename: "{app}\T9Boost.exe"; Comment: "Otimize seu PC. Eleve seu desempenho."
Name: "{autodesktop}\T9Boost"; Filename: "{app}\T9Boost.exe"; Comment: "Otimize seu PC. Eleve seu desempenho."; Tasks: area; Check: CriarAtalho

[Run]
; Em uma atualização pelo aplicativo, vale o que o usuário escolheu nas Configurações, e não a opção marcada na instalação.
Filename: "{app}\T9Boost.exe"; Parameters: "--ativar-inicializacao"; Flags: runasoriginaluser runhidden; Tasks: inicializacao; Check: not IniciadoPeloT9Boost
; Quem já lê a temperatura do processador fica com a autorização guardada, aproveitando a que acabou de dar ao instalador.
Filename: "{app}\T9Boost.exe"; Parameters: "--permitir-leitor"; Flags: runhidden
Filename: "{app}\T9Boost.exe"; Description: "Abrir o T9Boost"; Flags: nowait postinstall skipifsilent runasoriginaluser
; Em uma atualização iniciada pelo próprio aplicativo, quem o abre de novo é DeinitializeSetup, mesmo que a instalação falhe.

[UninstallRun]
; Devolve a aparência original do Windows e apaga o Windhawk baixado pelo T9Boost. O do usuário não é tocado.
Filename: "{app}\T9Boost.exe"; Parameters: "--remover-glass"; Flags: runhidden; RunOnceId: "WindowsGlass"
; A permissão do leitor de temperatura para abrir sem aviso não pode sobreviver à desinstalação.
Filename: "{app}\T9Boost.exe"; Parameters: "--remover-tarefa-leitor"; Flags: runhidden; RunOnceId: "TarefaDoLeitor"
; Devolve o ponteiro do mouse de antes do T9Boost.
Filename: "{app}\T9Boost.exe"; Parameters: "--restaurar-cursor"; Flags: runhidden; RunOnceId: "Cursor"
; Devolve os ícones do Windows de antes do T9Boost.
Filename: "{app}\T9Boost.exe"; Parameters: "--restaurar-icones"; Flags: runhidden; RunOnceId: "Icones"
; Religa o plano de energia de antes do CPU Boost e apaga a cópia criada por ele.
Filename: "{app}\T9Boost.exe"; Parameters: "--restaurar-energia"; Flags: runhidden; RunOnceId: "PlanoDeEnergia"
; Devolve o limite de FPS do CS2 que estava no driver antes do GPU Boost.
Filename: "{app}\T9Boost.exe"; Parameters: "--restaurar-gpu"; Flags: runhidden; RunOnceId: "LimiteDeFps"
Filename: "{app}\T9Boost.exe"; Parameters: "--desativar-inicializacao"; Flags: runhidden; RunOnceId: "Inicializacao"

[UninstallDelete]
; Somente instaladores baixados pelo atualizador. Configurações, histórico e quarentena são tratados em [Code].
Type: filesandordirs; Name: "{localappdata}\T9Boost\updates"

[Code]
var
  JaInstalado: Boolean;

function InitializeSetup: Boolean;
begin
  JaInstalado := RegKeyExists(HKLM64, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{6C2E3F0B-7D0A-4B7E-9C55-2F4C1B7E9A19}_is1');
  Result := True;
end;

{ Em uma atualização silenciosa, não recria o atalho que o usuário apagou. }
function CriarAtalho: Boolean;
begin
  Result := not (JaInstalado and WizardSilent) or FileExists(ExpandConstant('{autodesktop}\T9Boost.lnk'));
end;

function IniciadoPeloT9Boost: Boolean;
begin
  Result := ExpandConstant('{param:T9UPDATE|0}') = '1';
end;

function ComJogoAberto: Boolean;
begin
  Result := ExpandConstant('{param:T9JOGO|0}') = '1';
end;

{ Pede ao T9Boost que feche e espera. Nunca encerra o processo à força: ele pode estar movendo arquivos. }
function FecharT9Boost(const Pasta: String): Boolean;
var
  Codigo, Tentativa: Integer;
begin
  if CheckForMutexes('T9Boost,T9BoostGlass') and FileExists(Pasta + '\T9Boost.exe') then
    Exec(Pasta + '\T9Boost.exe', '--encerrar', '', SW_HIDE, ewWaitUntilTerminated, Codigo);
  Tentativa := 0;
  while CheckForMutexes('T9Boost,T9BoostGlass') and (Tentativa < 60) do
  begin
    Sleep(500);
    Tentativa := Tentativa + 1;
  end;
  Result := not CheckForMutexes('T9Boost,T9BoostGlass');
  { Versões até a 0.1.0-beta.5 podiam deixar o medidor de FPS aberto, o que impediria trocar o arquivo dele. }
  if Result and FileExists(Pasta + '\PresentMon.exe') then
  begin
    Exec(Pasta + '\PresentMon.exe', '--terminate_existing_session --session_name T9Boost-FPS', '', SW_HIDE, ewWaitUntilTerminated, Codigo);
    Exec(Pasta + '\PresentMon.exe', '--terminate_existing_session --session_name T9Boost-Desktop', '', SW_HIDE, ewWaitUntilTerminated, Codigo);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  if FecharT9Boost(ExpandConstant('{app}')) then
    Result := ''
  else
    Result := 'O T9Boost ainda está aberto, provavelmente com uma operação em andamento. Conclua ou cancele a operação, feche o T9Boost e tente novamente. Nada foi alterado.';
end;

function EsperarT9Boost: Boolean;
var
  Tentativa: Integer;
begin
  Tentativa := 0;
  while not CheckForMutexes('T9Boost') and (Tentativa < 40) do
  begin
    Sleep(500);
    Tentativa := Tentativa + 1;
  end;
  { Abrir e fechar em seguida não conta como aberto. }
  if CheckForMutexes('T9Boost') then
    Sleep(3000);
  Result := CheckForMutexes('T9Boost');
end;

{ Quem autorizou o aviso do Windows pode ter usado a senha de outra conta. O Explorador abriria o T9Boost nela. }
function MesmaConta: Boolean;
begin
  Result := CompareText(ExpandConstant('{param:T9CONTA|}'), GetUserNameString) = 0;
  if ExpandConstant('{param:T9CONTA|}') = '' then
    Result := True;
end;

{ Atualização iniciada pelo T9Boost: ele sempre volta a abrir, com a versão nova ou, se algo falhou, com a que ficou.
  Quem abre é o Explorador do Windows, que o executa na conta e com os direitos comuns do usuário. Se ele não abrir, vale o caminho do
  próprio instalador. Repetir não duplica: o T9Boost só aceita uma instância. }
procedure DeinitializeSetup;
var
  Pasta, Programa, Opcoes, Atalho: String;
  Codigo: Integer;
begin
  if not IniciadoPeloT9Boost or CheckForMutexes('T9Boost') then
    Exit;
  if not RegQueryStringValue(HKLM64, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{6C2E3F0B-7D0A-4B7E-9C55-2F4C1B7E9A19}_is1', 'InstallLocation', Pasta) then
    Exit;
  Pasta := RemoveBackslashUnlessRoot(Pasta);
  Programa := Pasta + '\T9Boost.exe';
  if not FileExists(Programa) then
    Exit;
  { Com um jogo aberto, volta na bandeja para não tirar o foco dele. }
  if ComJogoAberto then
    Opcoes := '--segundo-plano';
  Atalho := Pasta + '\Reabrir T9Boost.lnk';
  try
    { O Explorador não recebe parâmetros para o programa; um atalho os leva. }
    CreateShellLink(Atalho, 'T9Boost', Programa, Opcoes, Pasta, '', 0, SW_SHOWNORMAL);
    if MesmaConta and Exec(ExpandConstant('{win}\explorer.exe'), '"' + Atalho + '"', '', SW_SHOWNORMAL, ewNoWait, Codigo) and EsperarT9Boost then
      Log('T9Boost aberto de novo pelo Explorador.')
    else
    begin
      Log('O T9Boost não foi aberto pelo Explorador. Tentando pelo instalador.');
      ExecAsOriginalUser(Programa, Opcoes, Pasta, SW_SHOWNORMAL, ewNoWait, Codigo);
      if EsperarT9Boost then
        Log('T9Boost aberto de novo pelo instalador.')
      else
        Log('O T9Boost não abriu.');
    end;
  except
    Log('Reabertura do T9Boost: ' + GetExceptionMessage);
  end;
  DeleteFile(Atalho);
end;

function InitializeUninstall: Boolean;
begin
  Result := FecharT9Boost(ExpandConstant('{app}'));
  if not Result and not UninstallSilent then
    MsgBox('O T9Boost ainda está aberto. Feche-o e tente desinstalar novamente.', mbError, MB_OK);
end;

{ A quarentena contém arquivos pessoais e nunca é removida pela desinstalação. }
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Dados: String;
  Codigo: Integer;
begin
  { Outros programas podem usar o driver de temperatura: só sai se o T9Boost o instalou e o usuário concordar. }
  if (CurUninstallStep = usUninstall) and not UninstallSilent and RegKeyExists(HKLM64, 'SOFTWARE\T9Boost\PawnIO') then
    if MsgBox('Deseja remover também o driver PawnIO, que o T9Boost instalou para ler a temperatura do processador?' + #13#10#13#10 +
      'Se outro programa de temperatura ou de ventoinhas passou a usá-lo, responda Não.', mbConfirmation, MB_YESNO) = IDYES then
      if not Exec(ExpandConstant('{app}\T9Boost.exe'), '--remover-driver', '', SW_HIDE, ewWaitUntilTerminated, Codigo) or (Codigo <> 0) then
        MsgBox('O driver não foi removido. Remova o PawnIO em Aplicativos instalados.', mbInformation, MB_OK);
  if (CurUninstallStep <> usPostUninstall) or UninstallSilent then
    Exit;
  Dados := ExpandConstant('{localappdata}\T9Boost');
  if not FileExists(Dados + '\t9boost.db') then
    Exit;
  if MsgBox('Deseja remover também as configurações e o histórico do T9Boost?' + #13#10#13#10 +
    'Os arquivos em quarentena não serão excluídos em nenhum caso. Se você reinstalar o T9Boost, eles poderão ser restaurados.',
    mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
  begin
    DeleteFile(Dados + '\t9boost.db');
    DeleteFile(Dados + '\t9boost.db-wal');
    DeleteFile(Dados + '\t9boost.db-shm');
    DelTree(Dados + '\logs', True, True, True);
    RemoveDir(Dados);
  end;
end;
