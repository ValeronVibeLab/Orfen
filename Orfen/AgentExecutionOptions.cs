using System.Windows;
using System.Windows.Controls;
using TextBox = System.Windows.Controls.TextBox;
using Button = System.Windows.Controls.Button;
using MessageBox = System.Windows.MessageBox;

namespace Orfen;

public sealed record AgentExecutionOptions(int MaxIterations=0,int MaxSeconds=0,int PreparationTimeoutSeconds=30);

public sealed class AgentExecutionWindow : Window
{
    readonly TextBox iterations=new(),seconds=new(),preparation=new();
    public AgentExecutionOptions Options {get;private set;}
    public AgentExecutionWindow(AgentExecutionOptions options)
    {
        Options=options;Title=AppText.Pick("Лимиты агента","Agent limits");Width=420;SizeToContent=SizeToContent.Height;WindowStartupLocation=WindowStartupLocation.CenterOwner;ResizeMode=ResizeMode.NoResize;
        var panel=new StackPanel{Margin=UiLayout.DialogPadding};Content=panel;
        void Field(string label,TextBox box,int value){panel.Children.Add(new TextBlock{Text=label,Margin=new Thickness(0,8,0,3)});box.MinHeight=UiLayout.ButtonHeight;box.VerticalContentAlignment=VerticalAlignment.Center;box.Text=value.ToString();panel.Children.Add(box);}
        Field(AppText.Pick("Рабочие итерации (0 — без лимита)","Iterations (0 — unlimited)"),iterations,options.MaxIterations);
        Field(AppText.Pick("Время задачи, секунд (0 — без лимита)","Task duration, seconds (0 — unlimited)"),seconds,options.MaxSeconds);
        Field(AppText.Pick("Тайм-аут подготовки запроса, секунд","Request preparation timeout, seconds"),preparation,options.PreparationTimeoutSeconds);
        var save=new Button{Content=AppText.Pick("Сохранить","Save"),Margin=new Thickness(0,14,0,0),Padding=UiLayout.ButtonPadding,MinHeight=UiLayout.ButtonHeight};
        save.Click+=(_,_)=>{
            if(!int.TryParse(iterations.Text,out int i)||i<0||!int.TryParse(seconds.Text,out int s)||s<0||s>86400||!int.TryParse(preparation.Text,out int p)||p<1||p>600)
            {OrfenDialog.Show(this,Title,AppText.Pick("Проверьте параметры","Check settings"),AppText.Pick("Проверьте значения лимитов.","Check the limits."),OrfenDialogKind.Warning);return;}
            Options=new(i,s,p);DialogResult=true;
        };panel.Children.Add(save);OrfenAuxiliaryTheme.Apply(this);
    }
}

