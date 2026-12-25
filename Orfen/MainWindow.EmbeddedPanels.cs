using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Orfen;

public partial class MainWindow
{
    enum MainAreaMode { Chat, Settings, Monitoring, Logs }

    MonitoringWindow? monitoringView;
    ApplicationLogWindow? logsView;
    UIElement? monitoringContent,logsContent;
    Grid? embeddedPanelHost;
    ContentControl? embeddedPanelContent;

    void PrepareChatAreaForPanel()
    {
        if(chatContentBeforeSettings==null)chatContentBeforeSettings=ChatAreaBorder.Child;
        StopEmbeddedViews();
        if(embeddedPanelContent!=null)embeddedPanelContent.Content=null;
    }

    void ShowMonitoringPanel()
    {
        if(settingsVisible&&!ConfirmSettingsLeave())return;
        PrepareChatAreaForPanel();
        if(settingsVisible)FinishSettingsLeave();
        monitoringView??=new MonitoringWindow(laboratory.LastMetrics,()=>laboratory.LastMetrics);
        monitoringContent??=monitoringView.DetachHostedContent();
        ShowEmbeddedPanel(monitoringContent,MainAreaMode.Monitoring);
        monitoringView.StartHostedUpdates();
    }

    void ShowLogsPanel()
    {
        if(settingsVisible&&!ConfirmSettingsLeave())return;
        PrepareChatAreaForPanel();
        if(settingsVisible)FinishSettingsLeave();
        logsView??=new ApplicationLogWindow();
        logsContent??=logsView.DetachHostedContent();
        ShowEmbeddedPanel(logsContent,MainAreaMode.Logs);
        logsView.StartHostedUpdates();
    }

    void ShowEmbeddedPanel(UIElement content,MainAreaMode mode)
    {
        if(embeddedPanelHost==null)
        {
            embeddedPanelContent=new ContentControl();
            var close=new System.Windows.Controls.Button{Content=AppText.Pick("Закрыть","Close"),Padding=UiLayout.ButtonPadding,
                MinHeight=UiLayout.ButtonHeight,HorizontalAlignment=System.Windows.HorizontalAlignment.Right};
            close.Click+=(_,_)=>RestoreChatArea();
            var footer=new StackPanel{Orientation=System.Windows.Controls.Orientation.Horizontal,HorizontalAlignment=System.Windows.HorizontalAlignment.Right,
                Margin=UiLayout.AuxiliarySectionTopSpacing};
            footer.Children.Add(close);
            embeddedPanelHost=new Grid();
            embeddedPanelHost.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
            embeddedPanelHost.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            Grid.SetRow(footer,1);embeddedPanelHost.Children.Add(embeddedPanelContent);embeddedPanelHost.Children.Add(footer);
            OrfenAuxiliaryTheme.ApplySettingsResources(embeddedPanelHost);
        }
        embeddedPanelContent!.Content=content;
        ChatAreaBorder.Child=embeddedPanelHost;
        ComposerAreaGrid.Visibility=Visibility.Collapsed;
        mainAreaMode=mode;
        ModelSettingsButton.ToolTip=AppText.Pick("Настройки","Settings");
        UpdateModelSourceUi();
    }

    void RestoreChatArea()
    {
        StopEmbeddedViews();
        if(embeddedPanelContent!=null)embeddedPanelContent.Content=null;
        ChatAreaBorder.Child=chatContentBeforeSettings??ChatAreaBorder.Child;
        chatContentBeforeSettings=null;
        ComposerAreaGrid.Visibility=Visibility.Visible;
        ChatList.IsEnabled=true;NewChatButton.IsEnabled=true;
        settingsVisible=false;mainAreaMode=MainAreaMode.Chat;
        localSettingsPanel=apiSettingsPanel=null;settingsChat=null;settingsLocalProfilePath=settingsApiModel=null;
        ModelSettingsButton.ToolTip=AppText.Pick("Настройки","Settings");
        UpdateModelSourceUi();
    }

    void StopEmbeddedViews()
    {
        monitoringView?.StopHostedUpdates();
        logsView?.StopHostedUpdates();
    }
}
