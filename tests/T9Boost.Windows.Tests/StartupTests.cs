using Microsoft.Win32;

namespace T9Boost.Windows.Tests;

public class StartupTests
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    [Fact]
    public void Inicializacao_respeita_e_desfaz_a_marca_do_Gerenciador_de_Tarefas()
    {
        using var run = Registry.CurrentUser.CreateSubKey(Run);
        using var approved = Registry.CurrentUser.CreateSubKey(Approved);
        var (command, mark) = (run.GetValue("T9Boost"), approved.GetValue("T9Boost"));
        try
        {
            Shell.StartsWithWindows = true;
            Assert.True(Shell.StartsWithWindows);
            Assert.EndsWith("\" --bandeja", (string)run.GetValue("T9Boost")!);

            approved.SetValue("T9Boost", new byte[] { 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, RegistryValueKind.Binary);
            Assert.False(Shell.StartsWithWindows);
            Assert.True(Shell.IsStartupRegistered);

            Shell.StartsWithWindows = true;
            Assert.True(Shell.StartsWithWindows);

            Shell.StartsWithWindows = false;
            Assert.False(Shell.StartsWithWindows || Shell.IsStartupRegistered);
        }
        finally
        {
            if (command is not null) run.SetValue("T9Boost", command);
            else run.DeleteValue("T9Boost", throwOnMissingValue: false);
            if (mark is not null) approved.SetValue("T9Boost", mark);
            else approved.DeleteValue("T9Boost", throwOnMissingValue: false);
        }
    }
}
