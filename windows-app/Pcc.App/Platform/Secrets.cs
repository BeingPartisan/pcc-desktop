// Secrets (sync code, mail app password, Digiicampus sign-in) are encrypted by Windows for this
// user only (DPAPI), so another account on the PC, or someone with a copy of the files, can't read
// them. Each kind has its own "purpose" so one can't be swapped in for another.
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Pcc.App.Platform;

public static class Secrets
{
    public static string Protect(string value, string purpose) =>
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value), Encoding.UTF8.GetBytes(purpose), DataProtectionScope.CurrentUser));

    public static string? Unprotect(string secret, string purpose)
    {
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(secret), Encoding.UTF8.GetBytes(purpose), DataProtectionScope.CurrentUser)); }
        catch { return null; }
    }

    /// <summary>A secret kept in its own file. Saving null or "" deletes the file.</summary>
    public sealed class FileSecret(string file, string purpose)
    {
        public string? Load()
        {
            try { return File.Exists(file) ? Unprotect(File.ReadAllText(file), purpose) : null; } catch { return null; }
        }
        public void Save(string? value)
        {
            if (string.IsNullOrEmpty(value)) { try { File.Delete(file); } catch { } return; }
            var tmp = file + ".tmp";
            File.WriteAllText(tmp, Protect(value, purpose));
            File.Move(tmp, file, true);
        }
    }
}
