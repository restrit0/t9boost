# Permissão permanente do leitor de temperatura, com o driver, o Agendador e uma conta sem elevação de verdade. Só em máquina descartável.
param([Parameter(Mandatory)][string]$Publicado, [Parameter(Mandatory)][string]$Instalador)
$ErrorActionPreference = 'Stop'
if ($env:CI -ne 'true') { throw 'Este teste instala um driver e cria uma tarefa administrativa. Use somente no pipeline.' }
$pasta = Join-Path $env:ProgramFiles 'T9Boost Teste'
$saida = 'C:\t9-leitor'
$env:T9BOOST_DATA = 'C:\t9-leitor-dados'
$tarefa = 'T9BoostTesteSemElevacao'
New-Item $saida, $env:T9BOOST_DATA -ItemType Directory -Force | Out-Null
icacls $saida /grant '*S-1-5-32-545:(OI)(CI)M' | Out-Null
icacls $env:T9BOOST_DATA /grant '*S-1-5-32-545:(OI)(CI)M' | Out-Null

function Etapa([string] $nome) {
    $processo = Start-Process (Join-Path $pasta 'T9Boost.exe') -ArgumentList '--autoteste-leitor', $saida, $nome -PassThru
    $null = $processo.Handle
    if (-not $processo.WaitForExit(120000)) { $processo.Kill(); throw "A etapa $nome não terminou." }
    Resultado $nome
}
function Resultado([string] $nome) {
    $arquivo = Join-Path $saida "$nome.json"
    if (-not (Test-Path $arquivo)) { throw "A etapa $nome não gravou o resultado." }
    Get-Content $arquivo
    if (-not (Get-Content $arquivo -Raw | ConvertFrom-Json).aprovado) { throw "A etapa $nome foi reprovada." }
}

$instalacao = Start-Process $Instalador -ArgumentList '-install', '-silent' -PassThru -Wait
if ($instalacao.ExitCode -notin 0, 183) { throw "O PawnIO não foi instalado: $($instalacao.ExitCode)" }
try {
    Copy-Item $Publicado $pasta -Recurse
    Etapa 'preparar'

    # Um programa comum pode gravar esta variável. Se ela chegasse ao leitor, o .NET tentaria carregar a DLL como administrador.
    [Environment]::SetEnvironmentVariable('DOTNET_STARTUP_HOOKS', 'C:\nao-existe.dll', 'User')
    @"
@echo off
echo %DOTNET_STARTUP_HOOKS%> "$saida\ambiente.txt"
set DOTNET_STARTUP_HOOKS=
set CI=true
set T9BOOST_DATA=$env:T9BOOST_DATA
"$pasta\T9Boost.exe" --autoteste-leitor "$saida" usuario
"@ | Set-Content "$saida\usuario.cmd" -Encoding oem
    $principal = New-ScheduledTaskPrincipal -UserId ([Security.Principal.WindowsIdentity]::GetCurrent().Name) -LogonType Interactive -RunLevel Limited
    Register-ScheduledTask $tarefa -Action (New-ScheduledTaskAction -Execute 'cmd.exe' -Argument "/c `"$saida\usuario.cmd`"") -Principal $principal | Out-Null
    Start-ScheduledTask $tarefa
    for ($i = 0; $i -lt 180 -and -not (Test-Path "$saida\usuario.json"); $i++) { Start-Sleep 1 }
    Get-Content "$env:T9BOOST_DATA\logs\*" -Tail 30 -ErrorAction SilentlyContinue
    if ((Get-Content "$saida\ambiente.txt" -ErrorAction SilentlyContinue) -notmatch 'nao-existe') { throw 'O Windows não entregou a variável do usuário à tarefa: a prova do ambiente limpo não vale.' }
    Start-Sleep 1
    Resultado 'usuario'
    'A variável do usuário chega às tarefas do Windows, mas não ao leitor.'
    Etapa 'remover'
} finally {
    [Environment]::SetEnvironmentVariable('DOTNET_STARTUP_HOOKS', $null, 'User')
    Unregister-ScheduledTask $tarefa -Confirm:$false -ErrorAction SilentlyContinue
    Start-Process $Instalador -ArgumentList '-uninstall', '-silent' -Wait
    Remove-Item $pasta -Recurse -Force -ErrorAction SilentlyContinue
}
