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
    bool followChat=true,chatScrollProgrammatic,chatUserIntent,chatScrollQueued;
    int chatInputVersion;
    double? queuedChatOffset;
    Guid? renderedChatId;

    void InitializeChatScrolling()
    {
        ConversationBox.Loaded+=(_,_) =>
        {
            chatScroller=ConversationBox.Template.FindName("PART_ContentHost",ConversationBox) as ScrollViewer;
            if(chatScroller==null)return;
            chatScroller.ScrollChanged+=ChatScrollChanged;
            ConversationBox.PreviewMouseWheel+=(_,_)=>MarkChatScrollInput();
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
        if(followChat&&!chatScrollProgrammatic&&(e.ExtentHeightChange!=0||e.ViewportHeightChange!=0))
            QueueChatScroll(null);
    }
    void UpdateChatJumpButton()=>ChatJumpToEnd.Visibility=ChatAtBottom()?Visibility.Collapsed:Visibility.Visible;
    void QueueChatScroll(double? previousOffset)
    {
        if(!chatScrollQueued||queuedChatOffset==null)queuedChatOffset=previousOffset;
        if(chatScrollQueued)return;
        chatScrollQueued=true;
        int version=chatInputVersion;
        Dispatcher.BeginInvoke(()=>
        {
            chatScrollQueued=false;
            var offset=queuedChatOffset;queuedChatOffset=null;
            if(version!=chatInputVersion||chatScroller==null)return;
            chatScrollProgrammatic=true;
            try
            {
                if(followChat)chatScroller.ScrollToEnd();
                else if(offset.HasValue)chatScroller.ScrollToVerticalOffset(offset.Value);
            }
            finally{chatScrollProgrammatic=false;UpdateChatJumpButton();}
        },DispatcherPriority.ContextIdle);
    }
    void ChatJumpToEnd_Click(object sender,RoutedEventArgs e)
    {
        followChat=true;chatInputVersion++;chatUserIntent=false;
        chatScrollProgrammatic=true;
        try{chatScroller?.ScrollToEnd();}
        finally{chatScrollProgrammatic=false;}
        QueueChatScroll(null);
    }
}
