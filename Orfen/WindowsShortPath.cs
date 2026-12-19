using System.Runtime.InteropServices;
using System.Text;

namespace Orfen;

/// <summary>Resolves a Windows 8.3 alias when a packaged native runtime is under a deep folder.</summary>
internal static class WindowsShortPath
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern uint GetShortPathName(string longPath, StringBuilder shortPath, uint bufferLength);

    internal static string PreferShortPath(string path)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(path)) return path;

        var buffer = new StringBuilder(512);
        var length = GetShortPathName(path, buffer, (uint)buffer.Capacity);
        if (length == 0) return path;
        if (length >= buffer.Capacity)
        {
            buffer = new StringBuilder(checked((int)length + 1));
            length = GetShortPathName(path, buffer, (uint)buffer.Capacity);
            if (length == 0 || length >= buffer.Capacity) return path;
        }

        var candidate = buffer.ToString();
        return candidate.Length < path.Length ? candidate : path;
    }
}
