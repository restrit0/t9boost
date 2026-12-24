$ErrorActionPreference = 'Continue'
$raiz = 'C:\sonda'; New-Item -ItemType Directory -Force $raiz | Out-Null
function Titulo($t) { "`n===== $t =====" }
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
Add-Type @'
using System; using System.Runtime.InteropServices; using System.Text;
public static class W {
  [DllImport("user32.dll")] public static extern void keybd_event(byte k, byte s, uint f, UIntPtr e);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h, int x, int y, int w, int t, bool r);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string t);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern bool SystemParametersInfo(uint a, uint b, string c, uint d);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint p);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint x, uint y, uint d, UIntPtr e);
  public static void Keys(params byte[] k) { foreach (var x in k) keybd_event(x,0,0,UIntPtr.Zero); System.Threading.Thread.Sleep(60); for (int i=k.Length-1;i>=0;i--) keybd_event(k[i],0,2,UIntPtr.Zero); }
}
'@
[W]::SetProcessDPIAware() | Out-Null
$maq = if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64' -or $env:RUNNER_ARCH -eq 'ARM64') { 'arm' } else { 'x64' }
$script:fotos = @()
function Foto($nome) {
  $b = [Windows.Forms.Screen]::PrimaryScreen.Bounds
  $i = New-Object Drawing.Bitmap $b.Width, $b.Height; $g = [Drawing.Graphics]::FromImage($i)
  try { $g.CopyFromScreen(0,0,0,0,$i.Size); $f = "$raiz\$maq-$nome.jpg"
    $c = [Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | Where-Object MimeType -eq 'image/jpeg'
    $p = New-Object Drawing.Imaging.EncoderParameters 1; $p.Param[0] = New-Object Drawing.Imaging.EncoderParameter ([Drawing.Imaging.Encoder]::Quality), 60L
    $i.Save($f, $c, $p); $script:fotos += $f } catch { "Foto $nome falhou: $_" } finally { $g.Dispose(); $i.Dispose() }
}
Titulo 'Sistema'
Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion' | Select-Object ProductName, DisplayVersion, CurrentBuild, UBR, EditionID | Format-List
Get-Process explorer, StartMenuExperienceHost, ShellExperienceHost, ShellHost, SearchHost, dwm -ErrorAction SilentlyContinue | Select-Object Name, Id, SessionId | Format-Table
try { Set-DisplayResolution -Width 1600 -Height 900 -Force } catch { "Resolução mantida: $_" }

if ($maq -eq 'arm') {
  Get-Process | Where-Object MainWindowTitle | Select-Object Name, Id, MainWindowTitle | Format-Table
  New-Item 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\OOBE' -Force | New-ItemProperty -Name DisablePrivacyExperience -Value 1 -Force | Out-Null
  foreach ($n in 'WWAHost', 'UserOOBEBroker', 'CloudExperienceHostBroker', 'WebExperienceHostApp', 'oobe*', 'FirstLogonAnim') { Get-Process $n -ErrorAction SilentlyContinue | ForEach-Object { "fecha $($_.Name)"; Stop-Process $_ -Force } }
  Start-Sleep 5
}
Get-ItemProperty 'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Themes\Personalize'
New-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\DWM' -Name ForceEffectMode -Value 2 -PropertyType DWord -Force | Out-Null
New-ItemProperty 'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Themes\Personalize' -Name EnableTransparency -Value 1 -PropertyType DWord -Force | Out-Null
Stop-Process -Name dwm -Force; Start-Sleep 8; Get-Process dwm | Select-Object Id
Titulo 'Origem do instalador'
$ProgressPreference = 'SilentlyContinue'
#(Invoke-RestMethod 'https://api.github.com/repos/ramensoftware/windhawk/releases?per_page=6') | ForEach-Object { "$($_.tag_name) pre=$($_.prerelease) $($_.published_at)"; $_.assets | ForEach-Object { "   $($_.name) $($_.size) $($_.digest)" } }
$inst = "$raiz\windhawk_setup.exe"
Invoke-WebRequest 'https://github.com/ramensoftware/windhawk/releases/download/v1.7.3/windhawk_setup.exe' -OutFile $inst
Get-Item $inst | ForEach-Object { "$($_.Length) $($_.VersionInfo.FileVersion) $((Get-FileHash $_).Hash)" }
Get-AuthenticodeSignature $inst | ForEach-Object { "$($_.Status) | $($_.SignerCertificate.Subject) | $($_.SignerCertificate.Issuer) | carimbo $($_.TimeStamperCertificate.Subject)" }
$t = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($inst)); if ($t -match 'requestedExecutionLevel[^>]+') { $matches[0] }
$t = $null

Titulo 'Extração portátil'
$dir = "$env:LOCALAPPDATA\SondaGlass\Windhawk"
New-Item -ItemType Directory -Force (Split-Path $dir) | Out-Null
$r = [Diagnostics.Stopwatch]::StartNew()
$env:__COMPAT_LAYER = 'RunAsInvoker'
$p = Start-Process $inst -ArgumentList "/S /PORTABLE /LANG=1033 /D=$dir" -PassThru
if (-not $p.WaitForExit(240000)) { $p.Kill(); 'não terminou' }
"código $($p.ExitCode) em $($r.Elapsed.TotalSeconds) s"
Get-Process windhawk*, VSCodium -ErrorAction SilentlyContinue | Select-Object Name, Id, Path
if (-not (Test-Path $dir)) { 'NAO EXTRAIU'; Get-ChildItem $env:LOCALAPPDATA\SondaGlass -Recurse | Select-Object -First 20; Get-ChildItem 'C:\Program Files\Windhawk', 'C:\ProgramData\Windhawk' -ErrorAction SilentlyContinue }
Get-ChildItem $dir | ForEach-Object { $s = if ($_.PSIsContainer) { (Get-ChildItem $_ -Recurse -File | Measure-Object Length -Sum).Sum } else { $_.Length }; "{0,10:N1} MB  {1}" -f ($s/1MB), $_.Name }
Get-ChildItem $dir -Recurse -Filter *.ini | Where-Object FullName -notmatch 'VSCodium|Compiler' | ForEach-Object { "--- $($_.FullName)"; Get-Content $_ }
Get-ChildItem "$dir\Engine", "$dir\AppData", "$dir\Data" -Recurse -Depth 3 -ErrorAction SilentlyContinue | Select-Object FullName, Length | Format-Table -AutoSize | Out-String -Width 200
Get-ChildItem $dir -Recurse -Include windhawk*.exe, windhawk.dll | ForEach-Object { "$((Get-AuthenticodeSignature $_).Status) $((Get-FileHash $_).Hash) $($_.FullName)" }
icacls $dir; icacls "$dir\AppData"; icacls "$dir\Engine"
Get-Service *windhawk* ; Get-ItemProperty 'HKLM:\SOFTWARE\Windhawk*' -ErrorAction SilentlyContinue; Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
Get-ChildItem HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall | Where-Object { (Get-ItemProperty $_.PSPath).DisplayName -match 'Windhawk' }

Titulo 'Módulos'
$mods = 'windows-11-file-explorer-styler', 'windows-11-taskbar-styler', 'windows-11-start-menu-styler', 'windows-11-notification-center-styler', 'explorer-translucent-menus'
$sub = if ($maq -eq 'arm') { 'arm64' } else { '64' }
$ver = @{}
foreach ($m in $mods) {
  $v = (Invoke-WebRequest "https://mods.windhawk.net/mods/$m/versions.json").Content | ConvertFrom-Json
  "$m : " + (($v | Select-Object -Last 4 | ForEach-Object { $_ | ConvertTo-Json -Compress }) -join ' ')
  $u = @($v | Where-Object { -not $_.prerelease })[-1].version; $ver[$m] = $u
  foreach ($a in '64', 'arm64') {
    $f = "$raiz\$m-$a.dll"; try { $q = Invoke-WebRequest "https://mods.windhawk.net/mods/$m/${u}_$a.dll" -OutFile $f -PassThru; "$m $u $a $((Get-Item $f).Length) $((Get-FileHash $f).Hash) $((Get-AuthenticodeSignature $f).Status)" } catch { "$m $u $a falhou: $_" }
  }
}
$ed = if (Test-Path "$dir\AppData") { "$dir\AppData\Engine" } else { "$dir\Data\Engine" }
"Dados do motor: $ed"
icacls $dir /grant '*S-1-15-2-1:(OI)(CI)(RX)' '*S-1-15-2-2:(OI)(CI)(RX)' /T /Q | Select-Object -Last 1
New-Item -ItemType Directory -Force "$ed\Mods\$sub", "$ed\ModsWritable" | Out-Null
icacls "$ed\ModsWritable" /grant '*S-1-15-2-1:(OI)(CI)(M)' '*S-1-15-2-2:(OI)(CI)(M)' /Q | Select-Object -Last 1

function Ini($arquivo, $secoes) {
  $s = foreach ($k in $secoes.Keys) { "[$k]"; foreach ($n in $secoes[$k].Keys) { "$n=$($secoes[$k][$n])" } }
  [IO.File]::WriteAllText($arquivo, ($s -join "`r`n") + "`r`n", [Text.UnicodeEncoding]::new($false, $true))
}
$alvo = @{ 'windows-11-file-explorer-styler'='explorer.exe'; 'windows-11-taskbar-styler'='explorer.exe'; 'windows-11-start-menu-styler'='StartMenuExperienceHost.exe|SearchHost.exe|SearchApp.exe'; 'windows-11-notification-center-styler'='ShellExperienceHost.exe|ShellHost.exe'; 'explorer-translucent-menus'='explorer.exe' }
$script:tempo = [int][DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
function Modulo($m, $ajustes, $desligado = 0) {
  $script:tempo++
  Ini "$ed\Mods\$m.ini" ([ordered]@{ Mod = [ordered]@{ LibraryFileName="${m}_$($ver[$m])_100001.dll"; Disabled=$desligado; LoggingEnabled=0; DebugLoggingEnabled=0; Include=$alvo[$m]; Exclude=''; IncludeCustom=''; ExcludeCustom=''; IncludeExcludeCustomOnly=0; PatternsMatchCriticalSystemProcesses=0; Architecture='x86-64'; Version=$ver[$m]; SettingsChangeTime=$script:tempo }; Settings = $ajustes })
}
$alvoComp = if ($maq -eq 'arm') { 'aarch64-w64-mingw32' } else { 'x86_64-w64-mingw32' }
Get-ChildItem "$dir\Compiler" -Depth 0 | ForEach-Object Name
Get-ChildItem "$dir\Compiler\$alvoComp\bin" | ForEach-Object { "$($_.Name) $($_.Length) $((Get-FileHash $_).Hash)" }
Copy-Item "$dir\Compiler\$alvoComp\bin\libc++.dll" "$ed\Mods\$sub\libc++.whl"
Copy-Item "$dir\Compiler\$alvoComp\bin\libunwind.dll" "$ed\Mods\$sub\libunwind.whl"
Copy-Item "$dir\Compiler\$alvoComp\bin\windhawk-mod-shim.dll" "$ed\Mods\$sub\windhawk-mod-shim.dll"
Remove-Item "$dir\Compiler", "$dir\UI" -Recurse -Force
"Sobra: {0:N1} MB" -f ((Get-ChildItem $dir -Recurse -File | Measure-Object Length -Sum).Sum / 1MB)
foreach ($m in $mods) { Copy-Item "$raiz\$m-$sub.dll" "$ed\Mods\$sub\${m}_$($ver[$m])_100001.dll"
  Ini "$ed\ModsWritable\$m.ini" ([ordered]@{ LocalStorage = [ordered]@{ statsTimerLastTime = 'FFFFFFFFFFFFFFFF' } }) }
Ini "$dir\AppData\settings.ini" ([ordered]@{ Settings = [ordered]@{ Language='pt-BR'; DisableUpdateCheck=1; HideTrayIcon=1; DontAutoShowToolkit=1; DisableToolkitHotkey=1; ModTasksDialogDelay=600000 } })
Ini "$ed\settings.ini" ([ordered]@{ Settings = [ordered]@{ Include='explorer.exe|StartMenuExperienceHost.exe|SearchHost.exe|SearchApp.exe|ShellExperienceHost.exe|ShellHost.exe'; Exclude='*' } })
function Aplicar($nivel, $desligado = 0) {
  $c = '{ThemeResource SystemChromeMediumColor}'
  $pincel = @{ leve = "<WindhawkBlur BlurAmount=`"6`" TintColor=`"$c`" TintOpacity=`"0.75`"/>"; medio = "<WindhawkBlur BlurAmount=`"15`" TintColor=`"$c`" TintOpacity=`"0.55`"/>"; intenso = "<WindhawkBlur BlurAmount=`"30`" TintColor=`"$c`" TintOpacity=`"0.3`"/>" }[$nivel]
  $fundo = @{ leve='micaAlt'; medio='acrylic'; intenso='acrylicblur' }[$nivel]
  $tema = @{ leve='Translucent Explorer11'; medio='Translucent Explorer11'; intenso='Translucent Explorer11' }[$nivel]
  Modulo 'windows-11-file-explorer-styler' ([ordered]@{ theme=$tema; backgroundTranslucentEffect=$fundo; 'styleConstants[0]'="CommonBgBrush=<SolidColorBrush Color=`"$c`" Opacity=`"0.3`"/>" }) $desligado
  Modulo 'windows-11-taskbar-styler' ([ordered]@{ theme='TranslucentTaskbar'; 'styleConstants[0]'="CommonBgBrush=$pincel" }) $desligado
  Modulo 'windows-11-start-menu-styler' ([ordered]@{ theme='TranslucentStartMenu'; 'styleConstants[0]'="CommonBgBrush=$pincel" }) $desligado
  Modulo 'windows-11-notification-center-styler' ([ordered]@{ theme='TranslucentShell'; 'styleConstants[0]'="CommonBgBrush=$pincel" }) $desligado
  Modulo 'explorer-translucent-menus' ([ordered]@{ 'materialsAndTint.backgroundEffect'='acrylic'; 'materialsAndTint.tintOpacity'= @{ leve=70; medio=50; intenso=30 }[$nivel]; 'hoverHighlight.selectionFade'='instant' }) $desligado
}

Titulo 'Papel de parede e Explorador'
$b = New-Object Drawing.Bitmap 1600, 900; $g = [Drawing.Graphics]::FromImage($b)
$g.FillRectangle((New-Object Drawing.Drawing2D.LinearGradientBrush ([Drawing.Point]::new(0,0)), ([Drawing.Point]::new(1600,900)), ([Drawing.Color]::DeepPink), ([Drawing.Color]::DodgerBlue)), 0,0,1600,900)
foreach ($i in 0..11) { $g.FillEllipse((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(255, (40*$i)%255, (90*$i+60)%255, (150*$i+30)%255))), 130*$i, 70*($i%9)+40, 180, 180) }
$b.Save("$raiz\fundo.bmp", [Drawing.Imaging.ImageFormat]::Bmp); $g.Dispose(); $b.Dispose()
[W]::SystemParametersInfo(20, 0, "$raiz\fundo.bmp", 3)
$pasta = "$raiz\Meus arquivos"; New-Item -ItemType Directory -Force "$pasta\Projetos", "$pasta\Fotos", "$pasta\Documentos" | Out-Null
1..14 | ForEach-Object { Set-Content "$pasta\arquivo $_.txt" ('x' * 900 * $_) }
function AbrirPasta { Get-Process WindowsTerminal, wsl -ErrorAction SilentlyContinue | ForEach-Object { [W]::ShowWindow($_.MainWindowHandle, 6) } | Out-Null; Start-Process explorer.exe $pasta; Start-Sleep 5; $h = [W]::FindWindow('CabinetWClass', [NullString]::Value); [W]::MoveWindow($h, 180, 90, 1150, 640, $true) | Out-Null; [W]::SetForegroundWindow($h) | Out-Null; Start-Sleep 2; $h }
$h = AbrirPasta; "Explorador: $h"
Foto '00-original'
[W]::Keys(0x5B); Start-Sleep 4; Foto '00-original-iniciar'; [W]::Keys(0x1B); Start-Sleep 1
[W]::Keys(0x5B, 0x41); Start-Sleep 4; Foto '00-original-rapidas'; [W]::Keys(0x1B); Start-Sleep 1
[W]::Keys(0x5B, 0x4E); Start-Sleep 4; Foto '00-original-notificacoes'; [W]::Keys(0x1B); Start-Sleep 1

function Estado {
  Get-ChildItem "$ed\ModsWritable\mod-status" -ErrorAction SilentlyContinue | ForEach-Object {
    $txt = try { $s = [IO.File]::Open($_.FullName, 'Open', 'Read', 'ReadWrite,Delete'); $l = New-Object IO.StreamReader $s, ([Text.Encoding]::Unicode); $l.ReadToEnd(); $l.Dispose() } catch { "?? $_" }
    $id = $_.Name.Split('_')[2]; "$($_.Name) [$((Get-Process -Id $id -ErrorAction SilentlyContinue).Name)] = $txt" }
  Get-ChildItem "$ed\ModsWritable\mod-task" -ErrorAction SilentlyContinue | ForEach-Object { "tarefa: $($_.Name)" }
}
Titulo 'Ligar'
$antes = (Get-Process explorer).Id -join ','
Aplicar 'leve'
$d = Start-Process "$dir\windhawk.exe" -ArgumentList '-tray-only' -PassThru
foreach ($i in 1..18) { Start-Sleep 5; "+$($i*5)s"; Estado; if (-not (Get-ChildItem "$ed\ModsWritable\mod-task" -ErrorAction SilentlyContinue) -and $i -ge 4) { break } }
"windhawk vivo: $(-not $d.HasExited)"
function Fotos($n) {
  $h = [W]::FindWindow('CabinetWClass', [NullString]::Value); [W]::SetForegroundWindow($h) | Out-Null; Start-Sleep 2; Foto "$n-explorador"
  [W]::Keys(0x5B); Start-Sleep 4; Foto "$n-iniciar"; [W]::Keys(0x1B); Start-Sleep 1
  [W]::Keys(0x5B, 0x41); Start-Sleep 4; Foto "$n-rapidas"; [W]::Keys(0x1B); Start-Sleep 1
  [W]::Keys(0x5B, 0x4E); Start-Sleep 4; Foto "$n-notificacoes"; [W]::Keys(0x1B); Start-Sleep 1
  [W]::SetForegroundWindow($h) | Out-Null; [W]::SetCursorPos(700, 600) | Out-Null; [W]::mouse_event(8,0,0,0,[UIntPtr]::Zero); [W]::mouse_event(16,0,0,0,[UIntPtr]::Zero); Start-Sleep 3; Foto "$n-menu-novo"; [W]::Keys(0x1B); Start-Sleep 1
  [W]::Keys(0x10, 0x79); Start-Sleep 3; Foto "$n-menu-classico"; [W]::Keys(0x1B); Start-Sleep 1
}
Fotos '1-leve'
Titulo 'Processos alcançados'
Get-Process | ForEach-Object { $q = $_; try { $q.Modules | Where-Object { $_.FileName -like "$dir*" } | ForEach-Object { "$($q.Name) ($($q.Id)): $($_.ModuleName)" } } catch {} } | Sort-Object -Unique
tasklist /m windhawk.dll
Titulo 'Consumo'
$c0 = $d.TotalProcessorTime; Start-Sleep 20; $d.Refresh(); "windhawk.exe: $([math]::Round($d.PrivateMemorySize64/1MB,1)) MB privados, WS $([math]::Round($d.WorkingSet64/1MB,1)), CPU em 20 s: $(($d.TotalProcessorTime-$c0).TotalMilliseconds) ms"
Aplicar 'medio'; Start-Sleep 6; Fotos '2-medio'
Aplicar 'intenso'; Start-Sleep 6; Fotos '3-intenso'
Titulo 'Escuro'
$t = 'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Themes\Personalize'
Set-ItemProperty $t AppsUseLightTheme 0 -Type DWord; Set-ItemProperty $t SystemUsesLightTheme 0 -Type DWord; Set-ItemProperty $t EnableTransparency 1 -Type DWord
Add-Type 'using System;using System.Runtime.InteropServices;public static class T{[DllImport("user32.dll",CharSet=CharSet.Unicode)]public static extern IntPtr SendMessageTimeout(IntPtr h,uint m,IntPtr w,string l,uint f,uint t,out IntPtr r);}'
$q = [IntPtr]::Zero; [T]::SendMessageTimeout([IntPtr]0xffff, 0x1A, [IntPtr]::Zero, 'ImmersiveColorSet', 2, 3000, [ref]$q) | Out-Null; Start-Sleep 6
Fotos '5-escuro-intenso'; Aplicar 'leve'; Start-Sleep 6; Fotos '6-escuro-leve'; Aplicar 'medio'; Start-Sleep 6; Fotos '7-escuro-medio'
Titulo 'Desligar'
$d2 = Get-Process explorer | ForEach-Object { $_.Id }
Aplicar 'leve' 1; Start-Sleep 5; Estado; Fotos '4-desligado'
"explorer antes: $antes  depois: $((Get-Process explorer).Id -join ',')"
Start-Process "$dir\windhawk.exe" -ArgumentList '-exit -wait -timeout 20000' -Wait
Start-Sleep 3; "windhawk encerrado: $((Get-Process windhawk -ErrorAction SilentlyContinue) -eq $null)"; tasklist /m windhawk.dll
Titulo 'Falhas do Explorador'
Get-WinEvent -FilterHashtable @{ LogName='Application'; ProviderName='Application Error'; StartTime=(Get-Date).AddMinutes(-20) } -ErrorAction SilentlyContinue | ForEach-Object { $_.Message.Split("`n")[0..4] -join ' ' }
foreach ($f in $script:fotos) { $n = [IO.Path]::GetFileName($f); "TELA $n INICIO"; [Convert]::ToBase64String([IO.File]::ReadAllBytes($f), 'InsertLineBreaks'); "TELA $n FIM" }
exit 0
