using T9Boost.Core.Common;
using T9Boost.Core.Games;
using T9Boost.Core.Files;
using T9Boost.Core.Persistence;
using T9Boost.Core.Recovery;

namespace T9Boost.Core.Tests;

public class MiscTests
{
    [Theory]
    [InlineData("1.0.0", "0.9.9")]
    [InlineData("0.10.0", "0.9.0")]
    [InlineData("1.0.0", "1.0.0-rc.1")]
    [InlineData("1.0.0-beta.10", "1.0.0-beta.2")]
    [InlineData("1.0.0-beta.1", "1.0.0-alpha.9")]
    [InlineData("1.0.0-beta.1", "1.0.0-beta")]
    public void SemVerPrecedence(string newer, string older)
    {
        Assert.True(SemVersion.Parse(newer) > SemVersion.Parse(older));
        Assert.True(SemVersion.Parse("v" + older) < SemVersion.Parse(newer));
    }

    [Theory]
    [InlineData("1.0")]
    [InlineData("01.0.0")]
    [InlineData("1.0.0-")]
    [InlineData("1.0.0/../../x")]
    [InlineData("1.0.0\n")]
    public void InvalidVersionsAreRejected(string text) => Assert.False(SemVersion.TryParse(text, out _));

    [Fact]
    public void BytesUseBrazilianFormat()
    {
        Assert.Equal("9,22 GB", Format.Bytes((long)(9.22 * 1024 * 1024 * 1024)));
        Assert.Equal("952 GB", Format.Bytes(952L * 1024 * 1024 * 1024));
        Assert.Equal("0 B", Format.Bytes(0));
    }

    [Fact]
    public void ReadsSteamLibrariesOnEveryDrive()
    {
        using var box = new Sandbox();
        var steam = box.Dir("Steam");
        var second = box.Dir("D", "SteamLibrary");
        Sandbox.Write(Path.Combine(steam, "steamapps", "libraryfolders.vdf"),
            "\"libraryfolders\"\n{\n \"0\" { \"path\" \"" + steam.Replace("\\", @"\\") + "\" }\n \"1\" { \"path\" \"" + second.Replace("\\", @"\\") + "\" }\n}");
        Sandbox.Write(Path.Combine(second, "steamapps", "appmanifest_730.acf"),
            "\"AppState\"\n{\n\t\"appid\"\t\"730\"\n\t\"name\"\t\"Counter-Strike 2\"\n\t\"installdir\"\t\"Counter-Strike Global Offensive\"\n\t\"SizeOnDisk\"\t\"60000000000\"\n}");
        Directory.CreateDirectory(Path.Combine(second, "steamapps", "common", "Counter-Strike Global Offensive"));
        Sandbox.Write(Path.Combine(second, "steamapps", "appmanifest_1.acf"), "\"AppState\" { \"appid\" \"1\" \"installdir\" \"..\\\\..\\\\fora\" }");
        Sandbox.Write(Path.Combine(second, "steamapps", "appmanifest_2.acf"), "\"AppState\" { corrompido");
        var game = Assert.Single(GameLibrary.Steam(steam));
        Assert.True(game.IsCounterStrike2);
        Assert.Equal(60_000_000_000, game.Size);
        Assert.Null(GameLibrary.LastPlayed(game));
        Sandbox.Write(Path.Combine(second, "steamapps", "appmanifest_730.acf"), "\"AppState\" { \"appid\" \"730\" \"LastPlayed\" \"1798396200\" }");
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1798396200).UtcDateTime, GameLibrary.LastPlayed(game));
        Sandbox.Write(Path.Combine(second, "steamapps", "appmanifest_730.acf"), "\"AppState\" { \"appid\" \"730\" \"LastPlayed\" \"0\" }");
        Assert.Null(GameLibrary.LastPlayed(game)); // Instalado, mas nunca aberto.
        Assert.Null(GameLibrary.LastPlayed(game with { Launcher = "Epic Games" }));
    }

    [Fact]
    public void SettingsAndHistorySurviveReopening()
    {
        using var box = new Sandbox();
        new SettingsStore(box.Database).Update(s => s with { QuarantineRoot = "D:\\Q", InactivityDays = 90 });
        new ExclusionStore(box.Database).Add(box.Desktop, ExclusionKind.Protect);
        new HistoryStore(box.Database).RecordStorage("C:\\", 100, 10);
        new HistoryStore(box.Database).RecordStorage("C:\\", 100, 20);
        var reopened = new Database(box.Database.File);
        Assert.Equal("D:\\Q", new SettingsStore(reopened).Current.QuarantineRoot);
        Assert.Equal(ExclusionKind.Protect, Assert.Single(new ExclusionStore(reopened).All()).Kind);
        Assert.Equal(20, Assert.Single(new HistoryStore(reopened).Storage("C:\\")).Free);
        Assert.True(reopened.CheckIntegrity());
    }

    [Fact]
    public void DefaultsNeverAuthorizeDestructiveAutomation()
    {
        var settings = new AppSettings();
        Assert.False(settings.PurgeExpiredAutomatically);
        Assert.Equal(30, settings.QuarantineRetentionDays);
        Assert.Equal(5, settings.InactivityMonths);
        Assert.NotEqual(UpdateMode.Download, settings.UpdateMode);
        Assert.Empty(settings.AuthorizedFolders);
    }

    [Fact]
    public void NewerDatabaseIsRefusedInsteadOfDamaged()
    {
        using var box = new Sandbox();
        box.Database.Execute("PRAGMA user_version=999;");
        Assert.Throws<InvalidOperationException>(() => new Database(box.Database.File));
    }

    [Fact]
    public void LogsDoNotExposeTheUserName()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (profile.Length <= 3) return;
        Assert.Equal(Path.Combine("%USERPROFILE%", "a.txt"), LocalLog.Redact(Path.Combine(profile, "a.txt")));
    }

    [Fact]
    public void JournalFailedStatusIsReported()
    {
        using var box = new Sandbox();
        var id = box.Journal.BeginSession(OperationKind.Clean, "x", false);
        box.Journal.EndSession(id, SessionStatus.Failed, 0, 1, 0, 0, "erro");
        Assert.Equal(SessionStatus.Failed, box.Journal.FindSession(id)!.Status);
    }
}
