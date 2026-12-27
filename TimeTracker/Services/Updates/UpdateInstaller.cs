using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;

namespace TimeTracker.Services.Updates;

/// <summary>
/// File operations of the updater. Windows allows renaming a running .exe (but not overwriting
/// it), so the running file is moved aside to "*.old" and the new one takes its place; the new
/// version is used from the next start on, and "*.old" is deleted then.
/// </summary>
public static class UpdateInstaller
{
    public const string ExeName = "TimeTracker.exe";

    /// <summary>Only a published single-file build can replace itself. A normal build output has
    /// TimeTracker.dll next to the .exe (and would be overwritten by the next build anyway).</summary>
    public static bool IsSelfUpdatable(string? exePath) =>
        !string.IsNullOrEmpty(exePath)
        && Path.GetFileName(exePath).Equals(ExeName, StringComparison.OrdinalIgnoreCase)
        && File.Exists(exePath)
        && !File.Exists(Path.Combine(Path.GetDirectoryName(exePath)!, "TimeTracker.dll"));

    /// <summary>Whether files can be created in the folder (e.g. not under Program Files without admin rights).</summary>
    public static bool CanWrite(string directory)
    {
        try
        {
            var probe = Path.Combine(directory, $".write-test-{Guid.NewGuid():N}");
            File.WriteAllBytes(probe, []);
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Compares the file with a checksum file in the usual "{hex}  {file name}" format.</summary>
    public static bool VerifySha256(string filePath, string checksumFile)
    {
        var expected = checksumFile.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (expected is null || expected.Length != 64)
            return false;
        using var stream = File.OpenRead(filePath);
        var actual = Convert.ToHexString(SHA256.HashData(stream));
        return actual.Equals(expected, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Extracts TimeTracker.exe from the release ZIP to <paramref name="destination"/>.</summary>
    public static void ExtractExe(string zipPath, string destination)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        var entry = archive.Entries.FirstOrDefault(e => e.FullName.Equals(ExeName, StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidDataException($"{ExeName} is missing in the update package.");
        entry.ExtractToFile(destination, overwrite: true);
    }

    /// <summary>Puts <paramref name="newExe"/> in place of <paramref name="currentExe"/> (which may be
    /// running). On failure the previous state is restored.</summary>
    public static void Swap(string currentExe, string newExe)
    {
        var old = currentExe + ".old";
        if (File.Exists(old))
            File.Delete(old);
        File.Move(currentExe, old);
        try
        {
            File.Move(newExe, currentExe);
        }
        catch
        {
            File.Move(old, currentExe);
            throw;
        }
    }

    /// <summary>Removes leftovers of an earlier update (best effort - the old process may still be exiting).</summary>
    public static void CleanupLeftovers(string currentExe)
    {
        foreach (var path in new[] { currentExe + ".old", currentExe + ".new" })
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Retried on the next start.
            }
        }
    }
}
