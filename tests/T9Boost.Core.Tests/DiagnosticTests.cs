using T9Boost.Core.Diagnostics;

namespace T9Boost.Core.Tests;

public class DiagnosticTests
{
    private const long Gb = 1024L * 1024 * 1024;

    private static SystemSnapshot Healthy() => new()
    {
        Hardware = new(new("Windows 11 Pro", "24H2", 26100, 1, "x64", null, DateTime.UtcNow), new("CPU", "X", 8, 16, 4500, null),
            [new("GPU dedicada", "NVIDIA", 12 * Gb, "1", null, false, true)],
            [new("A", null, null, 16 * Gb, 6000, 6000, "DDR5"), new("B", null, null, 16 * Gb, 6000, 6000, "DDR5")], 4,
            new(null, null, null, null, null, true, true), [new("SSD", null, 1000 * Gb, DriveKind.Ssd, "NVMe", null, "Íntegro", true, 3, 40, 100)],
            [new("C:\\", "", "NTFS", 1000 * Gb, 500 * Gb, true)], [new("Monitor", 1920, 1080, 240, 240, true, "GPU dedicada")]),
        Samples = [new() { CpuPercent = 99, GpuPercent = 99, Memory = new(32 * Gb, 20 * Gb, 5 * Gb, 15 * Gb, 40 * Gb), PagesInputPerSecond = 0, CpuTemperature = 60, GpuTemperature = 60 }],
        PowerPlan = PowerPlan.Balanced, GameModeEnabled = true, DeviceProblems = [], Events = [], Startup = [], PageFileEnabled = true,
    };

    [Fact]
    public void HealthyComputerScoresMaximumEvenUnderFullLoad()
    {
        var report = DiagnosticEngine.Evaluate(Healthy(), DateTime.UtcNow);
        Assert.Equal(100, report.Score); // CPU e GPU a 99% não são, isoladamente, problema.
        Assert.Empty(report.Findings);
    }

    [Fact]
    public void NearlyFullSystemDriveIsCriticalAndSuggestsTheOtherDrive()
    {
        var s = Healthy();
        s = s with { Hardware = s.Hardware with { Volumes = [new("C:\\", "", "NTFS", 952 * Gb, 9 * Gb, true), new("D:\\", "", "NTFS", 1000 * Gb, 965 * Gb, false)] } };
        var finding = Assert.Single(DiagnosticEngine.Evaluate(s, DateTime.UtcNow).Findings);
        Assert.Equal(Severity.Critical, finding.Severity);
        Assert.Contains("D:\\", finding.Recommendation);
    }

    [Fact]
    public void HighMemoryIsOnlyCriticalWithPagingOrExhaustion()
    {
        var s = Healthy();
        SystemSnapshot With(long available, double pages) => s with { Samples = [new() { Memory = new(16 * Gb, available, 0, 10 * Gb, 32 * Gb), PagesInputPerSecond = pages }] };
        Assert.Equal("memory.high", Assert.Single(DiagnosticEngine.Evaluate(With((long)(2.5 * Gb), 5), DateTime.UtcNow).Findings).Id);
        Assert.Equal("memory.pressure", Assert.Single(DiagnosticEngine.Evaluate(With(Gb / 2, 500), DateTime.UtcNow).Findings).Id);
        Assert.Empty(DiagnosticEngine.Evaluate(With(6 * Gb, 500), DateTime.UtcNow).Findings);
    }

    [Fact]
    public void HypothesesAndInformationNeverReduceTheScore()
    {
        var s = Healthy();
        s = s with
        {
            Hardware = s.Hardware with { Memory = [new("A", null, null, 16 * Gb, 6000, 4800, "DDR5")] },
            GameModeEnabled = false, OnBattery = true, RebootPending = true,
            Applications = [new("render", null, 1, Gb, 80)],
            Startup = [.. Enumerable.Range(0, 20).Select(i => new StartupEntry("App" + i, "", "", true))],
        };
        var report = DiagnosticEngine.Evaluate(s, DateTime.UtcNow);
        Assert.True(report.Findings.Count >= 6);
        Assert.Equal(100, report.Score);
        Assert.All(report.Findings, f => Assert.Equal(0, f.Penalty));
    }

    [Fact]
    public void PenaltiesOnlyComeFromConfirmedProblemsAndScoreStaysInRange()
    {
        var s = Healthy();
        s = s with
        {
            Hardware = s.Hardware with
            {
                Volumes = [new("C:\\", "", "NTFS", 952 * Gb, Gb, true)], Drives = [new("SSD", null, 1, DriveKind.Ssd, null, null, "Não íntegro", false, null, null, null)],
                Monitors = [new("Monitor", 1920, 1080, 60, 240, true, null)], Gpus = [new("Microsoft Basic Display Adapter", null, null, null, null, false, true)],
            },
            PowerPlan = PowerPlan.PowerSaver, DeviceProblems = [new("USB", 28)],
            Events = [new("BugCheck", 2, DateTime.UtcNow), new("WHEA", 4, DateTime.UtcNow), new("KernelPower", 1, DateTime.UtcNow)],
        };
        var report = DiagnosticEngine.Evaluate(s, DateTime.UtcNow);
        Assert.Equal(0, report.Score);
        Assert.All(report.Findings.Where(f => f.Penalty > 0), f => Assert.Equal(Certainty.Confirmed, f.Certainty));
        Assert.DoesNotContain(report.Findings, f => f.Id == "event.KernelPower"); // Um único desligamento não caracteriza problema.
        Assert.Equal(Severity.Critical, report.Findings[0].Severity);
    }

    [Fact]
    public void MissingDataIsNotReportedAsVerified()
    {
        var s = Healthy() with { Samples = [], DeviceProblems = null, Events = null, Unavailable = ["Temperatura do processador"] };
        var report = DiagnosticEngine.Evaluate(s, DateTime.UtcNow);
        Assert.DoesNotContain("Temperaturas", report.Verified);
        Assert.DoesNotContain("Pressão de memória", report.Verified);
        Assert.DoesNotContain("Dispositivos e drivers", report.Verified);
        Assert.Contains("Temperatura do processador", report.Unavailable);
    }
}
