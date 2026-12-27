using System.IO;

namespace TimeTracker.Core;

/// <summary>
/// All file paths of the app in one place. By default under %APPDATA%\TimeTracker; tests
/// pass a temporary directory so they never touch the user's real data.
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
