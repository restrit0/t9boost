# Roda um conjunto de testes já compilado. Um teste reprovado ou ignorado reprova tudo.
param([Parameter(Mandatory)] [string] $Projeto)
$ErrorActionPreference = 'Stop'
$nome = [IO.Path]::GetFileNameWithoutExtension($Projeto)
dotnet test $Projeto --logger "trx;LogFileName=$nome.trx" --results-directory TestResults
$falhou = $LASTEXITCODE -ne 0
$contagem = ([xml](Get-Content "TestResults/$nome.trx")).TestRun.ResultSummary.Counters
"${nome}: $($contagem.passed) aprovados, $($contagem.failed) reprovados, $($contagem.total - $contagem.executed) ignorados"
if ($env:GITHUB_STEP_SUMMARY) { "- ${nome}: $($contagem.passed) de $($contagem.total) aprovados" >> $env:GITHUB_STEP_SUMMARY }
if ($falhou -or [int]$contagem.total -eq 0 -or [int]$contagem.total -ne [int]$contagem.passed) { throw 'Há testes reprovados ou ignorados.' }
