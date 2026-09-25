using System.IO;
using System.Text.Json;
using TimeTracker.Core;

namespace TimeTracker.Services;

public enum AppTheme { System, Light, Dark }

/// <summary>Persistente Nutzereinstellungen (JSON unter %APPDATA%\TimeTracker\settings.json).</summary>
public sealed class AppSettings
{
    /// <summary>Prozessname -> Kategorie; überschreibt die eingebauten Defaults aus <see cref="CategoryMapper"/>.</summary>
    public Dictionary<string, string> CategoryOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Fenstertitel-Teilstring (ohne Groß-/Kleinschreibung) -> Kategorie. Hat Vorrang vor der
    /// Prozess-Kategorie, z. B. "YouTube" im Browser-Titel -> Unterhaltung.</summary>
    public Dictionary<string, string> TitleCategoryRules { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Prozesse, die komplett von der Zeiterfassung ausgenommen sind.</summary>
    public HashSet<string> ExcludedProcesses { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Kategorie -> Tageslimit in Minuten. 0 oder fehlend = kein Limit.</summary>
    public Dictionary<string, int> CategoryLimitMinutes { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Kategorie -> Datum der letzten Limit-Benachrichtigung (höchstens eine pro Tag).</summary>
    public Dictionary<string, string> LastLimitNotificationDate { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public int IdleThresholdMinutes { get; set; } = 2;

    public bool DailySummaryEnabled { get; set; } = true;
    public int DailySummaryHour { get; set; } = 20;
    public string? LastDailySummaryDate { get; set; }

    public int FocusMinutes { get; set; } = 25;
    public int BreakMinutes { get; set; } = 5;

    public AppTheme Theme { get; set; } = AppTheme.System;

    public string? LastAutoBackupDate { get; set; }
    public string? LastWeeklyReportDate { get; set; }

    /// <summary>Client-ID der eigenen Spotify-App (developer.spotify.com/dashboard).</summary>
    public string? SpotifyClientId { get; set; }

    /// <summary>Refresh-Token nach erfolgreichem Login (PKCE - kein Client-Secret nötig/gespeichert).</summary>
    public string? SpotifyRefreshToken { get; set; }

    /// <summary>Ersetzt null-Collections (z. B. aus einer von Hand bearbeiteten Export-Datei mit
    /// "Feld": null) durch leere Instanzen und klemmt Zahlenwerte in gültige Bereiche.</summary>
    public void Normalize()
    {
        CategoryOverrides = new(CategoryOverrides ?? [], StringComparer.OrdinalIgnoreCase);
        TitleCategoryRules = new(TitleCategoryRules ?? [], StringComparer.OrdinalIgnoreCase);
        ExcludedProcesses = new(ExcludedProcesses ?? [], StringComparer.OrdinalIgnoreCase);
        CategoryLimitMinutes = new(CategoryLimitMinutes ?? [], StringComparer.OrdinalIgnoreCase);
        LastLimitNotificationDate = new(LastLimitNotificationDate ?? [], StringComparer.OrdinalIgnoreCase);

        IdleThresholdMinutes = Math.Clamp(IdleThresholdMinutes, 1, 120);
        DailySummaryHour = Math.Clamp(DailySummaryHour, 0, 23);
        FocusMinutes = Math.Clamp(FocusMinutes, 1, 240);
        BreakMinutes = Math.Clamp(BreakMinutes, 1, 120);
    }

    /// <summary>Alle vom Nutzer frei vergebenen Kategorienamen (für Farbzuordnung und Auswahllisten).</summary>
    public IEnumerable<string> CustomCategories =>
        CategoryOverrides.Values.Concat(TitleCategoryRules.Values)
            .Where(c => !CategoryMapper.FixedCategories.Contains(c, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Lädt und speichert <see cref="AppSettings"/>. Schreibzugriffe laufen über <see cref="Update"/>:
/// unter einer Sperre und atomar (erst temporäre Datei, dann umbenennen), damit ein Absturz oder
/// zwei gleichzeitige Speichervorgänge nie eine halb geschriebene settings.json hinterlassen.
/// </summary>
public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _filePath;
    private readonly object _lock = new();

    public AppSettings Current { get; private set; }

    /// <summary>Nach jedem Speichern (auch nach einem Import).</summary>
    public event Action? Changed;

    public SettingsService(string filePath)
    {
        _filePath = filePath;
        Current = Load();
    }

    private AppSettings Load()
    {
        try
        {
            if (File.Exists(_filePath))
            {
                var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_filePath)) ?? new AppSettings();
                settings.Normalize();
                return settings;
            }
        }
        catch
        {
            // Beschädigte Datei -> mit Defaults weiter statt abzustürzen.
        }
        return new AppSettings();
    }

    /// <summary>Ändert die Einstellungen und speichert sie sofort.</summary>
    public void Update(Action<AppSettings> change)
    {
        lock (_lock)
        {
            change(Current);
            WriteToDisk();
        }
        Changed?.Invoke();
    }

    public void Save() => Update(_ => { });

    private void WriteToDisk()
    {
        var tempPath = _filePath + ".tmp";
        File.WriteAllText(tempPath, JsonSerializer.Serialize(Current, JsonOptions));
        File.Move(tempPath, _filePath, overwrite: true);
    }

    public string ExportToJson()
    {
        lock (_lock)
            return JsonSerializer.Serialize(Current, JsonOptions);
    }

    /// <summary>Übernimmt zuvor exportierte Einstellungen. Das Spotify-Login (Refresh-Token) bleibt
    /// dabei erhalten - es gehört zu diesem PC, nicht in eine Export-Datei.</summary>
    public void ImportFromJson(string json)
    {
        var imported = JsonSerializer.Deserialize<AppSettings>(json)
            ?? throw new InvalidOperationException("Die Datei enthält keine gültigen TimeTracker-Einstellungen.");
        imported.Normalize();
        lock (_lock)
        {
            imported.SpotifyRefreshToken = Current.SpotifyRefreshToken;
            Current = imported;
            WriteToDisk();
        }
        Changed?.Invoke();
    }

    /// <summary>Gemeinsame "ist ein periodischer Task fällig?"-Prüfung (Backup, Wochenbericht).</summary>
    public static bool IsDue(string? lastRunDate, DateOnly today, int intervalDays)
    {
        if (lastRunDate is null || !DateOnly.TryParse(lastRunDate, out var lastRun))
            return true;
        return today.DayNumber - lastRun.DayNumber >= intervalDays;
    }
}
