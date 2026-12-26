<#
Testes do instalador real: instalação, atualização com o aplicativo aberto, instalação interrompida e desinstalação.
Altera o computador em que roda. Use somente em máquinas descartáveis, como as do GitHub Actions.
#>
param(
    [Parameter(Mandatory)] [string] $Instalador,
    [Parameter(Mandatory)] [string] $Versao
)

$ErrorActionPreference = 'Stop'
if (-not $env:CI) { throw 'Execute somente em uma máquina descartável (CI=true).' }

$pasta = 'C:\Programas de teste\T9Boost'
$dados = Join-Path $env:LOCALAPPDATA 'T9Boost'
$executavel = Join-Path $pasta 'T9Boost.exe'
$registro = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{6C2E3F0B-7D0A-4B7E-9C55-2F4C1B7E9A19}_is1'
$atalhos = @((Join-Path ([Environment]::GetFolderPath('CommonDesktopDirectory')) 'T9Boost.lnk'), (Join-Path ([Environment]::GetFolderPath('CommonPrograms')) 'T9Boost.lnk'))
$registroDeInstalacao = Join-Path $env:RUNNER_TEMP 'instalacao.log'

function Conferir([bool] $condicao, [string] $descricao) {
    if (-not $condicao) {
        if (Test-Path $registroDeInstalacao) { Get-Content $registroDeInstalacao -Tail 40 | Write-Host }
        throw "FALHOU: $descricao"
    }
    Write-Host "ok  $descricao"
}
# Start-Process -Wait esperaria também o T9Boost aberto pelo instalador; aqui só interessa o próprio processo.
function Executar([string] $programa, [string[]] $argumentos) {
    $processo = Start-Process $programa -ArgumentList $argumentos -PassThru
    [void] $processo.Handle
    if (-not $processo.WaitForExit(120000)) { $processo.Kill($true); throw "FALHOU: $programa não terminou em 2 minutos" }
    $processo.ExitCode
}
function Instalar([string[]] $argumentos) { Executar $Instalador (@('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=$registroDeInstalacao") + $argumentos) }
function EmExecucao { $null -ne (Get-Process T9Boost -ErrorAction SilentlyContinue) }
function Aguardar([scriptblock] $condicao) { foreach ($i in 1..60) { if (& $condicao) { return $true }; Start-Sleep -Milliseconds 500 }; return $false }
Add-Type -Namespace T9 -Name Janela -MemberDefinition '[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern System.IntPtr FindWindow(string c, string t); [DllImport("user32.dll")] public static extern bool IsWindowVisible(System.IntPtr w);'
function PainelVisivel { $j = [T9.Janela]::FindWindow([NullString]::Value, 'T9Boost - Painel de desempenho'); $j -ne 0 -and [T9.Janela]::IsWindowVisible($j) }
$partidaDoWindows = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
function Inicializacao { (Get-ItemProperty $partidaDoWindows -ErrorAction SilentlyContinue).T9Boost }

Write-Host '== Instalação interrompida'
$processo = Start-Process $Instalador -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/DIR=`"$pasta`"" -PassThru
[void](Aguardar { Test-Path $pasta })
Get-CimInstance Win32_Process -Filter "Name LIKE 'T9Boost-Setup%'" | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
Start-Sleep 2

Write-Host '== Instalação'
Conferir ((Instalar "/DIR=`"$pasta`"", '/TASKS="area,inicializacao"') -eq 0) 'instala em pasta escolhida, mesmo após uma tentativa interrompida'
Conferir (Test-Path $executavel) 'executável presente'
Conferir (Test-Path (Join-Path $pasta 'T9Boost.Elevado.exe')) 'processo administrativo presente'
Conferir (Test-Path (Join-Path $pasta 'T9Boost.Leitor.exe')) 'iniciador do leitor de temperatura presente'
Conferir (Test-Path (Join-Path $pasta 'PresentMon.exe')) 'medidor de quadros presente'
Conferir ((Get-Item $executavel).VersionInfo.ProductVersion -eq $Versao) 'versão do executável'
Conferir ((Get-ItemProperty $registro).DisplayVersion -eq $Versao) 'registrado em aplicativos instalados com a versão'
foreach ($atalho in $atalhos) { Conferir (Test-Path $atalho) "atalho $atalho" }
Conferir ((Inicializacao) -eq "`"$executavel`" --bandeja") 'inicialização com o Windows ativada pela opção'

Write-Host '== Atualização com o aplicativo aberto'
$quarentena = Join-Path $dados 'Quarentena\2026-01-01'
[void](New-Item $quarentena -ItemType Directory -Force)
Set-Content (Join-Path $quarentena 'pessoal.t9q') 'arquivo pessoal'
# Executa exatamente o que o Windows executa ao entrar.
$comando = [regex]::Match((Inicializacao), '^"([^"]+)" (.+)$')
Start-Process $comando.Groups[1].Value $comando.Groups[2].Value
Conferir (Aguardar { (EmExecucao) -and (Test-Path (Join-Path $dados 't9boost.db')) }) 'abre na bandeja e cria os dados locais'
Conferir (Aguardar { PainelVisivel }) 'o painel flutuante aparece sozinho ao iniciar com o Windows'
Conferir ($null -eq (Get-Process T9Boost | Where-Object { $_.MainWindowTitle -eq 'T9Boost' })) 'a janela principal não abre junto'
Start-Sleep 3
[void](Executar $executavel '--bandeja')
Conferir (@(Get-Process T9Boost).Count -eq 1) 'não abre um segundo processo'
$criado = (Get-Item (Join-Path $dados 't9boost.db')).CreationTimeUtc
Remove-Item $atalhos[0]
Conferir ((Instalar @()) -eq 0) 'atualiza por cima'
Conferir (-not (EmExecucao)) 'o aplicativo aberto foi fechado de forma normal'
Conferir ((Get-ItemProperty $registro).InstallLocation.TrimEnd('\') -eq $pasta) 'mantém a pasta escolhida'
Conferir ((Get-Item (Join-Path $dados 't9boost.db')).CreationTimeUtc -eq $criado) 'preserva configurações e histórico'
Conferir (-not (Test-Path $atalhos[0])) 'não recria o atalho que o usuário removeu'
Conferir ($null -ne (Inicializacao)) 'preserva a escolha de iniciar com o Windows'
Conferir (-not (Select-String -Path (Join-Path $dados 'logs\*') -Pattern ' ERRO ' -Quiet)) 'nenhum erro no registro local'

Write-Host '== Atualização iniciada pelo próprio T9Boost'
Remove-ItemProperty $partidaDoWindows T9Boost
Conferir ((Executar $Instalador '/SILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/T9UPDATE=1') -eq 0) 'instala em modo silencioso'
Conferir (Aguardar { EmExecucao }) 'reabre o T9Boost ao terminar'
Start-Sleep 5
Conferir (EmExecucao) 'continua aberto'
Conferir ($null -eq (Inicializacao)) 'atualizar não religa a inicialização que o usuário desligou'
Conferir (Aguardar { -not (Test-Path (Join-Path $pasta '*.lnk')) }) 'o atalho usado para reabrir não fica para trás'

Write-Host '== Atualização que não pôde ser concluída'
# Outra parte do T9Boost em uso impede a troca dos arquivos: o aplicativo já fechou e precisa voltar.
$trava = [Threading.Mutex]::new($false, 'T9BoostGlass')
$anterior = (Get-Process T9Boost).Id
Conferir ((Executar $Instalador '/SILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/T9UPDATE=1', "/LOG=$registroDeInstalacao") -ne 0) 'a instalação para sem alterar nada'
Conferir (Aguardar { (EmExecucao) -and (Get-Process T9Boost).Id -ne $anterior }) 'o T9Boost volta a abrir mesmo assim'
$trava.Dispose()

Write-Host '== Quem já usava uma versão sem a opção de abrir o painel com o Windows'
[void](Executar $executavel '--encerrar')
Conferir (Aguardar { -not (EmExecucao) }) 'fecha de forma normal'
$banco = Join-Path $dados 't9boost.db'
$ajuste = Join-Path $env:RUNNER_TEMP 'preferencias-antigas.py'
Set-Content $ajuste @'
import json, sqlite3, sys
banco = sqlite3.connect(sys.argv[1])
linha = banco.execute("SELECT value FROM settings WHERE key='app'").fetchone()
dados = json.loads(linha[0]) if linha else {}
dados.pop("StartupRevision", None)
dados["OnboardingCompleted"] = True
dados.setdefault("Overlay", {}).pop("OpenWithWindows", None)
banco.execute("INSERT INTO settings(key, value) VALUES('app', ?) ON CONFLICT(key) DO UPDATE SET value=excluded.value", (json.dumps(dados),))
banco.commit()
'@
python $ajuste $banco
Conferir ($LASTEXITCODE -eq 0) 'prepara as preferências de uma versão anterior'
Start-Process $executavel
Conferir (Aguardar { (Inicializacao) -eq "`"$executavel`" --bandeja" }) 'passa a iniciar com o Windows sem o usuário fazer nada'
Start-Sleep 3
Remove-ItemProperty $partidaDoWindows T9Boost
[void](Executar $executavel '--encerrar')
Conferir (Aguardar { -not (EmExecucao) }) 'fecha de novo'
Start-Process $executavel
Conferir (Aguardar { EmExecucao }) 'abre de novo'
Start-Sleep 5
Conferir ($null -eq (Inicializacao)) 'a opção desligada não volta sozinha'

Write-Host '== Atualização com um jogo aberto e sendo medido'
# Um programa com o nome do Counter-Strike 2 e uma janela. O T9Boost só olha o nome e a janela, como faz com o jogo real.
$jogo = Join-Path $env:RUNNER_TEMP 'cs2.exe'
$codigo = 'using System.Windows.Forms; public static class Jogo { public static void Main() { Application.Run(new Form { Text = "Jogo de teste", Width = 800, Height = 600 }); } }'
powershell.exe -NoProfile -Command "Add-Type -TypeDefinition '$codigo' -ReferencedAssemblies System.Windows.Forms -OutputType WindowsApplication -OutputAssembly '$jogo'"
$partida = Start-Process $jogo -PassThru
$anterior = (Get-Process T9Boost).Id
Conferir (Aguardar { $null -ne (Get-Process PresentMon -ErrorAction SilentlyContinue) }) 'o jogo é reconhecido e medido'
$medidor = (Get-Process PresentMon).Id
Conferir ((Executar $Instalador '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/T9UPDATE=1', '/T9JOGO=1', "/LOG=$registroDeInstalacao") -eq 0) 'atualiza com o medidor de quadros em uso'
Conferir (-not $partida.HasExited) 'o jogo continua aberto'
Conferir ($null -eq (Get-Process -Id $medidor -ErrorAction SilentlyContinue)) 'o medidor anterior foi encerrado'
Conferir (Aguardar { (EmExecucao) -and (Get-Process T9Boost).Id -ne $anterior }) 'reabre o T9Boost'
Conferir (Aguardar { $null -ne (Get-Process PresentMon -ErrorAction SilentlyContinue) }) 'volta a medir o mesmo jogo'
Conferir ((Get-Process T9Boost).MainWindowHandle -eq 0) 'não abre janela sobre o jogo'
Conferir (Select-String -Path $registroDeInstalacao -Pattern 'aberto de novo pelo Explorador' -Quiet) 'reaberto pelo Explorador, com os direitos comuns do usuário'
Stop-Process -Id $partida.Id

Write-Host '== Driver de temperatura instalado pelo T9Boost'
$pawnio = Join-Path $env:RUNNER_TEMP 'PawnIO_setup.exe'
Invoke-WebRequest https://github.com/namazso/PawnIO.Setup/releases/download/2.2.0/PawnIO_setup.exe -OutFile $pawnio
Conferir ((Get-FileHash $pawnio).Hash -eq '1F519A22E47187F70A1379A48CA604981C4FCF694F4E65B734AAA74A9FBA3032') 'instalador oficial do PawnIO confere'
Conferir ((Executar $pawnio '-install', '-silent') -eq 0) 'driver instalado'
$driver = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO'
Conferir ((Executar $executavel '--remover-driver') -eq 0 -and (Test-Path $driver)) 'o driver que o usuário instalou não é removido'
[void](New-Item 'HKLM:\SOFTWARE\T9Boost\PawnIO' -Force)
Set-ItemProperty 'HKLM:\SOFTWARE\T9Boost\PawnIO' Versao '2.2.0.0'
Conferir ((Executar $executavel '--remover-driver') -eq 0 -and -not (Test-Path $driver)) 'o driver que o T9Boost instalou é removido'
Conferir (-not (Test-Path 'HKLM:\SOFTWARE\T9Boost')) 'nenhuma chave fica para trás'

Write-Host '== Desinstalação com o aplicativo aberto'
# Uma permissão permanente criada pelo T9Boost não pode sobreviver a ele.
Register-ScheduledTask 'Temperatura do processador' -TaskPath '\T9Boost' -Action (New-ScheduledTaskAction -Execute (Join-Path $pasta 'T9Boost.Leitor.exe') -Argument '$(Arg0)') | Out-Null
[void](Executar $executavel '--ativar-inicializacao')
Conferir ($null -ne (Inicializacao)) 'inicialização registrada antes de desinstalar'
$desinstalador = (Get-ItemProperty $registro).UninstallString.Trim('"')
Write-Host "    $desinstalador; presentes: $((Get-ChildItem $pasta 'unins*').Name -join ', ')"
Conferir ((Executar $desinstalador '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=$registroDeInstalacao") -eq 0) 'desinstala pelo caminho registrado no Windows'
Conferir (Aguardar { -not (Test-Path $executavel) }) 'remove o programa'
Conferir (-not (Test-Path $registro)) 'remove da lista de aplicativos'
Conferir (-not (Test-Path $atalhos[1])) 'remove o atalho do Menu Iniciar'
Conferir ($null -eq (Inicializacao)) 'remove a inicialização com o Windows'
Conferir ($null -eq (Get-ScheduledTask 'Temperatura do processador' -ErrorAction SilentlyContinue)) 'remove a permissão do leitor de temperatura'
Conferir ((Get-Content (Join-Path $quarentena 'pessoal.t9q')) -eq 'arquivo pessoal') 'mantém arquivos em quarentena'
Conferir (Test-Path (Join-Path $dados 't9boost.db')) 'mantém configurações e histórico'

Write-Host '== Autorização da temperatura guardada, na pasta padrão'
# Quem já lia a temperatura em uma versão anterior, com o driver instalado e sem a autorização guardada.
$pasta = Join-Path $env:ProgramFiles 'T9Boost'
$executavel = Join-Path $pasta 'T9Boost.exe'
$preferencia = Join-Path $env:RUNNER_TEMP 'preferencia-leitor.py'
Set-Content $preferencia @'
import json, sqlite3, sys
banco = sqlite3.connect(sys.argv[1])
dados = json.loads(banco.execute("SELECT value FROM settings WHERE key='app'").fetchone()[0])
dados["Overlay"].update(json.loads(sys.argv[2].replace("'", '"')))
banco.execute("UPDATE settings SET value=? WHERE key='app'", (json.dumps(dados),))
banco.commit()
'@
function Preferir([string] $valores) { python $preferencia $banco $valores; if ($LASTEXITCODE -ne 0) { throw 'As preferências não foram gravadas.' } }
function Autorizacao { Get-ScheduledTask 'Temperatura do processador' -TaskPath '\T9Boost\' -ErrorAction SilentlyContinue }
function LeitorAberto { $null -ne (Get-Process T9Boost.Elevado -ErrorAction SilentlyContinue) }
Conferir ((Executar $pawnio '-install', '-silent') -in 0, 183, 3010) 'driver instalado'
Preferir "{'ReadCpuTemperature': false}"
Conferir ((Instalar @()) -eq 0 -and (Test-Path $executavel)) 'instala na pasta padrão'
Conferir ($null -eq (Autorizacao)) 'quem não lê a temperatura não recebe nenhuma permissão'
Preferir "{'ReadCpuTemperature': true, 'IsOpen': true}"
Conferir ((Instalar @()) -eq 0) 'atualiza quem já lia a temperatura'
Conferir ((Autorizacao).Actions[0].Execute -eq (Join-Path $pasta 'T9Boost.Leitor.exe')) 'a autorização fica guardada pela própria atualização'
$antes = Export-ScheduledTask 'Temperatura do processador' -TaskPath '\T9Boost\'
Start-Process $executavel '--bandeja'
Conferir (Aguardar { LeitorAberto }) 'ao abrir como o Windows abre, o leitor começa sozinho'
Conferir (Aguardar { Select-String -Path (Join-Path $dados 'logs\*') -Pattern 'iniciado pela tarefa, sem aviso' -Quiet }) 'começou pela autorização guardada, sem aviso'
[void](Executar $executavel '--encerrar')
Conferir (Aguardar { -not (EmExecucao) -and -not (LeitorAberto) }) 'fechar o T9Boost encerra o leitor'
Start-Process $executavel '--bandeja'
Conferir (Aguardar { LeitorAberto }) 'aberto de novo, o leitor volta sozinho'
Conferir ((Executar $Instalador '/SILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/T9UPDATE=1') -eq 0) 'atualiza com o leitor em uso'
Conferir ((Export-ScheduledTask 'Temperatura do processador' -TaskPath '\T9Boost\') -eq $antes) 'a atualização preserva a autorização'
Conferir (Aguardar { (EmExecucao) -and (LeitorAberto) }) 'depois de atualizar, o T9Boost e o leitor voltam sozinhos'
Conferir (-not (Select-String -Path (Join-Path $dados 'logs\*') -Pattern 'aguardando autorização' -Quiet)) 'nenhuma autorização foi pedida em todo o caminho'
[void](Executar $executavel '--encerrar')
Conferir (Aguardar { -not (EmExecucao) -and -not (LeitorAberto) }) 'fecha de novo'
Conferir ((Executar $executavel '--remover-tarefa-leitor') -eq 0 -and $null -eq (Autorizacao)) 'a autorização pode ser retirada'
Preferir "{'CpuPrompt': 'EveryTime'}"
Conferir ((Instalar @()) -eq 0 -and $null -eq (Autorizacao)) 'atualizar respeita quem escolheu voltar a ser avisado'
Preferir "{'CpuPrompt': 'Once'}"
Conferir ((Instalar @()) -eq 0 -and $null -ne (Autorizacao)) 'e a guarda de novo para os demais'
$desinstalador = (Get-ItemProperty $registro).UninstallString.Trim('"')
Conferir ((Executar $desinstalador '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART') -eq 0 -and $null -eq (Autorizacao)) 'desinstalar retira a autorização'
Conferir ((Executar $pawnio '-uninstall', '-silent') -in 0, 3010) 'driver removido'
