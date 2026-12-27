using System.IO;
using TimeTracker.Core;
using TimeTracker.Data;

namespace TimeTracker.Services;

/// <summary>
/// Automatic weekly database backup to %APPDATA%\TimeTracker\Backups (the last 8
/// are kept) plus a copy in the OneDrive folder, if present - a cloud backup without
/// its own cloud integration, via the local folder that is synced anyway.
/// </summary>
public sealed class BackupService
{
    private const int KeepAutomaticBackups = 8;

    private readonly UsageDatabase _database;
    private readonly SettingsService _settings;
    private readonly AppPaths _paths;

    public BackupService(UsageDatabase database, SettingsService settings, AppPaths paths)
    {
        _database = database;
        _settings = settings;
        _paths = paths;
    }

    public string BackupFolder => _paths.Backups;

    /// <summary>Called on startup; a failure is not critical and must not disturb the startup.</summary>
    public void RunIfDue()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        if (!SettingsService.IsDue(_settings.Current.LastAutoBackupDate, today, intervalDays: 7))
            return;

        try
        {
            var backupPath = Path.Combine(_paths.Backups, $"usage-{today:yyyyMMdd}.db");
            _database.BackupTo(backupPath);
            CopyToOneDrive(backupPath);
            _settings.Update(s => s.LastAutoBackupDate = Formatting.Iso(today));
            PruneOldBackups();
        }
        catch
        {
            // Convenience feature, not a must.
        }
    }

    /// <summary>Manual backup to a freely chosen location (throws on errors).</summary>
    public void BackupTo(string path) => _database.BackupTo(path);

    private static void CopyToOneDrive(string backupPath)
    {
        var oneDrive = Environment.GetEnvironmentVariable("OneDrive") ?? Environment.GetEnvironmentVariable("OneDriveConsumer");
        if (string.IsNullOrEmpty(oneDrive) || !Directory.Exists(oneDrive))
            return;

        try
        {
            var folder = Path.Combine(oneDrive, "TimeTracker-Backups");
            Directory.CreateDirectory(folder);
            File.Copy(backupPath, Path.Combine(folder, Path.GetFileName(backupPath)), overwrite: true);
        }
        catch
        {
            // e.g. folder currently locked by OneDrive - not critical.
        }
    }

    private void PruneOldBackups()
    {
        foreach (var old in Directory.GetFiles(_paths.Backups, "usage-*.db").OrderDescending().Skip(KeepAutomaticBackups))
        {
            try { File.Delete(old); } catch { /* not critical */ }
        }
    }
}
