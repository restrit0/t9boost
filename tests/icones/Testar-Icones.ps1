<#
Pasta comum do Windows trocada pelo módulo Resource Redirect do Windhawk, medida na janela do Explorador.
Altera a máquina. Use somente em máquinas descartáveis, como as do GitHub Actions.
#>
$ErrorActionPreference = 'Stop'; $ProgressPreference = 'SilentlyContinue'
if ($env:CI -ne 'true') { throw 'Execute somente em uma máquina descartável (CI=true).' }
$pasta = 'C:\t9-icones'; $vista = 'C:\t9-vista'
New-Item $pasta -ItemType Directory -Force | Out-Null
1..6 | ForEach-Object { New-Item "$vista\Pasta $_" -ItemType Directory -Force | Out-Null }; 'a' | Set-Content "$vista\Pasta 1\a.txt"
Add-Type -AssemblyName System.Drawing, System.Windows.Forms

# Biblioteca só de ícones: 3 rosa e 4 azul-claro, para saber qual deles o Explorador usa.
$biblioteca = "$pasta\imageres.dll"
powershell -NoProfile -Command "Add-Type -TypeDefinition 'public class Vazia { }' -OutputAssembly $biblioteca"
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class Recurso {
  [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern IntPtr BeginUpdateResource(string f, bool d);
  [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern bool UpdateResource(IntPtr h, IntPtr t, IntPtr n, ushort l, byte[] d, uint c);
  [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern bool EndUpdateResource(IntPtr h, bool d);
  [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)] struct Info { public int Size; public IntPtr Icon; public int Image, Index; [MarshalAs(UnmanagedType.ByValTStr, SizeConst=260)] public string Path; }
  [DllImport("shell32.dll", CharSet=CharSet.Unicode)] static extern int SHGetStockIconInfo(int id, uint flags, ref Info info);
  [DllImport("shell32.dll", CharSet=CharSet.Unicode)] static extern int Shell_GetCachedImageIndexW(string p, int i, uint f);
  [DllImport("shell32.dll", CharSet=CharSet.Unicode)] static extern void SHUpdateImageW(string p, int i, uint f, int image);
  public static string Redesenhar() { var texto = ""; foreach (var id in new[] { 3, 4 }) { var n = new Info { Size = Marshal.SizeOf(typeof(Info)) }; SHGetStockIconInfo(id, 0x4000, ref n); var v = new Info { Size = n.Size }; SHGetStockIconInfo(id, 0, ref v);
    int c = Shell_GetCachedImageIndexW(v.Path, v.Index, 0); SHUpdateImageW(v.Path, v.Index, 0, c); SHUpdateImageW(v.Path, v.Index, 2, c); texto += id + "=" + v.Path + "," + v.Index + " imagem " + c + "/" + n.Image + "; "; } return texto; }
  [DllImport("shell32.dll", CharSet=CharSet.Unicode)] static extern void SHChangeNotify(int e, uint f, string a, IntPtr b);
  public static void Item(string p) { foreach (var e in new[] { 0x2000, 0x1000, 0x800 }) SHChangeNotify(e, 0x1005, p, IntPtr.Zero); }
  [DllImport("shell32.dll")] public static extern void SHChangeNotify(int e, uint f, IntPtr a, IntPtr b);
  public static byte[] Ico; static IntPtr h; public static void Abrir(string f) { h = BeginUpdateResource(f, true); if (h == IntPtr.Zero) throw new System.ComponentModel.Win32Exception(); }
  public static void Por(int tipo, int id, byte[] d) { if (!UpdateResource(h, (IntPtr)tipo, (IntPtr)id, 1033, d, (uint)d.Length)) throw new System.ComponentModel.Win32Exception(); }
  public static void Fechar() { if (!EndUpdateResource(h, false)) throw new System.ComponentModel.Win32Exception(); }
}
'@
[Recurso]::Abrir($biblioteca); $id = 1; $quadros = @()
foreach ($grupo in @(3, [Drawing.Color]::FromArgb(255, 255, 0, 220)), @(4, [Drawing.Color]::FromArgb(255, 0, 255, 255))) {
    $m = New-Object IO.MemoryStream; $w = New-Object IO.BinaryWriter $m; $lados = 16, 20, 24, 32, 48, 256; $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$lados.Count)
    foreach ($lado in $lados) {
        $imagem = New-Object Drawing.Bitmap $lado, $lado; $g = [Drawing.Graphics]::FromImage($imagem); $g.Clear($grupo[1]); $g.Dispose(); $p = New-Object IO.MemoryStream; $imagem.Save($p, [Drawing.Imaging.ImageFormat]::Png); $imagem.Dispose()
        [Recurso]::Por(3, $id, $p.ToArray()); if ($grupo[0] -eq 3) { $quadros += , @($lado, $p.ToArray()) }; $w.Write([byte]($lado % 256)); $w.Write([byte]($lado % 256)); $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$p.Length); $w.Write([uint16]$id); $id++
    }
    [Recurso]::Por(14, $grupo[0], $m.ToArray())
}
[Recurso]::Fechar()
$m = New-Object IO.MemoryStream; $w = New-Object IO.BinaryWriter $m; $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$quadros.Count); $posicao = 6 + 16 * $quadros.Count
foreach ($q in $quadros) { $w.Write([byte]($q[0] % 256)); $w.Write([byte]($q[0] % 256)); $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$q[1].Length); $w.Write([uint32]$posicao); $posicao += $q[1].Length }
foreach ($q in $quadros) { $w.Write([byte[]]$q[1]) }
[Recurso]::Ico = $m.ToArray()

function Medir($nome) {
    $casca = New-Object -ComObject Shell.Application; $casca.MinimizeAll(); Start-Sleep 1; $casca.Open($vista); Start-Sleep 3
    $janela = $casca.Windows() | Where-Object { $_.LocationURL -like '*t9-vista*' } | Select-Object -First 1
    if (-not $janela) { "$nome : sem janela"; return }
    foreach ($modo in @(4, 16), @(1, 96)) {
        $janela.Document.CurrentViewMode = $modo[0]; $janela.Document.IconSize = $modo[1]; Start-Sleep 2
        $b = [Windows.Forms.Screen]::PrimaryScreen.Bounds; $foto = New-Object Drawing.Bitmap $b.Width, $b.Height; $g = [Drawing.Graphics]::FromImage($foto); $g.CopyFromScreen(0, 0, 0, 0, $foto.Size); $g.Dispose()
        $rosa = 0; $azul = 0; $amarela = 0
        for ($y = 0; $y -lt $b.Height; $y += 3) { for ($x = 0; $x -lt $b.Width; $x += 3) { $c = $foto.GetPixel($x, $y); if ($c.R -gt 235 -and $c.G -lt 40 -and $c.B -gt 200) { $rosa++ } elseif ($c.R -lt 20 -and $c.G -gt 240 -and $c.B -gt 240) { $azul++ } elseif ($c.R -gt 240 -and $c.G -gt 180 -and $c.G -lt 235 -and $c.B -lt 160) { $amarela++ } } }
        "$nome $($modo[1]) : rosa $rosa, azul $azul, amarela $amarela"
        if ($modo[1] -eq 96) { $menor = New-Object Drawing.Bitmap $foto, 640, 480; $m = New-Object IO.MemoryStream; $menor.Save($m, [Drawing.Imaging.ImageFormat]::Jpeg); "FOTO $([Convert]::ToBase64String($m.ToArray()))"; $menor.Dispose() }
        $foto.Dispose()
    }
    $janela.Quit(); Start-Sleep 1
}

$instalador = "$pasta\windhawk_setup.exe"; $raiz = "$pasta\Windhawk"; $modulo = 'icon-resource-redirect'; $arquivo = "${modulo}_1.3_345678.dll"
Invoke-WebRequest 'https://github.com/ramensoftware/windhawk/releases/download/v1.7.3/windhawk_setup.exe' -OutFile $instalador
if ((Get-FileHash $instalador).Hash -ne '5116CC1703384AAC88B8D7A3B57F172AEA5DA32B6DF7355FB2F8247D23813C8F') { throw 'O Windhawk baixado não confere com o hash esperado.' }
Start-Process $instalador -ArgumentList "/S /PORTABLE /LANG=1033 /D=$raiz" -Wait
$destino = "$raiz\AppData\Engine\Mods\64"; New-Item $destino -ItemType Directory -Force | Out-Null
Invoke-WebRequest "https://mods.windhawk.net/mods/$modulo/1.3_64.dll" -OutFile "$destino\$arquivo"
if ((Get-FileHash "$destino\$arquivo").Hash -ne '16C7AAA14837F0248CD86CB31B7313A7F7618737E7DB3F464FE77DC450BA58E9') { throw 'O módulo baixado não confere com o hash esperado.' }
$bin = "$raiz\Compiler\x86_64-w64-mingw32\bin"; Copy-Item "$bin\libc++.dll" "$destino\libc++.whl"; Copy-Item "$bin\libunwind.dll" "$destino\libunwind.whl"; Copy-Item "$bin\windhawk-mod-shim.dll" $destino
[IO.File]::WriteAllText("$raiz\AppData\Engine\Mods\$modulo.ini", "[Mod]`r`nLibraryFileName=$arquivo`r`nDisabled=0`r`nInclude=explorer.exe`r`nArchitecture=x86-64`r`nVersion=1.3`r`nSettingsChangeTime=1`r`n[Settings]`r`niconTheme=`r`ndisableThumbnails=1`r`nallResourceRedirect=0`r`nredirectionResourcePaths[0].original=%SystemRoot%\System32\imageres.dll`r`nredirectionResourcePaths[0].redirect=$biblioteca`r`n", [Text.UnicodeEncoding]::new($false, $true))

function Avisar { [Recurso]::SHChangeNotify(0x08000000, 0x1000, [IntPtr]::Zero, [IntPtr]::Zero); Start-Sleep 1 }
# Pastas pessoais, na janela da pasta do usuário: qual aviso faz o Explorador trocar o desenho sem reabrir.
$pessoais = [ordered]@{ Desktop = 'B4BFCC3A-DB2C-424C-B029-7FE99A87C641'; Documents = 'd3162b92-9365-467a-956b-92703aca08af'; Downloads = '088e3905-0323-4b02-9826-5d99428e115f'; Music = '3dfdf296-dbec-4fb4-81d1-6a3438bcf4de'; Pictures = '24ad3ad4-a569-4530-98e1-ab02f9417aa8'; Videos = 'f86fa3ab-70d2-4fc7-9c99-fcbf05467f3a' }
[IO.File]::WriteAllBytes("$pasta\rosa.ico", [Recurso]::Ico)
$comuns = $vista; $vista = $env:USERPROFILE; foreach ($n in $pessoais.Keys) { New-Item "$vista\$n" -ItemType Directory -Force | Out-Null }
Medir 'pessoais original'
foreach ($g in $pessoais.Values) { $c = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\CLSID\{$g}\DefaultIcon"; New-Item $c -Force | Out-Null; Set-ItemProperty $c '(default)' "$pasta\rosa.ico,0" }
Avisar; Medir 'pessoais avisado'
foreach ($n in $pessoais.Keys) { [Recurso]::Item("$vista\$n") }; Start-Sleep 1; Medir 'pessoais avisadas uma a uma'
$vista = $comuns
$sacola = 'HKCU:\Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\Bags\AllFolders\Shell'; New-Item $sacola -Force | Out-Null
Medir 'original'
foreach ($logo in "$pasta\rosa.ico", "$pasta\rosa.ico,0", "$biblioteca,-3") { Set-ItemProperty $sacola Logo $logo; Avisar; Medir "logo $logo" }
Remove-ItemProperty $sacola Logo; Avisar; Medir 'logo retirado'
Start-Process "$raiz\windhawk.exe" '-tray-only'; Start-Sleep 4; [Recurso]::Redesenhar(); Start-Sleep 2; Medir 'modulo e imagens pedidas de novo'
Start-Process "$raiz\windhawk.exe" '-exit -wait -timeout 20000' -Wait; [Recurso]::Redesenhar(); Start-Sleep 2; Medir 'desligado e pedidas de novo'
throw 'Medido. O ciclo do Windows Glass roda na outra máquina.'
