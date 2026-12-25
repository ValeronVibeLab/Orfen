using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Orfen;

public static class OrfenData
{
    // Stable product identity for data storage and single-instance activation.
    public const string ProductId = "Orfen";
    public const string Edition = "Public";
    public static bool IsPortable => File.Exists(Path.Combine(AppContext.BaseDirectory, "portable-profile.enabled"));
    public static string LocalRoot => IsPortable ? Path.Combine(AppContext.BaseDirectory, "Profile") : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private const string ProfileName = ProductId + ".Public";
    public static string ProfileRoot
    {
        get
        {
            var root = LocalRoot;
            var destination = Path.Combine(root, ProfileName);
            if (Directory.Exists(destination)) return destination;
            var legacy = Path.Combine(root, "LunaLocalLlm");
            if (!Directory.Exists(legacy)) return destination;

            Directory.CreateDirectory(root);
            var staging = Path.Combine(root, ".orfen-migration-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(staging);
                CopyProfile(legacy, staging, true);
                // Directory.Move never replaces an existing profile.
                try { Directory.Move(staging, destination); }
                catch (IOException) when (Directory.Exists(destination)) { }
            }
            finally
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, true);
            }
            return destination;
        }
    }

    private static void CopyProfile(string source, string destination, bool topLevel)
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(source))
        {
            var name = Path.GetFileName(entry);
            // Public imports only known shared data from the personal legacy profile.
            if (topLevel && !(name.Equals("app-settings.json", StringComparison.OrdinalIgnoreCase)
                || name.Equals("chats.json", StringComparison.OrdinalIgnoreCase)
                || name.Equals("model-profiles.json", StringComparison.OrdinalIgnoreCase)
                || name.Equals("laboratory.log", StringComparison.OrdinalIgnoreCase)
                || name.Equals("Laboratory", StringComparison.OrdinalIgnoreCase)
                || name.Equals("Diagnostics", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("window-", StringComparison.OrdinalIgnoreCase))) continue;
            if (topLevel && name.Equals("llama-process.json", StringComparison.OrdinalIgnoreCase)) continue;
            var attributes = File.GetAttributes(entry);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Profile contains a link that cannot be migrated safely: " + name);
            var target = Path.Combine(destination, name);
            if ((attributes & FileAttributes.Directory) != 0)
            {
                Directory.CreateDirectory(target);
                CopyProfile(entry, target, false);
            }
            else File.Copy(entry, target, false);
        }
    }

    private const string EditionSuffix = ".Public";
    public static string InstanceSuffix => EditionSuffix + (IsPortable
        ? ".Portable." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(AppContext.BaseDirectory.ToUpperInvariant())))[..12]
        : "");
}
