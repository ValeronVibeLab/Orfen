namespace Orfen;

/// <summary>Build-time feature gate for the shareable Orfen Core edition.</summary>
internal static class CoreEdition
{
#if ORFEN_CORE
    public static readonly bool IsEnabled = true;
#else
    public static readonly bool IsEnabled = false;
#endif
}
