using System.Windows;
using Brush = System.Windows.Media.Brush;

namespace Orfen;

internal static class OrfenPalette
{
    internal static Brush Get(string key) =>
        (Brush)(System.Windows.Application.Current?.FindResource(key)
            ?? throw new InvalidOperationException("Orfen application resources are unavailable."));
}


