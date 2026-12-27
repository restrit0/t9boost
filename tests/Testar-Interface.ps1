<#
Autoteste da interface publicada, inteiro ou só alguns grupos de SelfTest.Steps, separados por vírgula. Muda a resolução e o Gerenciador de Janelas.
Use somente em máquinas descartáveis, como as do GitHub Actions.
#>
param([Parameter(Mandatory)] [string] $Publicado, [Parameter(Mandatory)] [string] $Jogo, [string] $Grupo, [switch] $MostrarFotos)
$ErrorActionPreference = 'Stop'
if ($env:CI -ne 'true') { throw 'Execute somente em uma máquina descartável (CI=true).' }
try { Set-DisplayResolution -Width 1920 -Height 1080 -Force } catch { "Resolução original mantida: $_" }
# Sem placa de vídeo, o Windows troca todo desfoque por cor sólida. Ligado só nesta máquina, como no ciclo do Windows Glass, para medir o efeito.
New-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\DWM' -Name ForceEffectMode -Value 2 -PropertyType DWord -Force | Out-Null
Stop-Process -Name dwm -Force; Start-Sleep 6
# Fora do repositório porque o T9Boost protege pastas de projetos.
$saida = 'C:\t9-autoteste'
$env:T9BOOST_DATA = 'C:\t9-autoteste-dados'
$env:T9BOOST_JOGO_DE_TESTE = $Jogo
$argumentos = @('--autoteste', $saida) + @(if ($Grupo) { $Grupo })
$processo = Start-Process "$Publicado/T9Boost.exe" -ArgumentList $argumentos -PassThru; $null = $processo.Handle
if (-not $processo.WaitForExit(1260000)) { $processo.Kill(); 'O autoteste não terminou.' }
Get-Content "$saida/resultado.json" -ErrorAction SilentlyContinue
Get-Content 'C:\t9-autoteste-dados\logs\*' -Tail 60 -ErrorAction SilentlyContinue
if ($MostrarFotos) {
    foreach ($imagem in Get-ChildItem "$saida\*.jpg") { "TELA $($imagem.Name) INICIO"; [Convert]::ToBase64String([IO.File]::ReadAllBytes($imagem), 'InsertLineBreaks'); "TELA $($imagem.Name) FIM" }
}
if ($processo.ExitCode -ne 0) { throw 'O autoteste da interface falhou.' }
$relatorio = Get-Content "$saida/resultado.json" | ConvertFrom-Json
if (-not $relatorio.aprovado) { throw 'O relatório do autoteste não foi aprovado.' }
$medidas = $relatorio.medidas
if ($env:GITHUB_STEP_SUMMARY) {
    "- Interface$(if ($Grupo) { ", $Grupo" }): abertura $($medidas.abertura_ms) ms, memória $($medidas.memoria_aberta_mb) MB aberta e $($medidas.memoria_bandeja_mb) MB na bandeja, CPU $($medidas.cpu_aberta_percentual)% e $($medidas.cpu_bandeja_percentual)%" >> $env:GITHUB_STEP_SUMMARY
    if ($medidas.memoria_widgets_mb) { "- Widgets: memória $($medidas.memoria_widgets_mb) MB, CPU $($medidas.cpu_widgets_percentual)%, $($medidas.cpu_widgets_baixo_consumo_percentual)% em baixo consumo e $($medidas.cpu_widgets_cobertos_percentual)% cobertos" >> $env:GITHUB_STEP_SUMMARY }
}
if ($null -eq $medidas.memoria_bandeja_mb -or $medidas.memoria_bandeja_mb -gt 100) { throw "Memória na bandeja acima da meta: $($medidas.memoria_bandeja_mb) MB" }
if ($null -eq $medidas.cpu_bandeja_percentual -or $medidas.cpu_bandeja_percentual -gt 1) { throw "CPU na bandeja acima da meta: $($medidas.cpu_bandeja_percentual)%" }
