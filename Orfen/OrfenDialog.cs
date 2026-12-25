using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using FontFamily = System.Windows.Media.FontFamily;
using Image = System.Windows.Controls.Image;
using Orientation = System.Windows.Controls.Orientation;
using HorizontalAlignment = System.Windows.HorizontalAlignment;

namespace Orfen;

public enum OrfenDialogKind { Information, Warning, Error }

public static class OrfenDialog
{
    public static void Show(Window? owner,string title,string heading,string message,OrfenDialogKind kind=OrfenDialogKind.Information)
        =>ShowCore(owner,title,heading,message,AppText.Pick("Понятно","OK"),null,kind);

    public static bool Confirm(Window? owner,string title,string heading,string message,string? accept=null,string? cancel=null,OrfenDialogKind kind=OrfenDialogKind.Warning)
        =>ShowCore(owner,title,heading,message,accept??AppText.Pick("Продолжить","Continue"),cancel??AppText.Pick("Отмена","Cancel"),kind);

    static bool ShowCore(Window? owner,string title,string heading,string message,string accept,string? cancel,OrfenDialogKind kind)
    {
        var accent=kind switch{OrfenDialogKind.Error=>"StatusErrorBrush",OrfenDialogKind.Warning=>"StatusWarningBrush",_=>"NeutralHeadingBrush"};
        var (workWidth,workHeight)=WindowPlacementSettings.GetOwnerMonitorWorkSizeDip(owner);
        var dialog=new Window{Title=$"Orfen — {title}",Owner=owner,Width=Math.Min(cancel==null?510:620,Math.Floor(workWidth*0.90)),SizeToContent=SizeToContent.Height,MinHeight=Math.Min(205,Math.Floor(workHeight*0.65)),MaxHeight=Math.Floor(workHeight*0.94),ResizeMode=ResizeMode.NoResize,WindowStyle=WindowStyle.None,AllowsTransparency=true,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=System.Windows.Media.Brushes.Transparent,Foreground=OrfenPalette.Get("DialogWindowText"),ShowInTaskbar=false,FontFamily=System.Windows.Application.Current.TryFindResource("OrfenFont") as FontFamily??new FontFamily("Segoe UI")};
        var frame=new Border{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenWindowFrameStyle"),Background=OrfenPalette.Get("DialogBackground"),BorderBrush=OrfenPalette.Get("DialogBorder"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(9),ClipToBounds=true};
        var root=new Grid();root.RowDefinitions.Add(new RowDefinition{Height=UiLayout.HeaderRow});root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});frame.Child=root;
        var titleBar=new Border{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenTitleBarStyle"),Background=OrfenPalette.Get("DialogHeader"),BorderBrush=OrfenPalette.Get("DialogSeparator"),BorderThickness=new Thickness(0,0,0,1),Padding=new Thickness(13,0,8,0)};
        var titleGrid=new Grid();titleGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});titleGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});titleGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        var iconPath=Path.Combine(AppContext.BaseDirectory,"Assets","OrfenIcon.png");if(File.Exists(iconPath)){var icon=new Image{Source=new BitmapImage(new Uri(iconPath)),Width=22,Height=22,Stretch=Stretch.Uniform,Margin=new Thickness(0,0,9,0),VerticalAlignment=VerticalAlignment.Center};titleGrid.Children.Add(icon);}
        var caption=new TextBlock{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenWindowTitleStyle"),Text=$"Orfen — {title}",TextWrapping=TextWrapping.NoWrap,FontSize=UiTypography.SectionTitle,FontWeight=UiTypography.Strong,Foreground=OrfenPalette.Get("NeutralHeadingBrush"),VerticalAlignment=VerticalAlignment.Center};Grid.SetColumn(caption,1);titleGrid.Children.Add(caption);
        var close=MakeButton("×",32,OrfenPalette.Get("AuxiliaryText"),OrfenPalette.Get("DialogCloseBackground"));close.Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenCloseButtonStyle");close.Width=32;close.MinWidth=32;close.Height=28;close.Padding=new Thickness(0);close.Click+=(_,_)=>dialog.DialogResult=false;Grid.SetColumn(close,2);titleGrid.Children.Add(close);titleBar.Child=titleGrid;titleBar.MouseLeftButtonDown+=(_,e)=>{if(e.ButtonState==MouseButtonState.Pressed)dialog.DragMove();};root.Children.Add(titleBar);
        var messageText=new TextBlock{Text=message,FontSize=UiTypography.Label,Foreground=OrfenPalette.Get("DialogText"),TextWrapping=TextWrapping.Wrap,LineHeight=19};
        var messageScroll=new ScrollViewer{Content=messageText,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,MaxHeight=Math.Max(90,Math.Floor(workHeight*0.60))};
        var body=new StackPanel{Margin=UiLayout.DialogPadding};body.Children.Add(new TextBlock{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenSectionTitleStyle"),Text=heading,TextWrapping=TextWrapping.Wrap,FontSize=UiTypography.SectionTitle,FontWeight=UiTypography.Emphasis,Foreground=OrfenPalette.Get(accent),Margin=new Thickness(0,0,0,10)});body.Children.Add(messageScroll);Grid.SetRow(body,1);root.Children.Add(body);
        var footer=new Border{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenDialogFooterStyle"),Background=OrfenPalette.Get("DialogFooter"),BorderBrush=OrfenPalette.Get("DialogSeparator"),BorderThickness=new Thickness(0,1,0,0),Padding=UiLayout.FooterPadding};var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        if(cancel!=null){var cancelButton=MakeButton(cancel,112,OrfenPalette.Get("DialogCancelText"),OrfenPalette.Get("DialogCancelBackground"));cancelButton.Click+=(_,_)=>dialog.DialogResult=false;buttons.Children.Add(cancelButton);}
        var acceptButton=MakeButton(accept,cancel==null?104:176,OrfenPalette.Get("DialogAcceptText"),OrfenPalette.Get(kind==OrfenDialogKind.Error?"DialogErrorButton":kind==OrfenDialogKind.Warning?"DialogWarningButton":"SurfaceBrush1B1B23"));acceptButton.Margin=new Thickness(8,0,0,0);acceptButton.Click+=(_,_)=>dialog.DialogResult=true;buttons.Children.Add(acceptButton);footer.Child=buttons;Grid.SetRow(footer,2);root.Children.Add(footer);
        dialog.Content=frame;dialog.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){dialog.DialogResult=false;e.Handled=true;}};dialog.Loaded+=(_,_)=>buttons.Children[0].Focus();return dialog.ShowDialog()==true;
    }

    static Button MakeButton(string text,double minimum,Brush foreground,Brush background)
    {
        var button=new Button{Content=text,MinWidth=minimum,Height=UiLayout.ButtonHeight,Padding=UiLayout.ButtonPadding,Foreground=foreground,Background=background,BorderThickness=new Thickness(0),FontSize=UiTypography.Control,Cursor=System.Windows.Input.Cursors.Hand,Style=(Style)System.Windows.Application.Current.FindResource("OrfenButtonBaseStyle")};
        return button;
    }
}
