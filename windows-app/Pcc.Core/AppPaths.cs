// Where PCC keeps its things on this PC.
//   %APPDATA%\PCC              settings, synced data files, backups, logs, the dashboard's web profile
// A different folder can be given (--data <folder>), so a development copy never touches the real one.
// Electron PCC used %APPDATA%\personal-command-center; that folder is only ever read (to move data across).
namespace Pcc.Core;

public sealed class AppPaths
{
    public string Data { get; }
    public bool IsDefault { get; }

    public AppPaths(string? overrideFolder = null)
    {
        IsDefault = string.IsNullOrWhiteSpace(overrideFolder);
        Data = IsDefault
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PCC")
            : Path.GetFullPath(overrideFolder!);
        Directory.CreateDirectory(Data);
        Directory.CreateDirectory(Logs);
    }

    public string Logs => Path.Combine(Data, "logs");
    public string WebProfile => Path.Combine(Data, "webview");
    public string Settings => Path.Combine(Data, "pcc-native.json");
    public string Backups => Path.Combine(Data, "backups");
    public string File(string name) => Path.Combine(Data, name);

    /// <summary>
    /// Where one of the developer's key files is (pcc-broadcast-key.pem, pcc-feedback-key.pem), or null.
    /// Looks in this data folder, then (real copy only, never a test copy) in Electron PCC's folder.
    /// Only the path is worked out here; the key itself is read only at the moment it's used.
    /// </summary>
    public string? KeyFile(string name)
    {
        var mine = File(name);
        if (System.IO.File.Exists(mine)) return mine;
        if (IsDefault && ElectronData is { } e && System.IO.File.Exists(Path.Combine(e, name))) return Path.Combine(e, name);
        return null;
    }

    /// <summary>Electron PCC's data folder, if it exists on this PC.</summary>
    public static string? ElectronData
    {
        get
        {
            var p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "personal-command-center");
            return Directory.Exists(p) ? p : null;
        }
    }

    /// <summary>A short id for this data folder, so two copies with different folders can both run.</summary>
    public string InstanceKey
    {
        get
        {
            var h = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Data.ToLowerInvariant()));
            return Convert.ToHexString(h, 0, 6);
        }
    }
}
