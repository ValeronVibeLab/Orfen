using System.Diagnostics;
using System.IO;
using System.Windows;
using MessageBox = System.Windows.MessageBox;

namespace Orfen;

internal enum ChatLinkKind { Web, DirectoryOrFile }

internal sealed record ChatLinkTarget(ChatLinkKind Kind, string Destination);

internal static class ChatLinkPolicy
{
    // Classification performs no I/O. Existence is checked only after a click.
    internal static ChatLinkTarget? Classify(string? address)
    {
        if (string.IsNullOrWhiteSpace(address) || address.Any(char.IsControl)) return null;
        var value = address.Trim();
        if (Uri.TryCreate(value, UriKind.Absolute, out var web) &&
            (web.Scheme == Uri.UriSchemeHttp || web.Scheme == Uri.UriSchemeHttps))
            return !string.IsNullOrEmpty(web.Host) && string.IsNullOrEmpty(web.UserInfo)
                ? new(ChatLinkKind.Web, web.AbsoluteUri) : null;

        if (value.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out var file) || !file.IsFile ||
                !string.IsNullOrEmpty(file.Host) || !string.IsNullOrEmpty(file.Query) ||
                !string.IsNullOrEmpty(file.Fragment)) return null;
            value = file.LocalPath;
        }
        // Markdown may percent-encode spaces in a local path.
        try { value = Uri.UnescapeDataString(value); }
        catch (UriFormatException) { return null; }
        // Only absolute local drive paths. UNC/device paths and alternate streams are excluded.
        if (value.Length < 3 || !char.IsAsciiLetter(value[0]) || value[1] != ':' ||
            (value[2] != '\\' && value[2] != '/')) return null;
        if (value[2..].IndexOfAny(Path.GetInvalidPathChars()) >= 0 || value[2..].IndexOfAny(new[] { ':', '*', '?', '"', '<', '>', '|' }) >= 0) return null;
        try
        {
            var full = Path.GetFullPath(value.Replace('/', '\\'));
            if (full.Length < 3 || full[1] != ':' || full[2] != '\\') return null;
            return new(ChatLinkKind.DirectoryOrFile, full);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

    static readonly HashSet<string> ViewableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".csv", ".json", ".log", ".yaml", ".yml", ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".pdf"
    };

    internal static void Open(ChatLinkTarget target)
    {
        // Revalidate at the point of use; callers cannot bypass the policy with a crafted target.
        var checkedTarget = Classify(target.Destination);
        if (checkedTarget == null || checkedTarget.Kind != target.Kind) return;
        try
        {
            if (target.Kind == ChatLinkKind.Web)
            {
                Process.Start(new ProcessStartInfo(checkedTarget.Destination) { UseShellExecute = true });
                return;
            }
            var path = checkedTarget.Destination;
            if (Directory.Exists(path))
            {
                var explorer = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
                explorer.ArgumentList.Add(path);
                Process.Start(explorer);
            }
            else if (File.Exists(path))
            {
                if (ViewableExtensions.Contains(Path.GetExtension(path)))
                    Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                else
                {
                    var explorer = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
                    explorer.ArgumentList.Add(Path.GetDirectoryName(path)!);
                    Process.Start(explorer);
                }
            }
            else MessageBox.Show("Файл или каталог не найден.\n" + path, "Orfen", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            MessageBox.Show("Не удалось открыть ссылку.\n" + ex.Message, "Orfen", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
