using System.IO;
using TimeTracker.Core;
using TimeTracker.Data;

namespace TimeTracker.Services;

/// <summary>
/// Automatisches wöchentliches Datenbank-Backup nach %APPDATA%\TimeTracker\Backups (die letzten 8
/// werden behalten) plus eine Kopie in den OneDrive-Ordner, falls vorhanden - Cloud-Backup ohne
/// eigene Cloud-Anbindung, über den ohnehin synchronisierten lokalen Ordner.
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

    /// <summary>Beim Start aufgerufen; ein Fehlschlag ist unkritisch und darf den Start nicht stören.</summary>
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
            // Komfort-Feature, kein Muss.
        }
    }

    /// <summary>Manuelles Backup an einen frei gewählten Ort (wirft bei Fehlern).</summary>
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
            // z. B. Ordner gerade von OneDrive gesperrt - unkritisch.
        }
    }

    private void PruneOldBackups()
    {
        foreach (var old in Directory.GetFiles(_paths.Backups, "usage-*.db").OrderDescending().Skip(KeepAutomaticBackups))
        {
            try { File.Delete(old); } catch { /* nicht kritisch */ }
        }
    }
}
