using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KjcBusinessHub.UI.Updates;

namespace KjcBusinessHub.UI;

/// <summary>
/// Moves user data out of the storage root used by versions up to 1.1.0
/// (<c>%LOCALAPPDATA%\KjcBusinessHub</c>) into the current one.
/// </summary>
/// <remarks>
/// The old root is also Velopack's install root for this package. Setup.exe kills the app and then
/// renames and later deletes that whole directory when it updates or repairs an installation, so
/// anything of ours left in there either blocks the installer ("Failed to remove existing
/// application directory") or is lost. This runs on every start before anything opens the
/// database and before Velopack's lifecycle hooks; once the data has been moved it is a no-op.
/// </remarks>
public static class LegacyStorageRelocation
{
    // After an unclean shutdown SQLite keeps committed data in the -wal/-shm sidecars, so the
    // database only moves if every one of these files that exists moves with it.
    private static readonly string[] DatabaseFileSuffixes = ["", "-wal", "-shm", "-journal"];

    /// <summary>
    /// Returns the profile to run with: <paramref name="profile"/> normally, or a profile pointing at
    /// <paramref name="legacyStorageRoot"/> when the database is there and could not be moved.
    /// </summary>
    public static StorageRelocationResult Run(RuntimeProfile profile, string legacyStorageRoot)
    {
        var notices = new List<string>();
        var warnings = new List<string>();

        if (SamePath(profile.StorageRoot, legacyStorageRoot) || !Directory.Exists(legacyStorageRoot))
        {
            return new StorageRelocationResult(profile, notices, warnings);
        }

        var legacy = new RuntimeProfile(profile.Mode, legacyStorageRoot);

        if (File.Exists(legacy.DatabasePath))
        {
            if (File.Exists(profile.DatabasePath))
            {
                notices.Add($"A database exists in both {profile.StorageRoot} and the legacy location {legacyStorageRoot}; using the former and leaving the legacy copy untouched.");
            }
            else if (TryMoveDatabase(legacy, profile, warnings))
            {
                notices.Add($"Moved the database from {legacyStorageRoot} to {profile.StorageRoot}.");
            }
            else
            {
                warnings.Add(
                    $"Keeping user data in {legacyStorageRoot} for this run. The installer deletes that directory, " +
                    "so close any program that has the database open and restart the application to retry the move.");
                return new StorageRelocationResult(legacy, notices, warnings);
            }
        }

        TryMoveFile(legacy.SettingsPath, profile.SettingsPath, "settings file", notices, warnings);
        TryMoveFile(
            Path.Combine(legacyStorageRoot, UpdateService.PendingUpdateMarkerFileName),
            Path.Combine(profile.StorageRoot, UpdateService.PendingUpdateMarkerFileName),
            "pending update marker",
            notices,
            warnings);
        TryMoveLogs(legacy.LogsDirectory, profile.LogsDirectory, notices, warnings);

        return new StorageRelocationResult(profile, notices, warnings);
    }

    private static bool TryMoveDatabase(RuntimeProfile legacy, RuntimeProfile target, List<string> warnings)
    {
        var moved = new List<(string From, string To)>();
        try
        {
            Directory.CreateDirectory(target.StorageRoot);
            foreach (var suffix in DatabaseFileSuffixes)
            {
                var from = legacy.DatabasePath + suffix;
                if (!File.Exists(from))
                {
                    continue;
                }

                var to = target.DatabasePath + suffix;
                // The main file is known not to exist at the target; stale sidecars without a
                // database next to them must not survive, so overwriting is safe here.
                File.Move(from, to, overwrite: true);
                moved.Add((from, to));
            }

            return true;
        }
        catch (Exception ex)
        {
            warnings.Add($"Could not move the database from {legacy.StorageRoot} to {target.StorageRoot}: {ex.Message}");
            for (var i = moved.Count - 1; i >= 0; i--)
            {
                var (from, to) = moved[i];
                try
                {
                    File.Move(to, from, overwrite: true);
                }
                catch (Exception rollbackEx)
                {
                    warnings.Add($"Could not move {to} back to {from}: {rollbackEx.Message}");
                }
            }

            return false;
        }
    }

    private static void TryMoveFile(string from, string to, string description, List<string> notices, List<string> warnings)
    {
        if (!File.Exists(from))
        {
            return;
        }

        if (File.Exists(to))
        {
            notices.Add($"Left the legacy {description} at {from} because {to} already exists.");
            return;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Move(from, to);
            notices.Add($"Moved the {description} from {from} to {to}.");
        }
        catch (Exception ex)
        {
            warnings.Add($"Could not move the {description} from {from} to {to}: {ex.Message}");
        }
    }

    private static void TryMoveLogs(string from, string to, List<string> notices, List<string> warnings)
    {
        if (!Directory.Exists(from))
        {
            return;
        }

        var movedCount = 0;
        try
        {
            Directory.CreateDirectory(to);
            foreach (var file in Directory.EnumerateFiles(from))
            {
                var destination = Path.Combine(to, Path.GetFileName(file));
                if (File.Exists(destination))
                {
                    continue;
                }

                File.Move(file, destination);
                movedCount++;
            }

            if (!Directory.EnumerateFileSystemEntries(from).Any())
            {
                Directory.Delete(from);
            }
        }
        catch (Exception ex)
        {
            warnings.Add($"Could not move all log files from {from} to {to}: {ex.Message}");
        }

        if (movedCount > 0)
        {
            notices.Add($"Moved {movedCount} log file(s) from {from} to {to}.");
        }
    }

    private static bool SamePath(string left, string right)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return string.Equals(Normalize(left), Normalize(right), comparison);

        static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }
}

/// <summary>Outcome of <see cref="LegacyStorageRelocation.Run"/>; messages are logged once logging is up.</summary>
public sealed record StorageRelocationResult(
    RuntimeProfile Profile,
    IReadOnlyList<string> Notices,
    IReadOnlyList<string> Warnings);
