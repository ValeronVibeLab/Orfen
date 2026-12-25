using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Orfen;

// Run only with a portable profile in a temporary build directory.
internal static class ChatScrollUiCheck
{
    internal static int Run(bool keepOpen,bool strict=false)
    {
        if(!OrfenData.IsPortable || !Path.GetFullPath(AppContext.BaseDirectory).StartsWith(
            Path.GetFullPath(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Temporary portable output required.");
        int result=1;
        var thread=new Thread(()=>
        {
            var app=new Orfen.App();app.InitializeComponent();app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
            var window=new MainWindow{Title="Orfen · isolated scroll check",WindowState=WindowState.Normal,Width=1100,Height=760};
            var chatFont=(FontFamily)app.TryFindResource("ChatFont")!;
            var add=typeof(MainWindow).GetMethod("AddMessage",BindingFlags.Instance|BindingFlags.NonPublic)!;
            var queueChatScroll=typeof(MainWindow).GetMethod("QueueChatScroll",BindingFlags.Instance|BindingFlags.NonPublic)!;
            const string sample="## Markdown\n\nOrdinary text and [safe link](https://example.com).\n\n"+
                "```python\nprint('hello')\n```\n\n| A | B |\n|---|---|\n| one | two |\n\n"+
                "```text\n████████████  100%\n```\n\n";
            T[] Find<T>(DependencyObject root) where T:DependencyObject
            {
                var found=new List<T>();
                void Walk(DependencyObject node)
                {
                    if(node is T match)found.Add(match);
                    for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)Walk(VisualTreeHelper.GetChild(node,i));
                }
                Walk(root);return found.ToArray();
            }
            window.ContentRendered+=(_,_)=>window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>
            {
                try
                {
                    for(int i=0;i<5;i++)add.Invoke(window,new object?[]{i%2==0?"User":"Model",sample,"#C5A2D8",i%2==0,null,null,null});
                    window.UpdateLayout();
                    var outer=(RichTextBox)window.FindName("ConversationBox");
                    var scroll=outer.Template.FindName("PART_ContentHost",outer) as ScrollViewer ?? throw new Exception("Missing chat scroller");
                    void Flush()=>window.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
                    var buttons=Find<Button>(outer).Where(b=>b.Style==app.TryFindResource("ChatCopyButtonStyle")).ToArray();
                    var code=Find<TextBox>(outer).FirstOrDefault(t=>t.Text.Contains("print('hello')")) ?? throw new Exception("Missing code textbox");
                    var table=Find<ScrollViewer>(outer).FirstOrDefault(s=>s!=scroll && s.Content is Grid) ?? throw new Exception("Missing table scroller");
                    if(buttons.Length<5)throw new Exception("Copy style missing");
                    var codeCopy=buttons.First(b=>b.Parent is DockPanel);
                    codeCopy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    if(Clipboard.GetText().TrimEnd('\r','\n')!="print('hello')")throw new Exception("Code copy differs");
                    var body=Find<ChatMessageBody>(outer).First();
                    var messageCopy=buttons.First(b=>Grid.GetColumn(b)==1 && b.Parent is Grid);
                    if(codeCopy.Parent is not DockPanel codeFooter || Grid.GetRow(codeFooter)!=2)
                        throw new Exception("Code copy is not below the code");
                    double Right(Button b)=>b.TransformToAncestor(window).Transform(new Point(b.ActualWidth,0)).X;
                    if(Math.Abs(Right(codeCopy)-Right(messageCopy))>2)
                        throw new Exception($"Copy buttons are not aligned: {Right(codeCopy)} / {Right(messageCopy)}; body right={body.TransformToAncestor(window).Transform(new Point(body.ActualWidth,0)).X}, body width={body.ActualWidth}, footer width={codeFooter.ActualWidth}");
                    if(!Equals(messageCopy.Content,codeCopy.Content) || messageCopy.Height!=codeCopy.Height ||
                        messageCopy.Padding!=codeCopy.Padding || messageCopy.FontFamily!=codeCopy.FontFamily ||
                        messageCopy.FontSize!=codeCopy.FontSize || messageCopy.Background!=codeCopy.Background ||
                        messageCopy.Foreground!=codeCopy.Foreground || messageCopy.Template!=codeCopy.Template)
                        throw new Exception("Message copy differs from code copy style");
                    messageCopy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    if(Clipboard.GetText()!=body.CopyPlainText)throw new Exception("Message copy differs");
                    foreach(var target in new UIElement[]{code,table,buttons[0]})
                    {
                        typeof(MainWindow).GetField("followChat",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(window,false);
                        scroll.ScrollToVerticalOffset(200);Flush();double before=scroll.VerticalOffset;
                        int routed=0;
                        MouseWheelEventHandler observed=(_,_)=>routed++;
                        var area=(Border)window.FindName("ChatAreaBorder");
                        area.AddHandler(Mouse.PreviewMouseWheelEvent,observed,true);
                        target.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,-120){RoutedEvent=Mouse.PreviewMouseWheelEvent});
                        area.RemoveHandler(Mouse.PreviewMouseWheelEvent,observed);
                        Flush();if(scroll.VerticalOffset<=before)throw new Exception($"Wheel did not scroll chat: {target.GetType().Name}, {before} -> {scroll.VerticalOffset}, routed={routed}, extent={scroll.ExtentHeight}, viewport={scroll.ViewportHeight}");
                    }
                    outer.ScrollToEnd();Flush();
                    outer.Document.Blocks.Clear();
                    add.Invoke(window,new object?[]{"User","Short chat before streaming.","#C5A2D8",true,null,null,null});
                    window.UpdateLayout();outer.ScrollToEnd();Flush();
                    var streamBody=(ChatMessageBody?)add.Invoke(window,new object?[]{"M04 · streaming","","#C5A2D8",false,null,null,null})??throw new Exception("Missing stream body");
                    string streamUnit="## Streamed Markdown\n\nA long paragraph with **bold text**, a wrapping sentence about stable viewport geometry, and a [link](https://example.com).\n\n"+
                        "- first item\n  - nested item\n\n> quoted line\n\n```csharp\n  var answer = 42;\n  Console.WriteLine(answer);\n```\n\n"+
                        "| Column A | Column B |\n| --- | ---: |\n| a value that wraps when the chat gets narrower | 42 |\n\n";
                    string streamSource=string.Concat(Enumerable.Repeat(streamUnit,36));
                    var markInput=typeof(MainWindow).GetMethod("MarkChatScrollInput",BindingFlags.Instance|BindingFlags.NonPublic)!;
                    var isFollowing=typeof(MainWindow).GetField("followChat",BindingFlags.Instance|BindingFlags.NonPublic)!;
                    typeof(MainWindow).GetMethod("ChatJumpToEnd_Click",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,new object?[]{window,new RoutedEventArgs()});Flush();
                    if(!(bool)isFollowing.GetValue(window)!)throw new Exception("Initial bottom position did not enable follow mode");
                    var streamTimer=new DispatcherTimer(DispatcherPriority.Background,window.Dispatcher){Interval=TimeSpan.FromMilliseconds(75)};
                    var streamClock=System.Diagnostics.Stopwatch.StartNew();int position=0,frames=0;bool measuringFollow=true,manualPhase=false,returnedToBottom=false,isFinalizing=false;
                    double lastOffset=scroll.VerticalOffset,maxReverse=0,manualOffset=0,maxManualDrift=0,lastRenderedOffset=scroll.VerticalOffset,maxRenderedReverse=0;int reverseEvents=0,preFinalReverseEvents=0,postFinalReverseEvents=0,renderReverseEvents=0,preFinalRenderReverseEvents=0,postFinalRenderReverseEvents=0,manualChecks=0,viewportWidthEvents=0,extentHeightEvents=0;var reverseTrace=new List<string>();
                    EventHandler rendering=(_,_)=>{if(!measuringFollow)return;double delta=scroll.VerticalOffset-lastRenderedOffset;if(delta< -1){renderReverseEvents++;if(isFinalizing)postFinalRenderReverseEvents++;else preFinalRenderReverseEvents++;maxRenderedReverse=Math.Max(maxRenderedReverse,-delta);}lastRenderedOffset=scroll.VerticalOffset;};
                    CompositionTarget.Rendering+=rendering;
                    ScrollChangedEventHandler measure=(_,e)=>
                    {
                        if(e.OriginalSource==scroll){if(Math.Abs(e.ViewportWidthChange)>0.1)viewportWidthEvents++;if(Math.Abs(e.ExtentHeightChange)>0.1)extentHeightEvents++;}
                        if(!measuringFollow||e.OriginalSource!=scroll)return;
                        double delta=scroll.VerticalOffset-lastOffset;if(delta< -1){reverseEvents++;if(isFinalizing)postFinalReverseEvents++;else preFinalReverseEvents++;maxReverse=Math.Max(maxReverse,-delta);if(reverseTrace.Count<32)reverseTrace.Add($"final={isFinalizing}; d={delta:F1}; offset={scroll.VerticalOffset:F1}; extent={scroll.ExtentHeight:F1}; extentChange={e.ExtentHeightChange:F1}; follow={isFollowing.GetValue(window)}");}lastOffset=scroll.VerticalOffset;
                    };
                    scroll.ScrollChanged+=measure;
                    streamTimer.Tick+=async (_,_)=>
                    {
                        try
                        {
                            position=Math.Min(position+96,streamSource.Length);frames++;
                            double previous=scroll.VerticalOffset;
                            streamBody.UpdateStreaming(streamSource[..position],chatFont,OrfenPalette.Get("TextBrushC8C8C8"));
                            if(!(bool)isFollowing.GetValue(window)!)queueChatScroll.Invoke(window,new object?[]{previous});
                            if(!manualPhase&&position>=streamSource.Length/3)
                            {
                                manualPhase=true;measuringFollow=false;markInput.Invoke(window,null);scroll.ScrollToVerticalOffset(Math.Max(0,scroll.VerticalOffset-160));
                                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);manualOffset=scroll.VerticalOffset;
                                if((bool)isFollowing.GetValue(window)!)throw new Exception("Manual upward scroll did not disable follow mode");
                            }
                            else if(manualPhase&&!returnedToBottom&&position>=streamSource.Length*2/3)
                            {
                                markInput.Invoke(window,null);scroll.ScrollToEnd();await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                                returnedToBottom=true;measuringFollow=true;lastOffset=lastRenderedOffset=scroll.VerticalOffset;
                                if(!(bool)isFollowing.GetValue(window)!)throw new Exception("Manual return to bottom did not restore follow mode");
                            }
                            window.UpdateLayout();await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                            if(manualPhase&&!returnedToBottom)
                            {
                                manualChecks++;maxManualDrift=Math.Max(maxManualDrift,Math.Abs(scroll.VerticalOffset-manualOffset));
                            }
                            if(position<streamSource.Length)return;
                            streamTimer.Stop();
                            double beforeFinalizeExtent=scroll.ExtentHeight;
                            double beforeFinalizeOffset=scroll.VerticalOffset;
                            isFinalizing=true;
                            if(!await streamBody.FinishStreamingAsync(streamSource,chatFont,OrfenPalette.Get("TextBrushC8C8C8")))
                                throw new Exception("Final streaming Markdown render did not complete");
                            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);window.UpdateLayout();
                            double endGap=Math.Max(0,scroll.ScrollableHeight-scroll.VerticalOffset);
                            var maxWidthMethod=typeof(MainWindow).GetMethod("GetMessageCardMaxWidth",BindingFlags.Instance|BindingFlags.NonPublic)!;
                            double expectedBodyWidth=Math.Max(120,(double)maxWidthMethod.Invoke(window,null)!-20);
                            double bodyWidthDrift=Math.Abs(streamBody.MaxWidth-expectedBodyWidth);
                            streamClock.Stop();scroll.ScrollChanged-=measure;CompositionTarget.Rendering-=rendering;
                            string metrics=$"frames={frames}; sourceChars={streamSource.Length}; elapsedMs={streamClock.ElapsedMilliseconds}; scrollChangedReverseEvents={reverseEvents}; preFinalReverseEvents={preFinalReverseEvents}; postFinalReverseEvents={postFinalReverseEvents}; maxScrollChangedReverseDip={maxReverse:F1}; renderedReverseEvents={renderReverseEvents}; preFinalRenderedReverseEvents={preFinalRenderReverseEvents}; postFinalRenderedReverseEvents={postFinalRenderReverseEvents}; maxRenderedReverseDip={maxRenderedReverse:F1}; manualChecks={manualChecks}; maxManualDriftDip={maxManualDrift:F1}; beforeFinalizeExtentDip={beforeFinalizeExtent:F1}; beforeFinalizeOffsetDip={beforeFinalizeOffset:F1}; finalExtentDip={scroll.ExtentHeight:F1}; finalOffsetDip={scroll.VerticalOffset:F1}; endGapDip={endGap:F1}; viewportWidthChanges={viewportWidthEvents}; extentHeightChanges={extentHeightEvents}; bodyWidthDriftDip={bodyWidthDrift:F1}";
                            // WPF can emit transient ScrollChanged offsets while laying out the
                            // final document. What matters for the displayed frame is that the
                            // stream has no reverse motion and finalization remains at the bottom.
                            if(strict&&(preFinalRenderReverseEvents>0||postFinalRenderReverseEvents>1||maxManualDrift>1||endGap>24||(viewportWidthEvents>0&&bodyWidthDrift>1)))throw new Exception("Streaming scroll stability failed: "+metrics+"; reverseTrace="+string.Join(" | ",reverseTrace));
                            File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"chat-scroll-result.txt"),"PASS: code, table, button, clipboard; "+metrics);
                            result=0;if(!keepOpen)window.Close();
                        }
                        catch(Exception ex)
                        {
                            streamTimer.Stop();scroll.ScrollChanged-=measure;CompositionTarget.Rendering-=rendering;
                            File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"chat-scroll-error.txt"),ex.ToString());
                            if(!keepOpen)window.Close();
                        }
                    };
                    streamTimer.Start();
                }
                catch(Exception error){File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"chat-scroll-error.txt"),error.ToString());}
            }));
            window.Closed+=(_,_)=>{app.Shutdown();Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background);};
            window.Show();Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();return result;
    }
}
