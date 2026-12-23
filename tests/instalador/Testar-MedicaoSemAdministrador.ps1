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
    "Sem permissão: código $sem. Com permissão, sem administrador: código $com."
} finally {
    Remove-LocalUser $nome
}
