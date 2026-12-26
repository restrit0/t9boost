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

# As máquinas do pipeline têm o Controle de Conta de Usuário desligado: tudo roda como administrador. Esta é a mesma credencial rebaixada
# que o Windows dá aos programas comuns de um administrador quando ele está ligado, na mesma conta e sessão.
Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
public static class SemElevacao
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Startup { public int Size; public string A, Desktop, Title; public int X, Y, W, H, Cx, Cy, Fill, Flags; public short Show, B; public IntPtr C, In, Out, Err; }
    [StructLayout(LayoutKind.Sequential)] struct Info { public IntPtr Process, Thread; public int Id, ThreadId; }
    [DllImport("advapi32", SetLastError = true)] static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32", SetLastError = true)] static extern bool CreateRestrictedToken(IntPtr token, uint flags, int a, IntPtr b, int c, IntPtr d, int e, IntPtr f, out IntPtr result);
    [DllImport("advapi32", SetLastError = true)] static extern bool SetTokenInformation(IntPtr token, int kind, IntPtr data, int length);
    [DllImport("advapi32", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool CreateProcessAsUserW(IntPtr token, string file, string command, IntPtr a, IntPtr b, bool inherit, uint flags, IntPtr environment, string directory, ref Startup startup, out Info info);
    [DllImport("kernel32")] static extern IntPtr GetCurrentProcess();
    static void Check(bool ok) { if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error()); }
    static IntPtr Copy(byte[] bytes) { var memory = Marshal.AllocHGlobal(bytes.Length); Marshal.Copy(bytes, 0, memory, bytes.Length); return memory; }
    static IntPtr Sid(SecurityIdentifier sid) { var bytes = new byte[sid.BinaryLength]; sid.GetBinaryForm(bytes, 0); return Copy(bytes); }
    public static int Abrir(string command, string directory)
    {
        IntPtr token, limited;
        Check(OpenProcessToken(GetCurrentProcess(), 0xF01FF, out token));
        Check(CreateRestrictedToken(token, 4 /* LUA_TOKEN */, 0, IntPtr.Zero, 0, IntPtr.Zero, 0, IntPtr.Zero, out limited));
        var user = WindowsIdentity.GetCurrent().User;
        var pointer = Marshal.AllocHGlobal(16);
        Marshal.WriteIntPtr(pointer, Sid(user));
        Check(SetTokenInformation(limited, 4 /* TokenOwner */, pointer, IntPtr.Size));
        var acl = new RawAcl(2, 2);
        acl.InsertAce(0, new CommonAce(AceFlags.None, AceQualifier.AccessAllowed, 0x10000000, user, false, null));
        acl.InsertAce(1, new CommonAce(AceFlags.None, AceQualifier.AccessAllowed, 0x10000000, new SecurityIdentifier("S-1-5-18"), false, null));
        var bytes = new byte[acl.BinaryLength]; acl.GetBinaryForm(bytes, 0);
        Marshal.WriteIntPtr(pointer, Copy(bytes));
        Check(SetTokenInformation(limited, 6 /* TokenDefaultDacl */, pointer, IntPtr.Size));
        Marshal.WriteIntPtr(pointer, Sid(new SecurityIdentifier("S-1-16-8192"))); // Integridade média.
        Marshal.WriteInt32(pointer, IntPtr.Size, 0x20);
        Check(SetTokenInformation(limited, 25 /* TokenIntegrityLevel */, pointer, 16));
        var startup = new Startup { Size = Marshal.SizeOf<Startup>() };
        Info info;
        Check(CreateProcessAsUserW(limited, null, command, IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero, directory, ref startup, out info));
        return info.Id;
    }
}
'@

function Resultado([string] $nome) {
    $arquivo = Join-Path $saida "$nome.json"
    if (-not (Test-Path $arquivo)) { throw "A etapa $nome não gravou o resultado." }
    Get-Content $arquivo
    if (-not (Get-Content $arquivo -Raw | ConvertFrom-Json).aprovado) { throw "A etapa $nome foi reprovada." }
}
function Etapa([string] $nome, [switch] $SemElevacao) {
    $programa = Join-Path $pasta 'T9Boost.exe'
    $processo = if ($SemElevacao) { Get-Process -Id ([SemElevacao]::Abrir("`"$programa`" --autoteste-leitor $saida $nome", $saida)) }
        else { Start-Process $programa -ArgumentList '--autoteste-leitor', $saida, $nome -PassThru }
    $null = $processo.Handle
    if (-not $processo.WaitForExit(120000)) { $processo.Kill(); throw "A etapa $nome não terminou." }
    Resultado $nome
}

$instalacao = Start-Process $Instalador -ArgumentList '-install', '-silent' -PassThru -Wait
if ($instalacao.ExitCode -notin 0, 183) { throw "O PawnIO não foi instalado: $($instalacao.ExitCode)" }
try {
    Copy-Item $Publicado $pasta -Recurse
    Etapa 'preparar'

    # Um programa comum pode gravar esta variável. Se ela chegasse ao leitor, o .NET tentaria carregar a DLL como administrador e falharia.
    [Environment]::SetEnvironmentVariable('DOTNET_STARTUP_HOOKS', 'C:\nao-existe.dll', 'User')
    Set-Content "$saida\ambiente.cmd" "@echo %DOTNET_STARTUP_HOOKS%> `"$saida\ambiente.txt`"" -Encoding ascii
    $principal = New-ScheduledTaskPrincipal -UserId ([Security.Principal.WindowsIdentity]::GetCurrent().Name) -LogonType Interactive
    Register-ScheduledTask $tarefa -Action (New-ScheduledTaskAction -Execute 'cmd.exe' -Argument "/c `"$saida\ambiente.cmd`"") -Principal $principal | Out-Null
    Start-ScheduledTask $tarefa
    for ($i = 0; $i -lt 100 -and (Get-Content "$saida\ambiente.txt" -ErrorAction SilentlyContinue) -notmatch 'nao-existe'; $i++) { Start-Sleep -Milliseconds 200 }
    if ((Get-Content "$saida\ambiente.txt" -ErrorAction SilentlyContinue) -notmatch 'nao-existe') { throw 'O Windows não entregou a variável do usuário à tarefa: a prova do ambiente limpo não vale.' }

    Etapa 'usuario' -SemElevacao
    'A variável do usuário chega às tarefas do Windows, mas não ao leitor.'
    Etapa 'queda'
    Etapa 'remover'
} finally {
    [Environment]::SetEnvironmentVariable('DOTNET_STARTUP_HOOKS', $null, 'User')
    Unregister-ScheduledTask $tarefa -Confirm:$false -ErrorAction SilentlyContinue
    Unregister-ScheduledTask 'Temperatura do processador' -Confirm:$false -ErrorAction SilentlyContinue
    Get-Content "$env:T9BOOST_DATA\logs\*" -Tail 30 -ErrorAction SilentlyContinue
    Start-Process $Instalador -ArgumentList '-uninstall', '-silent' -Wait
    Remove-Item $pasta -Recurse -Force -ErrorAction SilentlyContinue
}
