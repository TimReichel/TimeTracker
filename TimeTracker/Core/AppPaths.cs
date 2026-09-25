using System.IO;

namespace TimeTracker.Core;

/// <summary>
/// Alle Dateipfade der App an einer Stelle. Standardmäßig unter %APPDATA%\TimeTracker; Tests
/// übergeben ein temporäres Verzeichnis, damit sie nie die echten Daten des Nutzers anfassen.
/// </summary>
public sealed class AppPaths
{
    public string Root { get; }

    public AppPaths() : this(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TimeTracker"))
    {
    }

    public AppPaths(string root)
    {
        Root = root;
        Directory.CreateDirectory(root);
    }

    public string Database => Path.Combine(Root, "usage.db");
    public string Settings => Path.Combine(Root, "settings.json");
    public string Backups => EnsureDirectory("Backups");
    public string Reports => EnsureDirectory("Reports");

    private string EnsureDirectory(string name)
    {
        var path = Path.Combine(Root, name);
        Directory.CreateDirectory(path);
        return path;
    }
}
