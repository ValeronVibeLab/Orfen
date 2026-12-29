using System.Windows;

namespace Orfen;

public static class UiLayout
{
    public static class Chat
    {
        public const double Small=4, Gap=8, Inset=12, BlockGap=16, LargeGap=24, LineHeight=17.4;
        // The WPF document text view reserves this inset around embedded blocks.
        public const double DocumentContentInset=5;
        public static Thickness CardPadding=>new(Inset);
        public static CornerRadius BlockCorners=>new(4);
    }
    public const double MainInset=12, ColumnGrip=8, SectionGap=8, ActionGap=8;
    public const double ModelSwitchWidth=40, ModelSwitchHeight=22, ModelSwitchThumb=16, ModelSwitchTravel=18;
    public const double ChatRailWidth=204, RailHandle=24, ModelPowerWidth=136, SendWidth=152;
    public static GridLength ModelPowerColumn=>new(ModelPowerWidth);
    public const double PromptLineHeight=64, ConversationSide=38, StatusWidth=216;
    public const double OperationRowHeight=48, TaskSummaryHeight=72;
    public const double MinLeft=560, MinRight=544, SplitThreshold=MinLeft+ColumnGrip+MinRight;
    public const double MainMinWidth=MinLeft+ColumnGrip+MinRight+2*MainInset;
    public const double RailThreshold=744, CopyThreshold=800;
    public const double HeaderHeight=42, CloseWidth=36, CloseHeight=28;
    public const double MonitoringWindowWidth=960, MonitoringWindowHeight=720;
    public const double MonitoringMinWidth=760, MonitoringMinHeight=560;
    public const double AuxiliaryInset=16, AuxiliarySectionGap=MainInset;
    public const double MetricValueWidth=112, MetricProgressHeight=6;
    public static Thickness HorizontalInset => new(SectionGap,0,0,0);
    public static Thickness AuxiliaryContentPadding => new(AuxiliaryInset);
    public static Thickness AuxiliaryPanelPadding => new(AuxiliarySectionGap);
    public static Thickness AuxiliarySectionSpacing => new(0,0,0,AuxiliarySectionGap);
    public static Thickness AuxiliarySectionTopSpacing => new(0,AuxiliarySectionGap,0,0);
    public static CornerRadius ButtonCorners => new(ButtonCornerRadius);
    public static CornerRadius ToggleCorners => new(ToggleCornerRadius);
    public static CornerRadius ContentPanelCorners => new(7);
    public static CornerRadius InformationCardCorners => new(12);
    public static GridLength HeaderRow => new(HeaderHeight);
    public static Thickness HeaderPadding => new(16,0,8,0);
    public static Thickness FooterPadding => new(16,10,16,10);
    public static Thickness FieldMargin => new(4,0,4,8);
    public const double StopActionWidth=176, StopActionHeight=34;
    public const double ButtonHeight=32, CompactButtonHeight=24, ToggleHeight=30, ComboBoxHeight=32, DotSize=9;
    public const double StandardButtonMinWidth=76, ButtonCornerRadius=5, ToggleCornerRadius=15, PanelInset=10, ScrollBarWidth=9;
    public const double ProgressHeight=8, GraphInset=10, GraphMinHeight=200, GraphLineThickness=2;
    public const double ChartCompactHeight=140, ChartDetailHeight=180, ChartAxisWidth=48,
        ChartAxisHeight=24, ChartLegendHeight=20, ChartMarkerSize=5, ChartGridThickness=1,
        ChartLegendGap=10, ChartSwatchWidth=10;
    // Use the owner monitor's work area in device-independent units.
    internal static void FitContent(Window window, FrameworkElement body)
    {
        if(!window.IsLoaded || window.WindowState!=WindowState.Normal)return;
        window.UpdateLayout();
        double extra=body switch
        {
            System.Windows.Controls.ScrollViewer view=>view.ScrollableHeight,
            System.Windows.Controls.TextBox box=>box.ExtentHeight-box.ViewportHeight,
            _=>0
        };
        if(extra<=1)return;
        var (_,height)=WindowPlacementSettings.GetOwnerMonitorWorkSizeDip(window.Owner??window);
        double target=Math.Min(Math.Floor(height*0.96),window.ActualHeight+Math.Ceiling(extra)+4);
        if(target<=window.ActualHeight)return;
        window.Height=target;
        WindowPlacementSettings.FitWindowToMonitor(window,0.96,0.96);
        var screen=System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(window).Handle);
        var dpi=System.Windows.Media.VisualTreeHelper.GetDpi(window);
        window.Top=Math.Max(screen.WorkingArea.Top/dpi.DpiScaleY,
            Math.Min(window.Top,screen.WorkingArea.Bottom/dpi.DpiScaleY-target));
    }
    public static Thickness PanelPadding => new(PanelInset);
    public static Thickness ButtonPadding => new(12,3,12,3);
    public static Thickness TogglePadding => new(11,0,11,0);
    public static Thickness ToggleSegmentPadding => new(4,0,4,0);
    public static Thickness UtilityButtonPadding => new(11,3,11,3);
    public static Thickness LeadingButtonMargin => new(4,0,0,0);
    public static Thickness LaboratoryActionMargin => new(0,0,6,6);
    public static Thickness StandardBorderThickness => new(1);
    public static Thickness InputBorderThickness => new(2);
    public static CornerRadius InputCornerRadius => new(2);
    public const double HeaderActionWidth=34;
    public static Thickness SectionGapMargin => new(0,0,0,SectionGap);
    public static Thickness SectionTopMargin => new(0,SectionGap,0,0);
    public static Thickness TrailingActionGap => new(0,0,ActionGap,0);
    public static Thickness HorizontalActionGap => new(ActionGap,0,0,0);
    public static Thickness ActionMargin => new(0,0,ActionGap,ActionGap);
    public static Thickness ControlMargin => new(4);
    public static Thickness DotGap => new(0,0,8,0);
    public static Thickness DialogPadding => new(16,12,16,12);
}
