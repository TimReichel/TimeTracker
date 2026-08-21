using System.IO;
using System.Text.Json;

namespace TimeTracker.Services;

/// <summary>
/// Persistente Nutzereinstellungen: eigene Kategorie-Zuordnungen (überschreiben die
/// eingebauten Defaults aus <see cref="CategoryMapper"/>) und Tages-Zeitlimits je Kategorie.
/// </summary>
public sealed class AppSettings
{
    public Dictionary<string, string> CategoryOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Fenstertitel-Textmuster (Teilstring, ohne Groß-/Kleinschreibung) -> Kategorie.
    /// Hat Vorrang vor der Prozess-Kategorie, z. B. "YouTube" im Chrome-Titel -> Unterhaltung.</summary>
    public Dictionary<string, string> TitleCategoryRules { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Prozessnamen, die komplett von der Zeiterfassung ausgenommen sind (z. B. für private Tools).</summary>
    public HashSet<string> ExcludedProcesses { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Client-ID der eigenen Spotify-App (developer.spotify.com/dashboard). Ohne diese
    /// kein Song-Tracking möglich - siehe <see cref="Services.SpotifyAuthService"/>.</summary>
    public string? SpotifyClientId { get; set; }

    /// <summary>Refresh-Token nach erfolgreichem Spotify-Login (PKCE, kein Client-Secret nötig/gespeichert).</summary>
    public string? SpotifyRefreshToken { get; set; }

    /// <summary>Kategorie -> Tageslimit in Minuten. 0 oder nicht vorhanden = kein Limit.</summary>
    public Dictionary<string, int> CategoryLimitMinutes { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Kategorie -> Datum (yyyy-MM-dd) der letzten Limit-Benachrichtigung, um Spam zu vermeiden.</summary>
    public Dictionary<string, string> LastLimitNotificationDate { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Nach wie vielen Minuten ohne Eingabe der Nutzer als "abwesend" gilt.</summary>
    public int IdleThresholdMinutes { get; set; } = 2;

    /// <summary>Datum (yyyy-MM-dd) des letzten automatischen wöchentlichen Datenbank-Backups.</summary>
    public string? LastAutoBackupDate { get; set; }

    /// <summary>Datum (yyyy-MM-dd) des letzten automatisch erzeugten Wochenberichts.</summary>
    public string? LastWeeklyReportDate { get; set; }

    /// <summary>Datum (yyyy-MM-dd) der letzten Tagesabschluss-Zusammenfassung, um Mehrfachversand zu vermeiden.</summary>
    public string? LastDailySummaryDate { get; set; }

    /// <summary>Ob abends eine Tray-Zusammenfassung des Tages erscheinen soll.</summary>
    public bool DailySummaryEnabled { get; set; } = true;

    /// <summary>Ab welcher Uhrzeit (Stunde, 0-23) die Tagesabschluss-Zusammenfassung erscheinen darf.</summary>
    public int DailySummaryHour { get; set; } = 20;
}

/// <summary>
/// Lädt/speichert <see cref="AppSettings"/> als JSON unter %APPDATA%\TimeTracker\settings.json.
/// </summary>
public sealed class SettingsService
{
    private readonly string _filePath;

    public AppSettings Current { get; private set; }

    public SettingsService() : this(DefaultFilePath())
    {
    }

    /// <summary>Für Tests: erlaubt einen beliebigen Pfad statt %APPDATA%\TimeTracker\settings.json.</summary>
    public SettingsService(string filePath)
    {
        _filePath = filePath;
        Current = Load();
    }

    private static string DefaultFilePath()
    {
        var folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "TimeTracker");
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, "settings.json");
    }

    private AppSettings Load()
    {
        if (!File.Exists(_filePath))
            return new AppSettings();

        try
        {
            var json = File.ReadAllText(_filePath);
            return JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
        }
        catch
        {
            // Beschädigte/inkompatible Settings-Datei -> mit Defaults neu starten statt abzustürzen.
            return new AppSettings();
        }
    }

    public void Save()
    {
        var json = JsonSerializer.Serialize(Current, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(_filePath, json);
    }

    /// <summary>Serialisiert die aktuellen Einstellungen als JSON-Text (für den manuellen Export).</summary>
    public string ExportToJson() => JsonSerializer.Serialize(Current, new JsonSerializerOptions { WriteIndented = true });

    /// <summary>
    /// Übernimmt Einstellungen aus einem zuvor exportierten JSON-Text und speichert sie sofort.
    /// Wirft, wenn der Text kein gültiges <see cref="AppSettings"/>-JSON ist.
    /// </summary>
    public void ImportFromJson(string json)
    {
        var imported = JsonSerializer.Deserialize<AppSettings>(json)
            ?? throw new InvalidOperationException("Die Datei enthält keine gültigen TimeTracker-Einstellungen.");
        Current = imported;
        Save();
    }
}
