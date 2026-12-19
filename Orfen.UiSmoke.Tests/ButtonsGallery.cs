using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Data;
using Orfen;

internal static class ButtonsGallery
{
    [STAThread]
    internal static void Run()
    {
        if(!OrfenData.IsPortable)throw new InvalidOperationException("Isolated profile required");
        var app=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose}; foreach(var name in new[]{"Palette","Typography","Buttons","Toggles","Inputs","Navigation","Quantities","WindowFrames","CompositeComponents"}) app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/Orfen;component/Themes/"+name+".xaml",UriKind.Relative)}); app.Resources["OrfenFont"]=new FontFamily("pack://application:,,,/Orfen;component/Assets/Fonts/#Inter");
        app.Resources[typeof(ComboBoxItem)]=app.FindResource("OrfenComboBoxItemStyle");
        var panel=new WrapPanel{Margin=new Thickness(16)};
        Button Add(string label,string style)
        {
            var button=new Button{Content=label,Style=(Style)app.FindResource(style),Margin=new Thickness(6),ToolTip=label};
            System.Windows.Automation.AutomationProperties.SetName(button,label);
            panel.Children.Add(button);
            return button;
        }
        Add("Обычное действие / Normal action","OrfenButtonBaseStyle");
        Add("Основное действие / Primary action","PrimaryButton");
        Add("Опасное действие / Destructive action","WarningButton");
        Add("Компактная / Compact","QuietButton").Height=UiLayout.CompactButtonHeight;
        var icon=Add("⧉","QuietButton");icon.Width=36;icon.ToolTip="Значковое действие";
        System.Windows.Automation.AutomationProperties.SetName(icon,"Значковое действие");
        Add("×","QuietButton").Width=UiLayout.CloseWidth;
        Add("Отключена / Disabled","OrfenButtonBaseStyle").IsEnabled=false;
        Add("Длинная подпись для проверки переноса и доступной ширины","OrfenButtonBaseStyle");
        Add("▣  Иконка и текст","OrfenButtonBaseStyle");
        var styles=new List<string>{"PillModeToggleStyle","ModeToggleStyle","WorkspaceToggleStyle","FullAccessToggleStyle"};
        foreach(var style in styles)
        {
            foreach(bool enabled in new[]{false,true})
            {
                var toggle=new System.Windows.Controls.Primitives.ToggleButton{Content=style,Style=(Style)app.FindResource(style),IsChecked=enabled,Margin=new Thickness(6)};
                panel.Children.Add(toggle);
            }
        }
        panel.Children.Add(new CheckBox{Content="Флажок / Check",Style=(Style)app.FindResource("OrfenCheckBoxStyle"),Margin=new Thickness(6)});
        panel.Children.Add(new RadioButton{Content="Вариант / Radio",Style=(Style)app.FindResource("OrfenRadioButtonStyle"),Margin=new Thickness(6)});
        var status=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(6)};
        status.Children.Add(new System.Windows.Shapes.Ellipse{Style=(Style)app.FindResource("OrfenStatusDotStyle"),Fill=(Brush)app.FindResource("SuccessBrush")});
        status.Children.Add(new TextBlock{Text="  Status",Foreground=Brushes.LightGray});panel.Children.Add(status);
        var inputs=new StackPanel{Margin=new Thickness(16)};
        inputs.Children.Add(new TextBlock{Text="Inputs / Поля ввода",Foreground=Brushes.White});
        foreach(var item in new[]{("TextBox","Текст"),("Multiline","Первая строка"),("ReadOnly","Только чтение"),("Disabled","Недоступно")})
        {
            inputs.Children.Add(new TextBlock{Text=item.Item1+" · OrfenTextBoxStyle",Foreground=Brushes.LightGray});
            inputs.Children.Add(new TextBox{Text=item.Item2,Style=(Style)app.FindResource("OrfenTextBoxStyle"),AcceptsReturn=item.Item1=="Multiline",IsReadOnly=item.Item1=="ReadOnly",IsEnabled=item.Item1!="Disabled",Height=item.Item1=="Multiline"?80:32,Margin=new Thickness(0,4,0,8)});
        }
        inputs.Children.Add(new TextBlock{Text="Число / Number · OrfenTextBoxStyle",Foreground=Brushes.LightGray});
        inputs.Children.Add(new TextBox{Text="42",Style=(Style)app.FindResource("OrfenTextBoxStyle"),Margin=new Thickness(0,4,0,8)});
        inputs.Children.Add(new TextBlock{Text="Ошибка валидации / Validation · OrfenTextBoxStyle",Foreground=Brushes.LightGray});
        var invalid=new TextBox{Style=(Style)app.FindResource("OrfenTextBoxStyle"),Margin=new Thickness(0,4,0,8)};
        var binding=invalid.SetBinding(TextBox.TextProperty,new Binding{Mode=System.Windows.Data.BindingMode.OneWay,Source="Некорректное значение"});
        Validation.MarkInvalid(binding,new ValidationError(new ExceptionValidationRule(),binding,"Введите число.",null));
        inputs.Children.Add(invalid);
        foreach(bool enabled in new[]{true,false})
        {
            inputs.Children.Add(new TextBlock{Text="ComboBox · OrfenComboBoxStyle",Foreground=Brushes.LightGray});
            var combo=new ComboBox{Style=(Style)app.FindResource("OrfenComboBoxStyle"),IsEnabled=enabled,SelectedIndex=0,Margin=new Thickness(0,4,0,8)};
            combo.Items.Add("Первый / First");combo.Items.Add("Второй / Second");inputs.Children.Add(combo);
        }
        var tabDemo=new TabControl{Style=(Style)app.FindResource("OrfenTabControlStyle"),Margin=new Thickness(16)};
        foreach(var label in new[]{"Первая / First","Вторая / Second","Недоступна / Disabled"})
            tabDemo.Items.Add(new TabItem{Header=label,Style=(Style)app.FindResource("OrfenTabItemStyle"),IsEnabled=!label.Contains("Disabled"),Content=new TextBlock{Text="Содержимое · "+label,Foreground=Brushes.LightGray,Margin=new Thickness(12)}});
        var listDemo=new StackPanel{Margin=new Thickness(16)};
        listDemo.Children.Add(new TextBlock{Text="ListBox · OrfenListStyle / OrfenListItemStyle",Foreground=Brushes.LightGray});
        var list=new ListBox{Style=(Style)app.FindResource("OrfenListStyle"),ItemContainerStyle=(Style)app.FindResource("OrfenListItemStyle"),Height=150,SelectedIndex=0,Margin=new Thickness(0,8,0,8)};
        foreach(var item in new[]{"Выбранный элемент / Selected","Обычный элемент / Normal","Длинное содержимое списка для проверки отображения"})list.Items.Add(item);
        listDemo.Children.Add(list);
        var menuDemo=new StackPanel{Margin=new Thickness(16)};
        var menu=new ContextMenu{Style=(Style)app.FindResource("OrfenMenuStyle")};
        var command=new MenuItem{Header="Команда / Command",InputGestureText="Ctrl+K",Style=(Style)app.FindResource("OrfenMenuItemStyle")};
        var check=new MenuItem{Header="Отмечено / Checked",IsCheckable=true,IsChecked=true,Style=(Style)app.FindResource("OrfenMenuItemStyle")};
        var sub=new MenuItem{Header="Подменю / Submenu",Style=(Style)app.FindResource("OrfenMenuItemStyle")};
        sub.Items.Add(new MenuItem{Header="Вложенный пункт / Child",Style=(Style)app.FindResource("OrfenMenuItemStyle")});
        menu.Items.Add(command);menu.Items.Add(check);menu.Items.Add(new Separator{Style=(Style)app.FindResource("OrfenMenuSeparatorStyle")});menu.Items.Add(sub);
        menu.Items.Add(new MenuItem{Header="Недоступно / Disabled",IsEnabled=false,Style=(Style)app.FindResource("OrfenMenuItemStyle")});
        var openMenu=new Button{Content="Открыть меню / Open menu",Style=(Style)app.FindResource("QuietButton"),ContextMenu=menu,HorizontalAlignment=HorizontalAlignment.Left};
        openMenu.Click+=(_,_)=>{menu.PlacementTarget=openMenu;menu.IsOpen=true;};menuDemo.Children.Add(openMenu);
        var quantities=new StackPanel{Margin=new Thickness(16)};
        foreach(double value in new[]{0d,0.25,0.5,1})
        {
            quantities.Children.Add(new TextBlock{Text=$"ProgressBar · {value:P0}",Foreground=Brushes.LightGray,Margin=new Thickness(0,6,0,3)});
            quantities.Children.Add(new ProgressBar{Minimum=0,Maximum=1,Value=value,Style=(Style)app.FindResource("OrfenProgressStyle")});
        }
        quantities.Children.Add(new TextBlock{Text="Нет данных / No data · —",Foreground=Brushes.LightGray,Margin=new Thickness(0,8,0,8)});
        quantities.Children.Add(new TextBlock{Text="Выполняется / Indeterminate",Foreground=Brushes.LightGray});
        quantities.Children.Add(new ProgressBar{IsIndeterminate=true,Style=(Style)app.FindResource("OrfenProgressStyle")});
        var graph=new Canvas{Height=100,Style=(Style)app.FindResource("OrfenGraphSurfaceStyle"),Margin=new Thickness(0,12,0,4)};
        var line=new System.Windows.Shapes.Polyline{Style=(Style)app.FindResource("OrfenGraphLineStyle"),
            Points=new PointCollection{new Point(10,80),new Point(70,50),new Point(130,65),new Point(220,20)}};
        graph.Children.Add(line);quantities.Children.Add(graph);
        quantities.Children.Add(new TextBlock{Text="График · GiB / Graph · GiB",Style=(Style)app.FindResource("OrfenGraphCaptionStyle")});
        var large=new Border{Width=850,Height=130,Background=(Brush)app.FindResource("InputBrush"),
            Child=new TextBlock{Text="Прокрутка / Scroll",Foreground=Brushes.LightGray,Margin=new Thickness(12)}};
        quantities.Children.Add(new ScrollViewer{Width=420,Height=90,HorizontalAlignment=HorizontalAlignment.Left,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=large});
        var dialogs=new StackPanel{Margin=new Thickness(16)};
        dialogs.Children.Add(new TextBlock{Text="Заголовок окна / Window title",Style=(Style)app.FindResource("OrfenWindowTitleStyle")});
        dialogs.Children.Add(new TextBlock{Text="Раздел / Section",Style=(Style)app.FindResource("OrfenSectionTitleStyle"),Foreground=Brushes.LightGray});
        dialogs.Children.Add(new TextBlock{Text="Поясняющая подпись / Caption",Style=(Style)app.FindResource("OrfenCaptionStyle"),Foreground=Brushes.LightGray});
        var info=new Button{Content="Информация / Information",Style=(Style)app.FindResource("QuietButton"),HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,12,0,4)};
        info.Click+=(_,_)=>OrfenDialog.Show(app.MainWindow,"Проверка","Информация","Пример информационного диалога.");dialogs.Children.Add(info);
        var confirm=new Button{Content="Подтверждение / Confirmation",Style=(Style)app.FindResource("QuietButton"),HorizontalAlignment=HorizontalAlignment.Left};
        confirm.Click+=(_,_)=>OrfenDialog.Confirm(app.MainWindow,"Проверка","Подтверждение","Пример диалога подтверждения.");dialogs.Children.Add(confirm);
        var composites=new StackPanel{Margin=new Thickness(16)};
        composites.Children.Add(new TextBlock{Text="Настройки / Settings",Style=(Style)app.FindResource("OrfenSettingsCaptionStyle")});
        var field=new StackPanel{Style=(Style)app.FindResource("OrfenSettingsFieldStyle")};
        field.Children.Add(new TextBlock{Text="Параметр / Setting"});
        field.Children.Add(new TextBox{Text="2048",Style=(Style)app.FindResource("OrfenTextBoxStyle")});
        field.Children.Add(new TextBlock{Text="Пояснение / Hint",Style=(Style)app.FindResource("OrfenSettingsHintStyle")});
        composites.Children.Add(new Border{Style=(Style)app.FindResource("OrfenSettingsSectionStyle"),Child=field});
        composites.Children.Add(new TextBlock{Text=Path.Combine(Path.GetTempPath(),"Example","Orfen"),Style=(Style)app.FindResource("OrfenPathTextStyle")});
        composites.Children.Add(new ContentControl{Content=new {Label="Контекст / Context",Value="—"},ContentTemplate=(DataTemplate)app.FindResource("OrfenMetricTemplate")});
        var compositePage=new ScrollViewer{Content=composites,Visibility=Visibility.Collapsed,VerticalScrollBarVisibility=ScrollBarVisibility.Hidden};
        var root=new DockPanel();
        var navigation=new WrapPanel{Margin=new Thickness(10)};
        DockPanel.SetDock(navigation,Dock.Top);root.Children.Add(navigation);
        var buttonPage=new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Hidden};
        var inputPage=new ScrollViewer{Content=inputs,Visibility=Visibility.Collapsed,VerticalScrollBarVisibility=ScrollBarVisibility.Hidden};
        var tabPage=new ScrollViewer{Content=tabDemo,Visibility=Visibility.Collapsed,VerticalScrollBarVisibility=ScrollBarVisibility.Hidden};
        var listPage=new ScrollViewer{Content=listDemo,Visibility=Visibility.Collapsed,VerticalScrollBarVisibility=ScrollBarVisibility.Hidden};
        var menuPage=new ScrollViewer{Content=menuDemo,Visibility=Visibility.Collapsed,VerticalScrollBarVisibility=ScrollBarVisibility.Hidden};
        var quantityPage=new ScrollViewer{Content=quantities,Visibility=Visibility.Collapsed,VerticalScrollBarVisibility=ScrollBarVisibility.Hidden};
        var dialogPage=new ScrollViewer{Content=dialogs,Visibility=Visibility.Collapsed,VerticalScrollBarVisibility=ScrollBarVisibility.Hidden};
        var pages=new Grid();pages.Children.Add(compositePage);pages.Children.Add(dialogPage);pages.Children.Add(quantityPage);pages.Children.Add(buttonPage);pages.Children.Add(inputPage);pages.Children.Add(tabPage);pages.Children.Add(listPage);pages.Children.Add(menuPage);
        foreach(var entry in new[]{("Buttons / Toggles",buttonPage),("Inputs",inputPage),("Вкладки / Tabs",tabPage),("Списки / Lists",listPage),("Меню / Menus",menuPage),("Показатели / Metrics",quantityPage),("Окна / Windows",dialogPage),("Компоненты / Composites",compositePage)})
        {
            var nav=new Button{Content=entry.Item1,Style=(Style)app.FindResource("QuietButton"),Margin=new Thickness(4)};
            nav.Click+=(_,_)=>{foreach(UIElement page in pages.Children)page.Visibility=page==entry.Item2?Visibility.Visible:Visibility.Collapsed;};
            navigation.Children.Add(nav);
        }
        root.Children.Add(pages);
        var window=new Window{Title="Orfen UI Gallery",Width=900,Height=520,MinWidth=480,MinHeight=300,Background=(Brush)app.FindResource("PanelBrush"),Foreground=Brushes.White,FontFamily=(FontFamily)app.FindResource("OrfenFont"),Content=root};
        app.MainWindow=window;app.Run(window);
    }
}
