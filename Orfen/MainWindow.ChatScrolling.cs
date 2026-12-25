using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ScrollBar = System.Windows.Controls.Primitives.ScrollBar;
using ScrollEventHandler = System.Windows.Controls.Primitives.ScrollEventHandler;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Orfen;

public partial class MainWindow
{
    const double ChatBottomTolerance=24;
    ScrollViewer? chatScroller;
    bool followChat=true,chatScrollProgrammatic,chatUserIntent;
    EventHandler? chatScrollRenderingHandler;
    Guid? queuedChatId;
    int queuedChatInputVersion;
    int chatInputVersion;
    double? queuedChatOffset;
    Guid? renderedChatId;

    void InitializeChatScrolling()
    {
        Closed+=(_,_)=>CancelQueuedChatRender();
        ConversationBox.Loaded+=(_,_) =>
        {
            chatScroller=ConversationBox.Template.FindName("PART_ContentHost",ConversationBox) as ScrollViewer;
            if(chatScroller==null)return;
            chatScroller.ScrollChanged+=ChatScrollChanged;
            // Handle the tunnel before embedded text boxes and table scrollers can
            // consume the wheel. Their horizontal scrollbars remain independent.
            ChatAreaBorder.AddHandler(Mouse.PreviewMouseWheelEvent,new MouseWheelEventHandler(ChatMouseWheel),true);
            ConversationBox.AddHandler(ScrollBar.ScrollEvent,new ScrollEventHandler((_,_)=>MarkChatScrollInput()),true);
            ConversationBox.PreviewKeyDown+=(_,e)=>
            {
                if(e.Key is Key.PageUp or Key.PageDown or Key.Home or Key.End or Key.Up or Key.Down)
                    MarkChatScrollInput();
            };
            ConversationBox.PreviewMouseLeftButtonDown+=(_,e)=>
            {
                for(var item=e.OriginalSource as DependencyObject;item!=null&&item!=ConversationBox;item=item is Visual or System.Windows.Media.Media3D.Visual3D?VisualTreeHelper.GetParent(item):null)
                    if(item is ScrollBar){MarkChatScrollInput();break;}
            };
            QueueChatScroll(null);
        };
        ChatJumpToEnd.ToolTip=AppText.Pick("Перейти вниз","Jump to bottom");
        System.Windows.Automation.AutomationProperties.SetName(ChatJumpToEnd,AppText.Pick("Перейти вниз","Jump to bottom"));
    }

    void ChatMouseWheel(object sender,MouseWheelEventArgs e)
    {
        if(mainAreaMode!=MainAreaMode.Chat)
        {
            var panelScroller=FindEmbeddedWheelTarget(e.OriginalSource as DependencyObject,e.Delta);
            if(panelScroller==null)return;
            double panelStep=SystemParameters.WheelScrollLines<0?panelScroller.ViewportHeight:16d*SystemParameters.WheelScrollLines;
            panelScroller.ScrollToVerticalOffset(panelScroller.VerticalOffset-e.Delta/120d*panelStep);
            e.Handled=true;
            return;
        }
        if(chatScroller==null || e.Delta==0)return;
        MarkChatScrollInput();
        int lines=SystemParameters.WheelScrollLines;
        double step=lines<0?chatScroller.ViewportHeight:16d*lines;
        chatScroller.ScrollToVerticalOffset(chatScroller.VerticalOffset-e.Delta/120d*step);
        e.Handled=true;
    }

    internal static ScrollViewer? FindSettingsWheelTarget(DependencyObject? source,int delta)
        =>FindEmbeddedWheelTarget(source,delta);

    internal static ScrollViewer? FindEmbeddedWheelTarget(DependencyObject? source,int delta)
    {
        if(source==null||delta==0)return null;
        for(var item=source;item!=null;item=ParentOf(item))
        {
            if(item is not ScrollViewer viewer||viewer.ScrollableHeight<=0)continue;
            bool canMove=delta>0?viewer.VerticalOffset>0:viewer.VerticalOffset<viewer.ScrollableHeight;
            if(canMove)return viewer;
        }
        return null;
    }

    static DependencyObject? ParentOf(DependencyObject item)=>item switch
    {
        Visual or System.Windows.Media.Media3D.Visual3D=>VisualTreeHelper.GetParent(item),
        FrameworkContentElement content=>content.Parent,
        _=>LogicalTreeHelper.GetParent(item)
    };

    bool ChatAtBottom()=>chatScroller==null||chatScroller.ScrollableHeight-chatScroller.VerticalOffset<=ChatBottomTolerance;
    double ChatScrollOffset()=>chatScroller?.VerticalOffset??ConversationBox.VerticalOffset;
    bool BeginChatRender(Guid id)
    {
        if(renderedChatId==id)return false;
        renderedChatId=id;followChat=true;chatInputVersion++;queuedChatOffset=null;
        return true;
    }
    void MarkChatScrollInput()
    {
        chatUserIntent=true;
        var version=++chatInputVersion;
        Dispatcher.BeginInvoke(()=>{if(version==chatInputVersion)chatUserIntent=false;},DispatcherPriority.ContextIdle);
    }
    void ChatScrollChanged(object sender,ScrollChangedEventArgs e)
    {
        if(e.OriginalSource!=chatScroller)return;
        if(!chatScrollProgrammatic&&chatUserIntent&&e.VerticalChange!=0)
            followChat=ChatAtBottom();
        UpdateChatJumpButton();
        if(followChat&&!chatScrollProgrammatic&&
           (e.ExtentHeightChange!=0||e.ViewportHeightChange!=0||e.ViewportWidthChange!=0||
            (!chatUserIntent&&e.VerticalChange< -0.5)))
            QueueChatScroll(null);
    }
    void UpdateChatJumpButton()=>ChatJumpToEnd.Visibility=ChatAtBottom()?Visibility.Collapsed:Visibility.Visible;
    void QueueChatScroll(double? previousOffset)
    {
        if(chatScroller==null||(!followChat&&!previousOffset.HasValue))return;
        queuedChatOffset=followChat?null:previousOffset;
        queuedChatId=currentChat?.Id??renderedChatId;
        queuedChatInputVersion=chatInputVersion;
        if(chatScrollRenderingHandler!=null)return;
        EventHandler handler=null!;
        handler=(_,_) =>
        {
            CompositionTarget.Rendering-=handler;
            if(ReferenceEquals(chatScrollRenderingHandler,handler))chatScrollRenderingHandler=null;
            ApplyQueuedChatScroll();
        };
        chatScrollRenderingHandler=handler;
        CompositionTarget.Rendering+=handler;
    }
    void CancelQueuedChatRender()
    {
        if(chatScrollRenderingHandler is not { } handler)return;
        CompositionTarget.Rendering-=handler;chatScrollRenderingHandler=null;queuedChatId=null;queuedChatOffset=null;
    }
    void ApplyQueuedChatScroll()
    {
        var chatId=queuedChatId;var version=queuedChatInputVersion;var offset=queuedChatOffset;
        queuedChatId=null;queuedChatOffset=null;
        if(version!=chatInputVersion||chatUserIntent||chatScroller==null||chatId==null||
           chatId!=currentChat?.Id||chatId!=renderedChatId)return;
        chatScrollProgrammatic=true;
        try
        {
            if(followChat)chatScroller.ScrollToEnd();
            else if(offset.HasValue)chatScroller.ScrollToVerticalOffset(offset.Value);
        }
        finally{chatScrollProgrammatic=false;UpdateChatJumpButton();}
    }
    void ChatJumpToEnd_Click(object sender,RoutedEventArgs e)
    {
        followChat=true;chatInputVersion++;chatUserIntent=false;
        QueueChatScroll(null);
    }
}
