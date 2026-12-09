using System;
using System.IO;
using KjcBusinessHub.UI;

namespace KjcBusinessHub.Application.Tests;

public sealed class LegacyStorageRelocationTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"kjcbh-relocation-{Guid.NewGuid():N}");
    private readonly RuntimeProfile _legacy;
    private readonly RuntimeProfile _target;

    public LegacyStorageRelocationTests()
    {
        _legacy = new RuntimeProfile(RuntimeMode.Production, Path.Combine(_tempRoot, "Local", "KjcBusinessHub"));
        _target = new RuntimeProfile(RuntimeMode.Production, Path.Combine(_tempRoot, "Roaming", "KjcBusinessHub"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    [Fact]
    public void Storage_root_is_never_velopacks_install_root()
    {
        var installRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KjcBusinessHub");

        var production = RuntimeProfileDetector.Detect(["--mode=production"]);
        var development = RuntimeProfileDetector.Detect(["--mode=development"]);

        Assert.NotEqual(installRoot, production.StorageRoot);
        Assert.NotEqual(installRoot, development.StorageRoot);
        Assert.Equal(installRoot, RuntimeProfileDetector.GetLegacyStorageRoot(RuntimeMode.Production));
    }

    [Fact]
    public void Moves_database_with_sidecars_settings_marker_and_logs()
    {
        WriteLegacy("kjcbusinesshub.db", "db");
        WriteLegacy("kjcbusinesshub.db-wal", "wal");
        WriteLegacy("settings.json", "settings");
        WriteLegacy("pending-update.json", "marker");
        WriteLegacy(Path.Combine("logs", "kjcbusinesshub-20260101.log"), "log");
        // Velopack-owned content next to our files must be left alone.
        WriteLegacy(Path.Combine("current", "KjcBusinessHub.UI.exe"), "exe");

        var result = LegacyStorageRelocation.Run(_target, _legacy.StorageRoot);

        Assert.Equal(_target.StorageRoot, result.Profile.StorageRoot);
        Assert.Empty(result.Warnings);
        Assert.Equal("db", File.ReadAllText(_target.DatabasePath));
        Assert.Equal("wal", File.ReadAllText(_target.DatabasePath + "-wal"));
        Assert.Equal("settings", File.ReadAllText(_target.SettingsPath));
        Assert.Equal("marker", File.ReadAllText(Path.Combine(_target.StorageRoot, "pending-update.json")));
        Assert.Equal("log", File.ReadAllText(Path.Combine(_target.LogsDirectory, "kjcbusinesshub-20260101.log")));

        Assert.False(File.Exists(_legacy.DatabasePath));
        Assert.False(File.Exists(_legacy.DatabasePath + "-wal"));
        Assert.False(File.Exists(_legacy.SettingsPath));
        Assert.False(Directory.Exists(_legacy.LogsDirectory));
        Assert.True(File.Exists(Path.Combine(_legacy.StorageRoot, "current", "KjcBusinessHub.UI.exe")));
    }

    [Fact]
    public void Is_a_no_op_without_legacy_data()
    {
        Directory.CreateDirectory(Path.Combine(_legacy.StorageRoot, "current"));

        var result = LegacyStorageRelocation.Run(_target, _legacy.StorageRoot);

        Assert.Equal(_target.StorageRoot, result.Profile.StorageRoot);
        Assert.Empty(result.Notices);
        Assert.Empty(result.Warnings);
        Assert.False(Directory.Exists(_target.StorageRoot));
    }

    [Fact]
    public void Never_overwrites_data_already_in_the_new_root()
    {
        WriteLegacy("kjcbusinesshub.db", "legacy-db");
        WriteLegacy("settings.json", "legacy-settings");
        WriteTarget("kjcbusinesshub.db", "new-db");
        WriteTarget("settings.json", "new-settings");

        var result = LegacyStorageRelocation.Run(_target, _legacy.StorageRoot);

        Assert.Equal(_target.StorageRoot, result.Profile.StorageRoot);
        Assert.Empty(result.Warnings);
        Assert.Equal("new-db", File.ReadAllText(_target.DatabasePath));
        Assert.Equal("new-settings", File.ReadAllText(_target.SettingsPath));
        Assert.Equal("legacy-db", File.ReadAllText(_legacy.DatabasePath));
        Assert.Equal("legacy-settings", File.ReadAllText(_legacy.SettingsPath));
    }

    [Fact]
    public void Falls_back_to_legacy_root_and_rolls_back_when_database_cannot_be_moved()
    {
        WriteLegacy("kjcbusinesshub.db", "db");
        WriteLegacy("kjcbusinesshub.db-wal", "wal");
        WriteLegacy("settings.json", "settings");
        // A directory where the -wal file should land makes that move fail after the main file moved.
        Directory.CreateDirectory(_target.DatabasePath + "-wal");

        var result = LegacyStorageRelocation.Run(_target, _legacy.StorageRoot);

        Assert.Equal(_legacy.StorageRoot, result.Profile.StorageRoot);
        Assert.NotEmpty(result.Warnings);
        Assert.Equal("db", File.ReadAllText(_legacy.DatabasePath));
        Assert.Equal("wal", File.ReadAllText(_legacy.DatabasePath + "-wal"));
        Assert.Equal("settings", File.ReadAllText(_legacy.SettingsPath));
        Assert.False(File.Exists(_target.DatabasePath));
        Assert.False(File.Exists(_target.SettingsPath));
    }

    private void WriteLegacy(string relativePath, string content) => Write(_legacy.StorageRoot, relativePath, content);

    private void WriteTarget(string relativePath, string content) => Write(_target.StorageRoot, relativePath, content);

    private static void Write(string root, string relativePath, string content)
    {
        var path = Path.Combine(root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }
}
