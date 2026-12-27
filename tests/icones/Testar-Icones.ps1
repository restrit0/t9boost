<#
Troca de ícones do Windows, medida no próprio Windows: cada ícone é pedido ao sistema por um processo novo, como o Explorador faz.
Altera o registro da máquina. Use somente em máquinas descartáveis, como as do GitHub Actions.
#>
param([switch] $Mecanismos)
$ErrorActionPreference = 'Stop'
if ($env:CI -ne 'true') { throw 'Execute somente em uma máquina descartável (CI=true).' }
$pasta = 'C:\t9-icones'; New-Item $pasta, "$pasta\Comum", "$pasta\Cheia" -ItemType Directory -Force | Out-Null
'a' | Set-Content "$pasta\Cheia\a.txt"
Add-Type -AssemblyName System.Drawing

# Um ícone de uma cor só por item: a cor vista diz de onde o Windows tirou o desenho.
function CriarIcone($arquivo, [Drawing.Color] $cor) {
    $quadros = foreach ($lado in 16, 32, 48, 256) {
        $imagem = New-Object Drawing.Bitmap $lado, $lado; $g = [Drawing.Graphics]::FromImage($imagem); $g.Clear($cor); $g.Dispose()
        $m = New-Object IO.MemoryStream; $imagem.Save($m, [Drawing.Imaging.ImageFormat]::Png); $imagem.Dispose(); , @($lado, $m.ToArray())
    }
    $saida = New-Object IO.BinaryWriter ([IO.File]::Create($arquivo)); $saida.Write([uint16]0); $saida.Write([uint16]1); $saida.Write([uint16]$quadros.Count)
    $posicao = 6 + 16 * $quadros.Count
    foreach ($q in $quadros) { $saida.Write([byte]($q[0] % 256)); $saida.Write([byte]($q[0] % 256)); $saida.Write([uint16]0); $saida.Write([uint16]1); $saida.Write([uint16]32); $saida.Write([uint32]$q[1].Length); $saida.Write([uint32]$posicao); $posicao += $q[1].Length }
    foreach ($q in $quadros) { $saida.Write([byte[]]$q[1]) }
    $saida.Close()
}

@'
param($lista, $lado = 48)
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class Icone {
  [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IFactory { [PreserveSig] int GetImage(long size, int flags, out IntPtr bitmap); }
  [DllImport("shell32.dll", CharSet=CharSet.Unicode, PreserveSig=false)] static extern void SHCreateItemFromParsingName(string n, IntPtr c, ref Guid i, [MarshalAs(UnmanagedType.Interface)] out IFactory f);
  [DllImport("gdi32.dll")] static extern int GetObject(IntPtr h, int s, out Bitmap b);
  [DllImport("gdi32.dll")] static extern int GetBitmapBits(IntPtr h, int c, byte[] b);
  [DllImport("shlwapi.dll", CharSet=CharSet.Unicode)] static extern int AssocQueryString(int f, int s, string a, string e, System.Text.StringBuilder o, ref int c);
  [StructLayout(LayoutKind.Sequential)] struct Bitmap { public int Type, Width, Height, Stride; public short Planes, Bits; public IntPtr Data; }
  public static string Ler(string nome, int lado) {
    try { var id = new Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"); IFactory f; SHCreateItemFromParsingName(nome, IntPtr.Zero, ref id, out f); IntPtr h; int r = f.GetImage(((long)lado << 32) | (uint)lado, 4, out h); if (r != 0) return "erro " + r.ToString("X");
      Bitmap b; GetObject(h, Marshal.SizeOf(typeof(Bitmap)), out b); var p = new byte[b.Stride * b.Height]; GetBitmapBits(h, p.Length, p); int i = b.Stride * (b.Height / 2) + b.Width / 2 * 4; return p[i + 2].ToString("X2") + p[i + 1].ToString("X2") + p[i].ToString("X2"); } catch (Exception e) { return e.GetType().Name; } }
  public static string Tipo(string ext) { var s = new System.Text.StringBuilder(300); int n = 300; return AssocQueryString(0, 20, ext, null, s, ref n) == 0 ? s.ToString() : ""; }
}
"@
foreach ($linha in Get-Content $lista) { $nome, $alvo = $linha -split '\|', 2; if ($nome -like 'tipo *') { "$nome|$([Icone]::Tipo($alvo))" } else { "$nome|$([Icone]::Ler($alvo, $lado))" } }
'@ | Set-Content "$pasta\ler.ps1" -Encoding utf8

$conhecidas = [ordered]@{ Desktop = @('Desktop', 'B4BFCC3A-DB2C-424C-B029-7FE99A87C641'); Documentos = @('MyDocuments', 'd3162b92-9365-467a-956b-92703aca08af'); Imagens = @('MyPictures', '24ad3ad4-a569-4530-98e1-ab02f9417aa8'); Musicas = @('MyMusic', '3dfdf296-dbec-4fb4-81d1-6a3438bcf4de'); Videos = @('MyVideos', 'f86fa3ab-70d2-4fc7-9c99-fcbf05467f3a'); Downloads = @('', '088e3905-0323-4b02-9826-5d99428e115f') }
$extensoes = 'txt', 'log', 'ini', 'bat', 'dll', 'zip', 'jpg', 'png', 'mp3', 'mp4', 'pdf', 'html', 'reg', 'xyzt'
$itens = @("pasta|$pasta\Comum", "pasta com arquivo|$pasta\Cheia", 'disco|C:\', 'computador|::{20D04FE0-3AEA-1069-A2D8-08002B30309D}', 'lixeira|::{645FF040-5081-101B-9F08-00AA002F954E}', 'usuario|::{59031a47-3f72-44a7-89c5-5595fe6b30ee}', 'rede|::{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}', 'painel|::{26EE0668-A00A-44D7-9371-BEB064C98683}', 'inicio|::{f874310e-b6b7-47dc-bc84-b9e6b38f5903}')
foreach ($c in $conhecidas.Keys) {
    $caminho = if ($conhecidas[$c][0]) { [Environment]::GetFolderPath($conhecidas[$c][0]) } else { "$env:USERPROFILE\Downloads" }
    New-Item $caminho -ItemType Directory -Force | Out-Null
    $itens += "$c|$caminho", "$c no computador|::{20D04FE0-3AEA-1069-A2D8-08002B30309D}\::{$($conhecidas[$c][1])}"
}
foreach ($e in $extensoes) { 'a' | Set-Content "$pasta\arquivo.$e"; $itens += "arquivo $e|$pasta\arquivo.$e", "tipo $e|.$e" }
$itens | Set-Content "$pasta\lista.txt" -Encoding utf8
function Ler { $r = [ordered]@{}; foreach ($l in powershell -NoProfile -ExecutionPolicy Bypass -File "$pasta\ler.ps1" "$pasta\lista.txt") { $n, $v = $l -split '\|', 2; $r[$n] = $v }; $r }

$classes = 'HKCU:\Software\Classes'; $explorador = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer'
function Gravar($chave, $valor, $nome = '(default)') { New-Item $chave -Force | Out-Null; Set-ItemProperty $chave $nome $valor }

if ($Mecanismos) {
    "Windows $([Environment]::OSVersion.Version)"
    $antes = Ler; $antes.GetEnumerator() | ForEach-Object { "  $($_.Key) = $($_.Value)" }
    $n = 0
    $formas = [ordered]@{
        'usuario Classes\Directory' = { param($i) Gravar "$classes\Directory\DefaultIcon" $i }
        'usuario Classes\Folder' = { param($i) Gravar "$classes\Folder\DefaultIcon" $i }
        'usuario Shell Icons' = { param($i) foreach ($v in '3', '4') { Gravar "$explorador\Shell Icons" $i $v } }
        'usuario Classes\Drive' = { param($i) Gravar "$classes\Drive\DefaultIcon" $i }
        'usuario Drives\C' = { param($i) Gravar "$classes\Applications\Explorer.exe\Drives\C\DefaultIcon" $i }
        'usuario DriveIcons\C' = { param($i) Gravar "$explorador\DriveIcons\C\DefaultIcon" $i }
        'usuario Explorer\CLSID' = { param($i) foreach ($g in '20D04FE0-3AEA-1069-A2D8-08002B30309D', '59031a47-3f72-44a7-89c5-5595fe6b30ee', 'F02C1A0D-BE21-4350-88B0-7367FC96EF3C', '26EE0668-A00A-44D7-9371-BEB064C98683', 'f874310e-b6b7-47dc-bc84-b9e6b38f5903') { Gravar "$explorador\CLSID\{$g}\DefaultIcon" "$i,0" }; $l = "$explorador\CLSID\{645FF040-5081-101B-9F08-00AA002F954E}\DefaultIcon"; Gravar $l "$i,0"; foreach ($v in 'empty', 'full') { Set-ItemProperty $l $v "$i,0" } }
        'usuario Explorer\CLSID conhecidas' = { param($i) foreach ($c in $conhecidas.Values) { Gravar "$explorador\CLSID\{$($c[1])}\DefaultIcon" "$i,0" } }
        'usuario Classes\CLSID conhecidas' = { param($i) foreach ($c in $conhecidas.Values) { Gravar "$classes\CLSID\{$($c[1])}\DefaultIcon" "$i,0" } }
        'usuario tipos' = { param($i) foreach ($e in $extensoes) { if ($antes["tipo $e"]) { Gravar "$classes\$($antes["tipo $e"])\DefaultIcon" "$i,0" } } }
        'usuario SystemFileAssociations' = { param($i) foreach ($e in $extensoes) { Gravar "$classes\SystemFileAssociations\.$e\DefaultIcon" "$i,0" } }
        'usuario Unknown' = { param($i) Gravar "$classes\Unknown\DefaultIcon" "$i,0" }
        'usuario Shell Icons 0' = { param($i) Gravar "$explorador\Shell Icons" $i '0' }
        'maquina Shell Icons' = { param($i) foreach ($v in '3', '4') { Gravar 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Shell Icons' $i $v } }
        'desktop.ini conhecidas' = { param($i) foreach ($c in $conhecidas.Keys) { $p = ($itens | Where-Object { $_ -like "$c|*" }) -replace '^[^|]*\|', ''; $a = "$p\desktop.ini"; "[.ShellClassInfo]`r`nIconResource=$i,0" | ForEach-Object { if (Test-Path -LiteralPath $a) { Remove-Item -LiteralPath $a -Force }; [IO.File]::WriteAllText($a, $_, [Text.Encoding]::Unicode) }; attrib +h +s $a; attrib +r $p } }
    }
    function Renovar {
        $logon = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon'; Set-ItemProperty $logon AutoRestartShell 0
        Stop-Process -Name explorer -Force -ErrorAction SilentlyContinue; Start-Sleep 2
        Remove-Item "$env:LOCALAPPDATA\IconCache.db", "$env:LOCALAPPDATA\Microsoft\Windows\Explorer\iconcache*", "$env:LOCALAPPDATA\Microsoft\Windows\Explorer\thumbcache*" -Force -ErrorAction SilentlyContinue
        "  sobrou da memoria: $((Get-ChildItem "$env:LOCALAPPDATA\Microsoft\Windows\Explorer" -Filter '*cache*' -Force -ErrorAction SilentlyContinue).Name -join ', ')"
        Set-ItemProperty $logon AutoRestartShell 1; Start-Process explorer.exe; Start-Sleep 5
    }
    # Pastas comuns como o Explorador as mostra: a cor mais presente na foto da janela diz de onde veio o desenho.
    $maquina = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Shell Icons'
    $vista = 'C:\t9-vista'; 1..6 | ForEach-Object { New-Item "$vista\Pasta $_" -ItemType Directory -Force | Out-Null }; 'a' | Set-Content "$vista\Pasta 1\a.txt"
    Add-Type -AssemblyName System.Windows.Forms
    function Fotografar($nome, $modo) {
        $casca = New-Object -ComObject Shell.Application; $casca.MinimizeAll(); Start-Sleep 1; $casca.Open($vista); Start-Sleep 3
        $janela = $casca.Windows() | Where-Object { $_.LocationURL -like '*t9-vista*' } | Select-Object -First 1
        if (-not $janela) { "  $nome : sem janela"; return }
        $janela.Document.CurrentViewMode = $modo[0]; $janela.Document.IconSize = $modo[1]; Start-Sleep 3
        $b = [Windows.Forms.Screen]::PrimaryScreen.Bounds; $foto = New-Object Drawing.Bitmap $b.Width, $b.Height; $g = [Drawing.Graphics]::FromImage($foto); $g.CopyFromScreen(0, 0, 0, 0, $foto.Size); $g.Dispose()
        $cores = @{ nova = 0; amarela = 0 }
        for ($y = 0; $y -lt $b.Height; $y += 2) { for ($x = 0; $x -lt $b.Width; $x += 2) { $c = $foto.GetPixel($x, $y); if ($c.R -gt 235 -and $c.G -lt 40 -and $c.B -gt 200) { $cores.nova++ } elseif ($c.R -gt 240 -and $c.G -gt 180 -and $c.G -lt 235 -and $c.B -lt 160) { $cores.amarela++ } } }
        "  $nome : nova $($cores.nova), amarela $($cores.amarela)"
        if ($modo[1] -eq 96) { $menor = New-Object Drawing.Bitmap $foto, 640, 480; $m = New-Object IO.MemoryStream; $menor.Save($m, [Drawing.Imaging.ImageFormat]::Jpeg); "FOTO $([Convert]::ToBase64String($m.ToArray()))"; $menor.Dispose() }
        $foto.Dispose(); $janela.Quit(); Start-Sleep 1
    }
    $rosa = "$pasta\rosa.ico"; CriarIcone $rosa ([Drawing.Color]::FromArgb(255, 255, 0, 220))
    $formas = [ordered]@{
        'original' = { }
        'usuario Classes Directory e Folder' = { foreach ($v in 'Directory', 'Folder') { Gravar "$classes\$v\DefaultIcon" "$rosa,0" } }
        'usuario Shell Icons' = { foreach ($v in '3', '4') { Gravar "$explorador\Shell Icons" "$rosa,0" $v } }
        'maquina Shell Icons' = { Remove-Item "$explorador\Shell Icons" -Recurse; foreach ($v in '3', '4') { Gravar $maquina "$rosa,0" $v } }
    }
    $itens | Where-Object { $_ -match '^pasta' } | Set-Content "$pasta\lista.txt" -Encoding utf8
    foreach ($forma in $formas.Keys) { $forma; & $formas[$forma]; Renovar; Fotografar 'detalhes 16' @(4, 16); Fotografar 'grandes 96' @(1, 96); "  pedido ao sistema: $((Ler).Values -join ', ')" }
    throw 'Mecanismos medidos. O ciclo do Windows Glass não precisa rodar nesta medição.'
}
