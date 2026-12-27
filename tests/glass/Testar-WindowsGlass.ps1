<#
Ciclo real do Windows Glass: instala, liga, muda, suspende, derruba o Explorador, desfaz e remove, com o Windhawk verdadeiro.
Altera a aparência e as configurações da máquina. Use somente em máquinas descartáveis, como as do GitHub Actions.
As etapas podem ser divididas entre máquinas. Sem escolher nenhuma, todas rodam nesta, em sequência.
#>
param([Parameter(Mandatory)] [string] $Publicado, [string[]] $Etapas = @('menu', 'icones', 'completo', 'existente'), [switch] $MostrarFotos)
$ErrorActionPreference = 'Stop'
$Etapas = @($Etapas -split ',' | Where-Object { $_ }) # Aceita também uma lista em um texto só, como o pipeline envia.
$conhecidas = 'menu', 'icones', 'pastas', 'zoom', 'completo', 'aparencia', 'vidro', 'ciclo', 'niveis', 'existente'
if (-not $Etapas -or ($Etapas | Where-Object { $_ -notin $conhecidas })) { throw "Etapas válidas: $($conhecidas -join ', ')." }
$ProgressPreference = 'SilentlyContinue'
if ($env:CI -ne 'true') { throw 'Execute somente em uma máquina descartável (CI=true).' }
$saida = 'C:\t9-glass'; $programa = 'C:\t9-glass-app'
New-Item $saida, $programa -ItemType Directory -Force | Out-Null
Copy-Item "$Publicado\*" $programa -Recurse -Force
$arm = $env:RUNNER_ARCH -eq 'ARM64'
$pastaDeModulos = if ($arm) { 'arm64' } else { '64' }
$falhas = @()

Add-Type -AssemblyName System.Drawing, System.Windows.Forms
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class Tela {
  [DllImport("user32.dll")] static extern void keybd_event(byte k, byte s, uint f, UIntPtr e);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h, int x, int y, int w, int t, bool r);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string t);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  public static IntPtr Pasta() { var h = IntPtr.Zero; while ((h = FindWindowEx(IntPtr.Zero, h, "CabinetWClass", null)) != IntPtr.Zero) if (IsWindowVisible(h)) return h; return IntPtr.Zero; }
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern bool SystemParametersInfo(uint a, uint b, string c, uint d);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint x, uint y, uint d, UIntPtr e);
  public static void Teclas(params byte[] k) { foreach (var x in k) keybd_event(x,0,0,UIntPtr.Zero); System.Threading.Thread.Sleep(60); for (int i=k.Length-1;i>=0;i--) keybd_event(k[i],0,2,UIntPtr.Zero); }
}
'@
[void][Tela]::SetProcessDPIAware()
function Foto($nome) {
    $area = [Windows.Forms.Screen]::PrimaryScreen.Bounds
    $imagem = New-Object Drawing.Bitmap $area.Width, $area.Height; $g = [Drawing.Graphics]::FromImage($imagem)
    try { $g.CopyFromScreen(0, 0, 0, 0, $imagem.Size); $imagem.Save("$saida\$(if ($arm) { 'arm' } else { 'x64' })-$nome.jpg", [Drawing.Imaging.ImageFormat]::Jpeg) } catch { "Foto $nome falhou: $_" } finally { $g.Dispose(); $imagem.Dispose() }
}
function AbrirPasta {
    $janela = [Tela]::Pasta()
    if ($janela -eq [IntPtr]::Zero) { Start-Process explorer.exe "$saida\Meus arquivos"; Start-Sleep 5; $janela = [Tela]::Pasta() }
    [void][Tela]::MoveWindow($janela, 120, 80, 1050, 600, $true); [void][Tela]::SetForegroundWindow($janela); Start-Sleep 2
}
# Pior caso para a leitura: metade da tela com uma janela toda branca no tema escuro, ou toda preta no claro.
$atras = New-Object Windows.Forms.Form -Property @{ FormBorderStyle = 'None'; StartPosition = 'Manual'; Location = '0,0'; Size = '620,760'; ShowInTaskbar = $false }
function Fotografar($nivel) {
    Get-Process WWAHost, UserOOBEBroker, wsl -ErrorAction SilentlyContinue | Stop-Process -Force
    $atras.BackColor = if ($nivel -like 'escuro*') { 'White' } else { 'Black' }
    $atras.Show(); $atras.BringToFront(); $atras.Refresh(); [Windows.Forms.Application]::DoEvents()
    AbrirPasta; Foto "$nivel-explorador"
    if ($nivel -like 'barra*') { return }
    [Tela]::Teclas(0x5B); Start-Sleep 3; Foto "$nivel-iniciar"; [Tela]::Teclas(0x1B); Start-Sleep 1
    [Tela]::Teclas(0x5B, 0x41); Start-Sleep 3; Foto "$nivel-rapidas"; [Tela]::Teclas(0x1B); Start-Sleep 1
    [Tela]::Teclas(0x5B, 0x4E); Start-Sleep 3; Foto "$nivel-notificacoes"; [Tela]::Teclas(0x1B); Start-Sleep 1
    # Menu clássico: Shift com o botão direito na área vazia da pasta.
    AbrirPasta; [void][Tela]::SetCursorPos(900, 560); [Tela]::Teclas(0x11, 0x41); [Tela]::Teclas(0x11, 0x41)
    [Tela]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); [Tela]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep 1
    [Tela]::mouse_event(8, 0, 0, 0, [UIntPtr]::Zero); [Tela]::mouse_event(16, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep 2
    [Tela]::Teclas(0x10, 0x79); Start-Sleep 2; [Tela]::Teclas(0x57); [Tela]::Teclas(0x32); Start-Sleep 2; Foto "$nivel-menu"; [Tela]::Teclas(0x1B); [Tela]::Teclas(0x1B); Start-Sleep 1
}
function Relatorio($etapa) {
    $arquivo = "$saida\glass-$etapa.json"
    if (-not (Test-Path $arquivo)) { "SEM RELATÓRIO: $etapa"; $script:falhas += $etapa; return }
    Get-Content $arquivo
    if (-not (Get-Content $arquivo -Raw | ConvertFrom-Json).aprovado) { $script:falhas += $etapa }
}
function Etapa($etapa, $dados, $limite) {
    $env:T9BOOST_DATA = $dados
    $processo = Start-Process "$programa\T9Boost.exe" -ArgumentList '--autoteste-glass', $saida, $etapa -PassThru; $null = $processo.Handle
    $relogio = [Diagnostics.Stopwatch]::StartNew()
    while (-not $processo.HasExited -and $relogio.Elapsed.TotalSeconds -lt $limite) {
        # Em uma máquina nova, o convite de configuração cobre a tela toda sempre que o Explorador recomeça.
        Get-Process WWAHost, UserOOBEBroker -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
        foreach ($pedido in Get-ChildItem "$saida\*.foto") { try { Fotografar $pedido.BaseName } catch { "Fotos de $($pedido.BaseName): $_" }; Remove-Item $pedido }
        Start-Sleep -Milliseconds 300
    }
    if (-not $processo.HasExited) { $processo.Kill(); "A etapa $etapa não terminou em $limite s."; $script:falhas += $etapa }
    "== $etapa em $([int]$relogio.Elapsed.TotalSeconds) s, código $($processo.ExitCode)"
    Relatorio $etapa
}

function MostrarFotos {
    if ($MostrarFotos) {
        foreach ($foto in Get-ChildItem "$saida\*.jpg") { "TELA $($foto.Name) INICIO"; [Convert]::ToBase64String([IO.File]::ReadAllBytes($foto), 'InsertLineBreaks'); "TELA $($foto.Name) FIM" }
    }
}

'== Preparação'
Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion' | Select-Object ProductName, DisplayVersion, CurrentBuild, UBR | Format-List
try { Set-DisplayResolution -Width 1440 -Height 810 -Force | Out-Null } catch { "Resolução mantida: $_" }
# O convite "Concluir a configuração do dispositivo" abre sozinho, em tela cheia, e cobre a barra no meio das medições. É a opção de Notificações do Windows.
$convite = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\UserProfileEngagement'
[void](New-Item $convite -Force)
New-ItemProperty $convite -Name ScoobeSystemSettingEnabled -Value 0 -PropertyType DWord -Force | Out-Null
foreach ($nome in 'WWAHost', 'UserOOBEBroker', 'CloudExperienceHostBroker', 'WebExperienceHostApp') { Get-Process $nome -ErrorAction SilentlyContinue | Stop-Process -Force }
# O agente do GitHub chama o wsl.exe a cada 30 segundos. Sem o WSL instalado, ele abre um terminal pedindo atualização, que cobre a tela e empurra a barra no
# meio das medições. Só nesta máquina descartável, no lugar dele roda um programa do Windows que termina na hora, sem janela.
if ($arm) {
    $wsl = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\wsl.exe'
    [void](New-Item $wsl -Force); New-ItemProperty $wsl -Name Debugger -Value "$env:SystemRoot\System32\systray.exe" -Force | Out-Null
    foreach ($aberto in Get-Process wsl -ErrorAction SilentlyContinue) { $aberto | Stop-Process -Force -ErrorAction SilentlyContinue }
    Start-Sleep 1; Get-Process WindowsTerminal -ErrorAction SilentlyContinue | Where-Object MainWindowTitle -match 'wsl' | Stop-Process -Force -ErrorAction SilentlyContinue
}
# Sem placa de vídeo, o Windows troca os materiais por cor sólida. Só nesta máquina, para as fotos mostrarem o efeito.
New-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\DWM' -Name ForceEffectMode -Value 2 -PropertyType DWord -Force | Out-Null
Stop-Process -Name dwm -Force; Start-Sleep 6
$fundo = New-Object Drawing.Bitmap 1440, 810; $g = [Drawing.Graphics]::FromImage($fundo)
$g.FillRectangle((New-Object Drawing.Drawing2D.LinearGradientBrush ([Drawing.Point]::new(0, 0)), ([Drawing.Point]::new(1440, 810)), ([Drawing.Color]::DeepPink), ([Drawing.Color]::DodgerBlue)), 0, 0, 1440, 810)
foreach ($i in 0..11) { $g.FillEllipse((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(255, (40 * $i) % 255, (90 * $i + 60) % 255, (150 * $i + 30) % 255))), 118 * $i, 62 * ($i % 9) + 40, 160, 160) }
$fundo.Save("$saida\fundo.bmp", [Drawing.Imaging.ImageFormat]::Bmp); $g.Dispose(); $fundo.Dispose()
[void][Tela]::SystemParametersInfo(20, 0, "$saida\fundo.bmp", 3)
New-Item -ItemType Directory -Force "$saida\Meus arquivos\Projetos", "$saida\Meus arquivos\Fotos" | Out-Null
1..12 | ForEach-Object { Set-Content "$saida\Meus arquivos\arquivo $_.txt" ('x' * 900 * $_) }
AbrirPasta; Foto 'original-explorador'

# Os menus Iniciar do T9Boost, com a tecla Windows e o botão de verdade, antes de qualquer módulo entrar no Explorador.
if ('menu' -in $Etapas) {
    $jogos = "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\T9Teste"
    New-Item -ItemType Directory -Force $jogos | Out-Null
    foreach ($nome in 'VALORANT', 'Steam', 'FiveM', 'Roblox Player', 'Epic Games Launcher') { $atalho = (New-Object -ComObject WScript.Shell).CreateShortcut("$jogos\$nome.lnk"); $atalho.TargetPath = 'C:\Windows\System32\' + @{ VALORANT = 'charmap.exe'; Steam = 'msinfo32.exe'; FiveM = 'cleanmgr.exe'; 'Roblox Player' = 'dfrgui.exe'; 'Epic Games Launcher' = 'perfmon.exe' }[$nome]; $atalho.Save() }
    $env:T9BOOST_DATA = 'C:\t9-glass-menu'
    $menu = Start-Process "$programa\T9Boost.exe" -ArgumentList '--autoteste-menu', "$saida\menu" -PassThru; $null = $menu.Handle
    if (-not $menu.WaitForExit(600000)) { $menu.Kill(); 'O autoteste do menu não terminou.' }
    "== menu Iniciar, código $($menu.ExitCode)"
    # Um terminal que abra no meio mexe na barra. A origem dele fica no registro: não pode ser o T9Boost.
    "T9Boost do teste: $($menu.Id)"; Get-CimInstance Win32_Process | Where-Object Name -match '^(WindowsTerminal|OpenConsole|conhost|cmd|powershell|pwsh|wsl)' | Sort-Object CreationDate | ForEach-Object { "console: $($_.CreationDate.ToString('HH:mm:ss')) $($_.ProcessId) de $($_.ParentProcessId) $($_.CommandLine)" }
    Get-Content "$saida\menu\resultado.json" -ErrorAction SilentlyContinue
    if ($menu.ExitCode -ne 0) { $falhas += 'menu Iniciar'; Get-Content C:\t9-glass-menu\logs\* -Tail 60 -ErrorAction SilentlyContinue }
    Get-ChildItem "$saida\menu\*.jpg" -ErrorAction SilentlyContinue | ForEach-Object { Move-Item $_ "$saida\menu-$($_.Name)" -Force }
    Remove-Item $jogos -Recurse
}

# Antes do ciclo: são curtas e recarregam o Explorador. Reprovadas, não há por que esperar o ciclo inteiro.
foreach ($etapa in 'icones', 'pastas', 'zoom') { if ($etapa -in $Etapas) { Etapa $etapa "C:\t9-glass-$etapa" 720 } }
if ($falhas) { Get-Content C:\t9-glass-*\logs\* -Tail 40 -ErrorAction SilentlyContinue; Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = 'Application Error' } -MaxEvents 5 -ErrorAction SilentlyContinue | ForEach-Object Message; MostrarFotos; throw "Reprovado: $($falhas -join ', ')" }
foreach ($etapa in 'completo', 'aparencia', 'vidro', 'ciclo', 'niveis') { if ($etapa -in $Etapas) { Etapa $etapa "C:\t9-glass-$etapa" 1500 } }

if ('existente' -in $Etapas) {
    '== Usuário comum'
    $nome = 't9glass'; $senha = ConvertTo-SecureString ([guid]::NewGuid().ToString('N') + 'aA1!') -AsPlainText -Force
    New-LocalUser $nome -Password $senha -AccountNeverExpires | Out-Null
    try {
        Add-LocalGroupMember -SID 'S-1-5-32-545' -Member $nome
        New-Item 'C:\t9-glass-usuario' -ItemType Directory -Force | Out-Null
        icacls 'C:\t9-glass-usuario' /grant "${nome}:(OI)(CI)M" /Q | Out-Null; icacls $saida /grant "${nome}:(OI)(CI)M" /Q | Out-Null
        $processo = Start-Process cmd.exe -Credential ([pscredential]::new($nome, $senha)) -WorkingDirectory $programa -WindowStyle Hidden -PassThru -ArgumentList "/c set CI=true&& set T9BOOST_DATA=C:\t9-glass-usuario&& $programa\T9Boost.exe --autoteste-glass $saida usuario"
        $null = $processo.Handle
        if (-not $processo.WaitForExit(300000)) { 'A instalação pelo usuário comum não terminou.' }
        Relatorio 'usuario'
    } finally { Remove-LocalUser $nome }

    $modulo = 'windows-11-taskbar-styler'; $versao = '1.11.2'; $biblioteca = "${modulo}_${versao}_345678.dll"
    $instalador = "$saida\windhawk_setup.exe"
    Invoke-WebRequest 'https://github.com/ramensoftware/windhawk/releases/download/v1.7.3/windhawk_setup.exe' -OutFile $instalador
    if ((Get-FileHash $instalador).Hash -ne '5116CC1703384AAC88B8D7A3B57F172AEA5DA32B6DF7355FB2F8247D23813C8F') { throw 'O Windhawk baixado não confere com o hash esperado.' }
    Invoke-WebRequest "https://mods.windhawk.net/mods/$modulo/${versao}_$pastaDeModulos.dll" -OutFile "$saida\modulo.dll"
    function ModuloDoUsuario($raiz, $dados) {
        $destino = "$dados\Mods\$pastaDeModulos"; New-Item $destino -ItemType Directory -Force | Out-Null
        $bin = "$raiz\Compiler\$(if ($arm) { 'aarch64' } else { 'x86_64' })-w64-mingw32\bin"
        Copy-Item "$bin\libc++.dll" "$destino\libc++.whl"; Copy-Item "$bin\libunwind.dll" "$destino\libunwind.whl"; Copy-Item "$bin\windhawk-mod-shim.dll" $destino
        Copy-Item "$saida\modulo.dll" "$destino\$biblioteca"
    }

    '== Windhawk portátil do usuário'
    $portatil = 'C:\WindhawkDoUsuario'
    Start-Process $instalador -ArgumentList "/S /PORTABLE /LANG=1033 /D=$portatil" -Wait
    ModuloDoUsuario $portatil "$portatil\AppData\Engine"
    $ini = "$portatil\AppData\Engine\Mods\$modulo.ini"
    [IO.File]::WriteAllText($ini, "[Mod]`r`nLibraryFileName=$biblioteca`r`nDisabled=0`r`nInclude=explorer.exe`r`nArchitecture=x86-64`r`nVersion=$versao`r`nSettingsChangeTime=1`r`n[Settings]`r`ntheme=`r`n", [Text.UnicodeEncoding]::new($false, $true))
    $antes = (Get-FileHash $ini).Hash
    Start-Process "$portatil\windhawk.exe" '-tray-only'; Start-Sleep 5
    Etapa 'existente' 'C:\t9-glass-portatil' 240
    if ((Get-FileHash $ini).Hash -ne $antes) { 'O módulo do usuário foi alterado.'; $falhas += 'módulo portátil do usuário' }
    Get-ChildItem "$portatil\AppData\Engine\Mods" -Recurse -File | ForEach-Object Name
    Start-Process "$portatil\windhawk.exe" '-exit -wait -timeout 20000' -Wait

    '== Windhawk instalado pelo usuário'
    Start-Process $instalador -ArgumentList '/S /LANG=1033' -Wait; Start-Sleep 5
    Get-Service Windhawk -ErrorAction SilentlyContinue | Format-Table Name, Status
    $servico = (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Services\Windhawk').ImagePath; $servico
    $raiz = Split-Path ($servico -replace '^"([^"]+)".*', '$1'); Get-Content "$raiz\windhawk.ini", "$raiz\Engine\1.7.3\engine.ini"
    ModuloDoUsuario $raiz "$env:ProgramData\Windhawk\Engine"
    $chave = "HKLM:\SOFTWARE\Windhawk\Engine\Mods\$modulo"; New-Item "$chave\Settings" -Force | Out-Null
    foreach ($par in @{ LibraryFileName = $biblioteca; Include = 'explorer.exe'; Architecture = 'x86-64'; Version = $versao }.GetEnumerator()) { New-ItemProperty $chave -Name $par.Key -Value $par.Value -Force | Out-Null }
    foreach ($par in @{ Disabled = 0; SettingsChangeTime = 1 }.GetEnumerator()) { New-ItemProperty $chave -Name $par.Key -Value $par.Value -PropertyType DWord -Force | Out-Null }
    Copy-Item "$saida\glass-existente.json" "$saida\glass-portatil.json"; Remove-Item "$saida\glass-existente.json"
    Etapa 'existente' 'C:\t9-glass-instalado' 240
    if ((Get-ItemProperty $chave).LibraryFileName -ne $biblioteca) { 'O módulo do usuário foi alterado.'; $falhas += 'módulo instalado do usuário' }
    $sobras = Get-ChildItem 'HKLM:\SOFTWARE\Windhawk\Engine\Mods' | ForEach-Object PSChildName; "Módulos restantes: $sobras"
    if (@($sobras).Count -ne 1 -or (Test-Path 'HKLM:\SOFTWARE\T9Boost')) { $falhas += 'restos no Windhawk instalado' }
}

Get-Content C:\t9-glass-*\logs\* -Tail 60 -ErrorAction SilentlyContinue
Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = 'Application Error' } -MaxEvents 10 -ErrorAction SilentlyContinue | ForEach-Object { ($_.Message -split "`n")[0..1] -join ' ' }
MostrarFotos
Start-Sleep 1
if ($falhas) { throw "Windows Glass reprovado: $($falhas -join ', ')" }
'Windows Glass aprovado.'
