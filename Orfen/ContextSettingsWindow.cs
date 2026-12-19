using System.Windows;
using Button=System.Windows.Controls.Button;
using CheckBox=System.Windows.Controls.CheckBox;
using StackPanel=System.Windows.Controls.StackPanel;
using TextBlock=System.Windows.Controls.TextBlock;
using ScrollViewer=System.Windows.Controls.ScrollViewer;
using DockPanel=System.Windows.Controls.DockPanel;
using TextBox=System.Windows.Controls.TextBox;

namespace Orfen;

internal sealed class ContextSettingsWindow : Window
{
    internal string? SelectedAction {get;private set;}
    internal bool InspectorEnabled=>inspector.IsChecked==true;
    internal AgentModuleSettings Modules {get;private set;}
    readonly CheckBox inspector=new(){Content="Context Inspector",Margin=new Thickness(0,5,0,4)};
    public ContextSettingsWindow(bool inspect,AgentModuleSettings? modules=null)
    {
        modules??=new();
        Modules=new(){MemoryRead=modules.MemoryRead,MemoryWrite=modules.MemoryWrite,CommentActions=modules.CommentActions,InitialAnalysis=modules.InitialAnalysis,PeriodicAnalysis=modules.PeriodicAnalysis,AnalysisInterval=modules.AnalysisInterval,TaskObservation=modules.TaskObservation,ToolRecovery=modules.ToolRecovery,EvidenceObservation=modules.EvidenceObservation};
        Title=AppText.Pick("Контекст и диагностика","Context and diagnostics");Width=520;Height=680;MinWidth=400;MinHeight=400;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var root=new DockPanel{Margin=UiLayout.DialogPadding};Content=root;
        var footer=new StackPanel{Orientation=System.Windows.Controls.Orientation.Horizontal,HorizontalAlignment=System.Windows.HorizontalAlignment.Right};
        DockPanel.SetDock(footer,System.Windows.Controls.Dock.Bottom);root.Children.Add(footer);
        var cancel=new Button{Content=AppText.Pick("Отмена","Cancel"),Width=104,Margin=new Thickness(4)};cancel.Click+=(_,_)=>Close();footer.Children.Add(cancel);
        var save=new Button{Content=AppText.Pick("Готово","Done"),Width=104,Margin=new Thickness(4)};save.Click+=(_,_)=>{SelectedAction="save";DialogResult=true;};footer.Children.Add(save);
        var tabs=new System.Windows.Controls.TabControl{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenTabControlStyle")};
        var pages=new System.Windows.Controls.Grid();
        StackPanel Page(string title,double width)
        {
            var page=new StackPanel{Margin=UiLayout.PanelPadding};
            var scroll=new ScrollViewer{Content=page,VerticalScrollBarVisibility=System.Windows.Controls.ScrollBarVisibility.Auto};
            tabs.Items.Add(new System.Windows.Controls.TabItem{Header=title,Width=width,Height=32,Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenTabItemStyle")});
            pages.Children.Add(scroll);
            scroll.Visibility=pages.Children.Count==1?Visibility.Visible:Visibility.Collapsed;
            return page;
        }
        DockPanel.SetDock(tabs,System.Windows.Controls.Dock.Top);root.Children.Add(tabs);root.Children.Add(pages);
        tabs.SelectionChanged+=(_,e)=>{
            if(e.OriginalSource!=tabs)return;
            for(int i=0;i<pages.Children.Count;i++)pages.Children[i].Visibility=i==tabs.SelectedIndex?Visibility.Visible:Visibility.Collapsed;
        };
        var body=Page(AppText.Pick("Память","Memory"),104);
        SourceInitialized+=(_,_)=>WindowPlacementSettings.FitWindowToMonitor(this,0.96,0.96);
        void Heading(string text)=>body.Children.Add(new TextBlock{Style=OrfenAuxiliaryTheme.ResourceStyle("OrfenSectionTitleStyle"),Text=text,FontSize=UiTypography.SectionTitle,FontWeight=UiTypography.Emphasis,Foreground=OrfenPalette.Get("AccentBrush"),Margin=new Thickness(0,10,0,5)});
        void Description(string text)=>body.Children.Add(new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8),Foreground=OrfenPalette.Get("TextBrushBEBEBE")});
        void Action(string title,string key)
        {
            var button=new Button{Content=title,HorizontalAlignment=System.Windows.HorizontalAlignment.Stretch,Margin=new Thickness(0,3,0,3)};
            button.Click+=(_,_)=>{SelectedAction=key;DialogResult=true;};body.Children.Add(button);
        }
        Heading(AppText.Pick("Режим работы","Mode"));Description(AppText.Pick("Модульный агент · Full History. Первоначальный и периодический анализ настраиваются отдельно.","Modular agent · Full History. Initial and periodic analysis can be configured separately."));
        Heading(AppText.Pick("Модули агента","Agent modules"));
        CheckBox Option(string label,bool value,Action<bool> change)
        {
            var box=new CheckBox{Content=label,IsChecked=value,Margin=new Thickness(0,4,0,4)};
            box.Checked+=(_,_)=>change(true);box.Unchecked+=(_,_)=>change(false);
            body.Children.Add(box);return box;
        }
        Option(AppText.Pick("Чтение памяти","Read memory"),Modules.MemoryRead,v=>Modules.MemoryRead=v);
        body.Children.Add(new TextBlock{Text=AppText.Pick("Запись в память","Memory writing")});
        var writeMode=new System.Windows.Controls.ComboBox{Margin=new Thickness(0,3,0,5)};
        foreach(var label in new[]{AppText.Pick("Выключена","Off"),AppText.Pick("По запросу пользователя","On user request"),AppText.Pick("Автоматическая","Automatic")})writeMode.Items.Add(label);
        writeMode.SelectedIndex=(int)Modules.MemoryWrite;
        writeMode.SelectionChanged+=(_,_)=>Modules.MemoryWrite=(MemoryWriteMode)writeMode.SelectedIndex;
        body.Children.Add(writeMode);
        Description(AppText.Pick("Для разрешения записи в текущей задаче начни сообщение с /remember.","To authorize writing for this task, start the message with /remember."));
        Option(AppText.Pick("Комментирование действий","Comment on actions"),Modules.CommentActions,v=>Modules.CommentActions=v);
        body=Page(AppText.Pick("Анализ","Analysis"),100);
        Option(AppText.Pick("Первоначальный анализ","Initial analysis"),Modules.InitialAnalysis,v=>Modules.InitialAnalysis=v);
        var periodic=Option(AppText.Pick("Периодический анализ","Periodic analysis"),Modules.PeriodicAnalysis,v=>Modules.PeriodicAnalysis=v);
        var interval=new TextBox{Text=Modules.AnalysisInterval.ToString(),IsEnabled=Modules.PeriodicAnalysis,Margin=new Thickness(0,3,0,5)};
        body.Children.Add(new TextBlock{Text=AppText.Pick("Интервал групп вызовов","Interval in tool groups")});body.Children.Add(interval);
        periodic.Checked+=(_,_)=>interval.IsEnabled=true;periodic.Unchecked+=(_,_)=>interval.IsEnabled=false;
        interval.TextChanged+=(_,_)=>{if(int.TryParse(interval.Text,out int n)&&n>=1&&n<=1000)Modules.AnalysisInterval=n;};
        Option(AppText.Pick("Наблюдение выполнения задачи","Task observation"),Modules.TaskObservation,v=>Modules.TaskObservation=v);
        Option(AppText.Pick("Восстановление обрыва генерации","Recover interrupted generation"),Modules.ToolRecovery,v=>Modules.ToolRecovery=v);
        Option(AppText.Pick("Сбор подтверждённых фактов","Collect verified facts"),Modules.EvidenceObservation,v=>Modules.EvidenceObservation=v);
        body=Page(AppText.Pick("Диагностика","Diagnostics"),132);
        Heading(AppText.Pick("Диагностика","Diagnostics"));inspector.IsChecked=inspect;body.Children.Add(inspector);
        Description(AppText.Pick("Сохраняет запросы и ответы модели в диагностическом архиве.","Saves model requests and responses in the diagnostic archive."));
        Action(AppText.Pick("Очистить снимки","Clear snapshots"),"clear");
        body=Page(AppText.Pick("Лимиты","Limits"),100);
        Heading(AppText.Pick("Общие параметры","General settings"));Action(AppText.Pick("Лимиты агента","Agent limits"),"limits");Action(AppText.Pick("Обновить паспорт окружения","Refresh environment information"),"environment");
        tabs.SelectedIndex=0;
        tabs.SizeChanged+=(_,_)=>{
            for(int i=0;i<4;i++)((System.Windows.Controls.TabItem)tabs.Items[i]).Width=tabs.ActualWidth<448?(i==2?110:80):i==2?132:100;
        };
        OrfenAuxiliaryTheme.Apply(this,true);
    }
}

