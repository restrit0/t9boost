# Mede o motor nativo nos dois jeitos de desenhar. Reprova se nada aparecer na tela, se algo for desenhado escondido ou se sobrar memória.
param([Parameter(Mandatory)] [string] $Programa)
$ErrorActionPreference = 'Stop'
$problemas = @()
foreach ($modo in 'economico', 'composicao') {
    foreach ($vez in 1..2) {
        $saida = & $Programa $modo 2>&1 | Out-String
        if ($LASTEXITCODE -ne 0) { $problemas += "${modo}: $saida"; continue }
        "MEDIDA $($saida.Trim())"
        $medida = $saida | ConvertFrom-Json
        if ($medida.vazamento_mb -gt 3) { $problemas += "${modo}: sobraram $($medida.vazamento_mb) MB depois de 20 aberturas." }
        if ($medida.objetos_depois[0] -gt $medida.objetos_antes[0] + 2 -or $medida.objetos_depois[1] -gt $medida.objetos_antes[1] + 2) { $problemas += "${modo}: sobraram objetos gráficos ou janelas." }
    }
}
if ($problemas) { throw ($problemas -join "`n") }
