using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

namespace Orfen;

public sealed class WindowPlacementSettings
{
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool Maximized { get; set; }
    public double MainSplitRatio {get;set;}=0.75;
    public double JournalSplitRatio {get;set;}=0.57;
    public bool SidebarVisible {get;set;}=true;
    public double SidebarWidth {get;set;}=204;
    readonly string? auxiliaryKey;
    public WindowPlacementSettings(){}
    WindowPlacementSettings(string key)=>auxiliaryKey=key;

    string PathName => Path.Combine(
        OrfenData.ProfileRoot, auxiliaryKey==null?"window-settings.json":$"window-{auxiliaryKey}.json");

    public static WindowPlacementSettings Load()
    {
        try { return JsonSerializer.Deserialize<WindowPlacementSettings>(File.ReadAllText(new WindowPlacementSettings().PathName)) ?? new(); }
        catch { return new(); }
    }

    public static void AttachAuxiliary(Window window,string key)
    {
        if(string.IsNullOrWhiteSpace(key)||key.Any(c=>!char.IsLetterOrDigit(c)&&c!='-'))throw new ArgumentException("Invalid window key.",nameof(key));
        var settings=new WindowPlacementSettings(key);
        try
        {
            var saved=JsonSerializer.Deserialize<WindowPlacementSettings>(File.ReadAllText(settings.PathName));
            if(saved!=null){settings.Left=saved.Left;settings.Top=saved.Top;settings.Width=saved.Width;settings.Height=saved.Height;settings.Maximized=saved.Maximized;}
        }
        catch(IOException){}catch(JsonException){}
        settings.Apply(window);
        window.Closing+=(_,_)=>{try{settings.Save(window);}catch(Exception error){LaboratoryDiagnostics.Log($"window placement save failed: {error.GetType().Name}");}};
    }

    public static void RegisterAuxiliaryCentering()
    {
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((sender, _) =>
            {
                if (sender is not Window window || System.Windows.Application.Current?.MainWindow is not { IsLoaded: true } main ||
                    ReferenceEquals(window, main) || window.WindowState != WindowState.Normal) return;
                var mainHandle = new WindowInteropHelper(main).Handle;
                var handle = new WindowInteropHelper(window).Handle;
                if (mainHandle == 0 || handle == 0 || !GetWindowRect(mainHandle, out var owner) ||
                    !GetWindowRect(handle, out var bounds)) return;
                var x = owner.Left + ((owner.Right - owner.Left) - (bounds.Right - bounds.Left)) / 2;
                var y = owner.Top + ((owner.Bottom - owner.Top) - (bounds.Bottom - bounds.Top)) / 2;
                SetWindowPos(handle, 0, x, y, 0, 0, 0x0015); // No size, Z-order or activation changes.
            }));
    }

    [DllImport("user32.dll")] static extern bool GetWindowRect(nint hwnd, out RECT rect);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);

    public void Apply(Window window)
    {
        var (workWidth, workHeight) = GetMonitorWorkSizeDip(window, HasValidSavedRect(window) ? (Left + Width / 2, Top + Height / 2) : null);
        ClampMinSize(window, workWidth, workHeight);

        if (auxiliaryKey != null)
        {
            if (HasValidSavedRect(window))
            {
                window.Width = Math.Max(window.MinWidth, Math.Min(Width, Math.Floor(workWidth)));
                window.Height = Math.Max(window.MinHeight, Math.Min(Height, Math.Floor(workHeight)));
            }
            else FitWindowSize(window, workWidth, workHeight, 0.92, 0.92);
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            return;
        }

        if (!HasValidSavedRect(window) || !IsVisibleOnVirtualScreen())
        {
            FitWindowSize(window, workWidth, workHeight, 0.92, 0.92);
            if (Maximized) window.Loaded += RestoreMaximized;
            return;
        }

        var virtualLeft = SystemParameters.VirtualScreenLeft;
        var virtualTop = SystemParameters.VirtualScreenTop;
        var virtualRight = virtualLeft + SystemParameters.VirtualScreenWidth;
        var virtualBottom = virtualTop + SystemParameters.VirtualScreenHeight;

        var clampedWidth = Math.Max(window.MinWidth, Math.Min(Width, Math.Floor(workWidth)));
        var clampedHeight = Math.Max(window.MinHeight, Math.Min(Height, Math.Floor(workHeight)));

        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Width = clampedWidth;
        window.Height = clampedHeight;
        window.Left = Math.Max(virtualLeft, Math.Min(Left, virtualRight - Math.Min(clampedWidth, 120)));
        window.Top = Math.Max(virtualTop, Math.Min(Top, virtualBottom - 60));
        if (Maximized) window.Loaded += RestoreMaximized;
    }

    bool HasValidSavedRect(Window window) =>
        double.IsFinite(Left) && double.IsFinite(Top) &&
        double.IsFinite(Width) && double.IsFinite(Height) &&
        Width >= Math.Max(100, Math.Min(window.MinWidth, 400)) &&
        Height >= Math.Max(60, Math.Min(window.MinHeight, 300));

    bool IsVisibleOnVirtualScreen()
    {
        var virtualLeft = SystemParameters.VirtualScreenLeft;
        var virtualTop = SystemParameters.VirtualScreenTop;
        var virtualRight = virtualLeft + SystemParameters.VirtualScreenWidth;
        var virtualBottom = virtualTop + SystemParameters.VirtualScreenHeight;
        const double visibleEdge = 80;
        return Left + Width >= virtualLeft + visibleEdge &&
               Left <= virtualRight - visibleEdge &&
               Top + visibleEdge >= virtualTop &&
               Top <= virtualBottom - visibleEdge;
    }

    static void RestoreMaximized(object sender, RoutedEventArgs e)
    {
        if (sender is Window window)
        {
            window.Loaded -= RestoreMaximized;
            window.WindowState = WindowState.Maximized;
        }
    }

    public void Save(Window window,bool? maximizedOverride=null)
    {
        var bounds = window.WindowState == WindowState.Normal
            ? new Rect(window.Left, window.Top, window.ActualWidth, window.ActualHeight)
            : window.RestoreBounds;
        if (bounds.Width > 0 && bounds.Height > 0 &&
            double.IsFinite(bounds.Left) && double.IsFinite(bounds.Top) &&
            double.IsFinite(bounds.Width) && double.IsFinite(bounds.Height))
        {
            Left = bounds.Left;
            Top = bounds.Top;
            Width = bounds.Width;
            Height = bounds.Height;
        }
        Maximized = maximizedOverride??window.WindowState == WindowState.Maximized;
        var folder = Path.GetDirectoryName(PathName)!;
        Directory.CreateDirectory(folder);
        var temporary = PathName + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temporary, PathName, true);
    }

    public static void FitWindowToMonitor(Window window, double maxWidthRatio = 0.90, double maxHeightRatio = 0.90)
    {
        var reference = window.Owner is { IsLoaded: true } ? window.Owner : window;
        var (workWidth, workHeight) = GetMonitorWorkSizeDip(reference, null);
        var prevWidth = window.Width;
        var prevHeight = window.Height;
        ClampMinSize(window, workWidth, workHeight);
        FitWindowSize(window, workWidth, workHeight, maxWidthRatio, maxHeightRatio);

        if (window.WindowStartupLocation == WindowStartupLocation.CenterOwner &&
            window.Owner is { IsLoaded: true } owner &&
            (Math.Abs(window.Width - prevWidth) > 0.5 || Math.Abs(window.Height - prevHeight) > 0.5) &&
            new WindowInteropHelper(window).Handle != 0)
        {
            var ownerLeft = owner.WindowState == WindowState.Maximized ? owner.RestoreBounds.Left : owner.Left;
            var ownerTop = owner.WindowState == WindowState.Maximized ? owner.RestoreBounds.Top : owner.Top;
            var ownerWidth = owner.ActualWidth > 0 ? owner.ActualWidth : owner.Width;
            var ownerHeight = owner.ActualHeight > 0 ? owner.ActualHeight : owner.Height;
            if (owner.WindowState == WindowState.Maximized)
            {
                ownerLeft = owner.Left;
                ownerTop = owner.Top;
            }
            window.Left = ownerLeft + (ownerWidth - window.Width) / 2.0;
            window.Top = ownerTop + (ownerHeight - window.Height) / 2.0;
        }
    }

    public static (double Width, double Height) GetOwnerMonitorWorkSizeDip(Window? owner)
    {
        return GetMonitorWorkSizeDip(owner is { IsLoaded: true } ? owner : null, null);
    }

    public static void AttachChromeMaximizeHook(Window window)
    {
        if (new WindowInteropHelper(window).Handle != 0)
        {
            InstallHook(window);
            return;
        }

        void OnSourceInitialized(object? s, EventArgs e)
        {
            window.SourceInitialized -= OnSourceInitialized;
            InstallHook(window);
        }

        window.SourceInitialized += OnSourceInitialized;
    }

    static void InstallHook(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == 0) return;
        HwndSource.FromHwnd(handle)?.AddHook((nint hwnd, int msg, nint wParam, nint lParam, ref bool handled) =>
        {
            if (msg == WM_GETMINMAXINFO)
            {
                WmGetMinMaxInfo(window, hwnd, lParam);
                handled = true;
            }
            return 0;
        });
    }

    static void ClampMinSize(Window window, double workWidth, double workHeight)
    {
        var maxAllowedWidth = Math.Max(320, Math.Floor(workWidth - 16));
        var maxAllowedHeight = Math.Max(220, Math.Floor(workHeight - 16));
        if (window.MinWidth > maxAllowedWidth) window.MinWidth = maxAllowedWidth;
        if (window.MinHeight > maxAllowedHeight) window.MinHeight = maxAllowedHeight;
    }

    static void FitWindowSize(Window window, double workWidth, double workHeight, double maxWidthRatio, double maxHeightRatio)
    {
        if (double.IsFinite(window.Width))
        {
            var limitW = Math.Floor(workWidth * maxWidthRatio);
            window.Width = Math.Max(window.MinWidth, Math.Min(window.Width, limitW));
        }
        if (double.IsFinite(window.Height))
        {
            var limitH = Math.Floor(workHeight * maxHeightRatio);
            window.Height = Math.Max(window.MinHeight, Math.Min(window.Height, limitH));
        }
    }

    static (double Width, double Height) GetMonitorWorkSizeDip(Window? referenceWindow, (double X, double Y)? dipCenter)
    {
        nint monitor = 0;
        if (referenceWindow != null)
        {
            var hwnd = new WindowInteropHelper(referenceWindow).Handle;
            if (hwnd != 0) monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        }

        if (monitor == 0)
        {
            var point = dipCenter.HasValue
                ? ApproximatePhysicalPoint(dipCenter.Value.X, dipCenter.Value.Y)
                : new POINT { X = Forms.Cursor.Position.X, Y = Forms.Cursor.Position.Y };
            monitor = MonitorFromPoint(point, MONITOR_DEFAULTTONEAREST);
        }

        if (monitor != 0)
        {
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(monitor, ref info))
            {
                var (dpiX, dpiY) = GetMonitorDpi(monitor);
                var w = Math.Max(320, (info.rcWork.Right - info.rcWork.Left) / (dpiX / 96.0));
                var h = Math.Max(240, (info.rcWork.Bottom - info.rcWork.Top) / (dpiY / 96.0));
                return (w, h);
            }
        }

        return (Math.Max(320, SystemParameters.WorkArea.Width), Math.Max(240, SystemParameters.WorkArea.Height));
    }

    static POINT ApproximatePhysicalPoint(double dipX, double dipY)
    {
        var primary = Forms.Screen.PrimaryScreen;
        var scale = 1.0;
        if (primary != null)
        {
            var pt = new POINT { X = primary.Bounds.Left + 1, Y = primary.Bounds.Top + 1 };
            var mon = MonitorFromPoint(pt, MONITOR_DEFAULTTONEAREST);
            if (mon != 0) scale = GetMonitorDpi(mon).DpiX / 96.0;
        }
        return new POINT { X = (int)Math.Round(dipX * scale), Y = (int)Math.Round(dipY * scale) };
    }

    static (uint DpiX, uint DpiY) GetMonitorDpi(nint monitor)
    {
        try
        {
            if (GetDpiForMonitor(monitor, MDT_EFFECTIVE_DPI, out var x, out var y) == 0 && x > 0 && y > 0)
                return (x, y);
        }
        catch { }
        return (96, 96);
    }

    static void WmGetMinMaxInfo(Window window, nint hwnd, nint lParam)
    {
        var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
        var monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        if (monitor != 0)
        {
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(monitor, ref info))
            {
                mmi.ptMaxPosition.X = Math.Abs(info.rcWork.Left - info.rcMonitor.Left);
                mmi.ptMaxPosition.Y = Math.Abs(info.rcWork.Top - info.rcMonitor.Top);
                mmi.ptMaxSize.X = Math.Abs(info.rcWork.Right - info.rcWork.Left);
                mmi.ptMaxSize.Y = Math.Abs(info.rcWork.Bottom - info.rcWork.Top);
            }
        }

        double dpiScale = 1.0;
        try
        {
            var dpi = GetDpiForWindow(hwnd);
            if (dpi > 0) dpiScale = dpi / 96.0;
        }
        catch { }

        if (double.IsFinite(window.MinWidth) && window.MinWidth > 0)
            mmi.ptMinTrackSize.X = Math.Max(mmi.ptMinTrackSize.X, (int)Math.Ceiling(window.MinWidth * dpiScale));
        if (double.IsFinite(window.MinHeight) && window.MinHeight > 0)
            mmi.ptMinTrackSize.Y = Math.Max(mmi.ptMinTrackSize.Y, (int)Math.Ceiling(window.MinHeight * dpiScale));

        Marshal.StructureToPtr(mmi, lParam, true);
    }

    const int WM_GETMINMAXINFO = 0x0024;
    const uint MONITOR_DEFAULTTONEAREST = 2;
    const int MDT_EFFECTIVE_DPI = 0;

    [StructLayout(LayoutKind.Sequential)]
    struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left; public int Top; public int Right; public int Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    struct MINMAXINFO
    {
        public POINT ptReserved;
        public POINT ptMaxSize;
        public POINT ptMaxPosition;
        public POINT ptMinTrackSize;
        public POINT ptMaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")] static extern nint MonitorFromWindow(nint hwnd, uint dwFlags);
    [DllImport("user32.dll")] static extern nint MonitorFromPoint(POINT pt, uint dwFlags);
    [DllImport("user32.dll", CharSet = CharSet.Auto)] static extern bool GetMonitorInfo(nint hMonitor, ref MONITORINFO lpmi);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(nint hmonitor, int dpiType, out uint dpiX, out uint dpiY);
}
