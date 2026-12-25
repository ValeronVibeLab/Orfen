using System.Windows;
using System.Windows.Media;
using Brush=System.Windows.Media.Brush;
using System.Windows.Shell;
using Button=System.Windows.Controls.Button;
using Grid=System.Windows.Controls.Grid;
using Border=System.Windows.Controls.Border;
using TextBlock=System.Windows.Controls.TextBlock;

namespace Orfen;

internal static class OrfenAuxiliaryTheme
{
    internal static ResourceDictionary CreateInputResources()=>new()
    {
        [typeof(System.Windows.Controls.ComboBox)]=ResourceStyle("OrfenComboBoxStyle"),
        [typeof(System.Windows.Controls.ComboBoxItem)]=ResourceStyle("OrfenComboBoxItemStyle"),
        [typeof(System.Windows.Controls.TextBox)]=ResourceStyle("OrfenTextBoxStyle")
    };
    internal static Style ResourceStyle(string key)=>(Style)System.Windows.Application.Current.FindResource(key);
    internal static Brush Color(string value)=>(Brush)new BrushConverter().ConvertFromString(value)!;
    internal static UIElement DetachHostedBody(Window window)
    {
        if(window.Content is Border {Child:Grid layout}&&layout.RowDefinitions.Count>1)
        {
            var body=layout.Children.Cast<UIElement>().FirstOrDefault(x=>Grid.GetRow(x)==1);
            if(body!=null){layout.Children.Remove(body);window.Content=null;return body;}
        }
        if(window.Content is not UIElement content)throw new InvalidOperationException("Window content is unavailable.");
        window.Content=null;return content;
    }
    internal static void ApplySettingsResources(FrameworkElement element)
    {
        var resources=new ResourceDictionary();
        resources.MergedDictionaries.Add(CreateInputResources());
        resources[typeof(Button)]=ResourceStyle("OrfenAuxButtonStyle");
        resources[typeof(System.Windows.Controls.CheckBox)]=ResourceStyle("OrfenSettingsOptionCheckStyle");
        resources[typeof(System.Windows.Controls.TextBox)]=ResourceStyle("OrfenSettingsTextBoxStyle");
        element.Resources.MergedDictionaries.Add(resources);
    }
    internal static void Apply(Window window,bool resizable=false,bool settingsAppearance=false)
    {
        if(window.Content is not UIElement content)return;
        window.Content=null;
        window.WindowStyle=WindowStyle.None;
        window.ResizeMode=resizable?ResizeMode.CanResize:ResizeMode.NoResize;
        window.ShowInTaskbar=false;
        window.Background=OrfenPalette.Get("AuxiliaryBackground");window.Foreground=OrfenPalette.Get("AuxiliaryText");
        var resources=new ResourceDictionary();
        resources.MergedDictionaries.Add(window.Resources);
        resources.MergedDictionaries.Add(CreateInputResources());
        resources[typeof(System.Windows.Controls.Button)]=ResourceStyle("OrfenAuxButtonStyle");
        resources[typeof(System.Windows.Controls.CheckBox)]=ResourceStyle(settingsAppearance?"OrfenSettingsOptionCheckStyle":"OrfenOptionCheckStyle");
        if(settingsAppearance)
            resources[typeof(System.Windows.Controls.TextBox)]=ResourceStyle("OrfenSettingsTextBoxStyle");
        window.Resources=resources;
        if(System.Windows.Application.Current.TryFindResource("OrfenFont") is System.Windows.Media.FontFamily font)window.FontFamily=font;
        WindowChrome.SetWindowChrome(window,new WindowChrome{CaptionHeight=0,ResizeBorderThickness=resizable?new Thickness(6):new Thickness(0),GlassFrameThickness=new Thickness(0),UseAeroCaptionButtons=false});
        var frame=new Border{Style=ResourceStyle(settingsAppearance?"OrfenSettingsWindowFrameStyle":"OrfenWindowFrameStyle"),Background=window.Background};
        var layout=new Grid();layout.RowDefinitions.Add(new(){Height=GridLength.Auto,MinHeight=UiLayout.HeaderHeight});layout.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});frame.Child=layout;
        var header=new Grid{Background=OrfenPalette.Get("AuxiliaryHeader")};header.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});header.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        var title=new TextBlock{Style=ResourceStyle("OrfenAuxTitleStyle"),TextWrapping=TextWrapping.Wrap,
            Foreground=OrfenPalette.Get("AuxiliaryTitle"),Margin=new Thickness(UiLayout.HeaderPadding.Left,0,0,0)};
        if(settingsAppearance)
        {
            title.Inlines.Add(new System.Windows.Documents.Run("Orfen"){Foreground=OrfenPalette.Get("AuxiliaryTitle")});
            title.Inlines.Add(new System.Windows.Documents.Run("  ·  "){Foreground=OrfenPalette.Get("TextBrushBEBEBE")});
            title.Inlines.Add(new System.Windows.Documents.Run(window.Title.Replace("Orfen — ","")){Foreground=OrfenPalette.Get("TextBrushFFFFFF")});
        }
        else title.Text="Orfen  ·  "+window.Title.Replace("Orfen — ","");
        header.Children.Add(title);
        header.MouseLeftButtonDown+=(_,e)=>{if(e.ButtonState!=System.Windows.Input.MouseButtonState.Pressed)return;if(e.ClickCount==2&&resizable)window.WindowState=window.WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;else window.DragMove();};
        var close=new Button{Style=ResourceStyle("OrfenCloseButtonStyle"),Content="×",Width=UiLayout.CloseWidth,MinWidth=UiLayout.CloseWidth,Height=UiLayout.CloseHeight,Margin=new Thickness(0,0,10,0),VerticalAlignment=VerticalAlignment.Center};
        close.Click+=(_,_)=>window.Close();Grid.SetColumn(close,1);header.Children.Add(close);layout.Children.Add(header);
        Grid.SetRow(content,1);layout.Children.Add(content);window.Content=frame;
        window.PreviewKeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Escape){window.Close();e.Handled=true;}};
    }
}

