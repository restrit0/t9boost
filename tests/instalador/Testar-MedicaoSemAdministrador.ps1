# Confirma, com um usuário comum descartável, que o PresentMon só mede com a permissão do grupo e que ela dispensa administrador.
param([Parameter(Mandatory)][string]$PresentMon)
$ErrorActionPreference = 'Stop'
$nome = 't9padrao'
$senha = [guid]::NewGuid().ToString('N') + 'aA1!'
$credencial = [pscredential]::new($nome, (ConvertTo-SecureString $senha -AsPlainText -Force))
$pasta = 'C:\t9-medicao'
New-Item $pasta -ItemType Directory -Force | Out-Null
Copy-Item $PresentMon "$pasta\PresentMon.exe"
New-LocalUser $nome -Password $credencial.Password -AccountNeverExpires | Out-Null
try {
    Add-LocalGroupMember -SID 'S-1-5-32-545' -Member $nome
    function Medir {
        $processo = Start-Process "$pasta\PresentMon.exe" -Credential $credencial -WorkingDirectory $pasta -PassThru -WindowStyle Hidden -ArgumentList '--output_stdout', '--no_console_stats', '--v1_metrics', '--no_track_gpu', '--no_track_input', '--no_track_display', '--timed', '3', '--terminate_after_timed', '--stop_existing_session', '--session_name', 'T9Boost-Teste'
        $null = $processo.Handle
        if (-not $processo.WaitForExit(30000)) { $processo.Kill(); throw 'O PresentMon não terminou.' }
        $processo.ExitCode
    }
    $sem = Medir
    if ($sem -eq 0) { throw 'O usuário comum mediu quadros sem a permissão: a explicação dada no aplicativo estaria errada.' }
    Add-LocalGroupMember -SID 'S-1-5-32-559' -Member $nome
    $com = Medir
    if ($com -ne 0) { throw "Com a permissão, o PresentMon terminou com o código $com." }

    # O FPS do desktop: o mesmo usuário, sem administrador, mede o compositor do Windows enquanto uma janela se mexe.
    $sessao = (Get-Process -Id $PID).SessionId
    $compositor = Get-Process dwm | Where-Object SessionId -eq $sessao | Select-Object -First 1
    if (-not $compositor) { throw 'O compositor do Windows não foi encontrado nesta sessão.' }
    Add-Type -AssemblyName System.Windows.Forms
    $janela = [System.Windows.Forms.Form]@{ TopMost = $true; Width = 400; Height = 300 }
    $janela.Show()
    try {
        $medido = 0
        foreach ($tela in @('--no_track_display'), @()) {
            $saida = "$pasta\desktop$($tela.Count).csv"
            icacls $pasta /grant "${nome}:(OI)(CI)M" | Out-Null
            $argumentos = @('--process_id', $compositor.Id, '--output_file', $saida, '--no_console_stats', '--v1_metrics', '--no_track_input', '--no_track_gpu') + $tela + @('--timed', '4', '--terminate_after_timed', '--stop_existing_session', '--session_name', 'T9Boost-Desktop')
            $processo = Start-Process "$pasta\PresentMon.exe" -Credential $credencial -WorkingDirectory $pasta -PassThru -WindowStyle Hidden -ArgumentList $argumentos
            $null = $processo.Handle
            $relogio = [Diagnostics.Stopwatch]::StartNew()
            for ($i = 0; -not $processo.HasExited -and $relogio.Elapsed.TotalSeconds -lt 30; $i++) {
                $janela.Left = 100 + $i % 200
                [System.Windows.Forms.Application]::DoEvents()
                Start-Sleep -Milliseconds 10
            }
            if (-not $processo.HasExited) { $processo.Kill(); throw 'O PresentMon não terminou de medir o desktop.' }
            $quadros = if (Test-Path $saida) { @(Import-Csv $saida).Count } else { 0 }
            "Desktop medido pelo usuário comum, $(if ($tela) { 'modo leve' } else { 'modo completo' }): $quadros quadros em 4 s, código $($processo.ExitCode)."
            $medido = [Math]::Max($medido, $quadros)
        }
        if ($medido -lt 20) { throw 'Com a permissão, o usuário comum não conseguiu medir o FPS do desktop.' }
    } finally {
        $janela.Close()
    }
    "Sem permissão: código $sem. Com permissão, sem administrador: código $com."
} finally {
    Remove-LocalUser $nome
}
