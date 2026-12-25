using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Orfen;

// Run each case in a separate process to keep memory measurements comparable.
internal static class ChatStreamingBenchmark
{
    internal static void Run(string mode, int size, int step, string shape)
    {
        Exception? error=null;
        var thread=new Thread(() => { try { Measure(mode,size,step,shape); } catch(Exception ex) { error=ex; } });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        if(error!=null) throw new Exception("Markdown benchmark failed",error);
    }

    static void Measure(string mode,int size,int step,string shape)
    {
        if(mode is "restore-baseline" or "restore-current")
        { MeasureRestore(mode,size,step); return; }
        if(mode is "finalize-baseline" or "finalize-stream")
        { MeasureFinalize(mode,size); return; }
        const string tick="\u0060";
        string unit=shape switch
        {
            "code" => tick+tick+tick+"csharp\n"+string.Concat(Enumerable.Repeat("  int answer = 42;\n",100))+tick+tick+tick+"\n\n",
            "table" => "| Name | Value |\n| --- | ---: |\n"+string.Concat(Enumerable.Repeat("| Item | **42** |\n",100))+"\n",
            _ => "## Пример / Example\n\nОбычный **текст** с *выделением*.\n\n- Первый пункт\n- Second item\n\n> Цитата\n\n"
        };
        string source=string.Concat(Enumerable.Repeat(unit,size/unit.Length+1))[..size];
        var body=new ChatMessageBody { Width=640, Height=480 };
        using var host=new HwndSource(new HwndSourceParameters("Orfen Markdown benchmark")
            {Width=640,Height=480,WindowStyle=unchecked((int)0x80000000)});
        host.RootVisual=body;
        var dispatcher=Dispatcher.CurrentDispatcher;
        var font=new FontFamily("Segoe UI");
        var brush=Brushes.White;
        var prefs=new ResponseProcessingPreferences { RemoveMarkdown=false, RemoveEmoji=false };
        var method=typeof(ChatMessageBody).GetMethod("UpdateStreaming",BindingFlags.Instance|BindingFlags.NonPublic);
        Action<string,FontFamily,Brush>? update=mode=="stream"
            ? (Action<string,FontFamily,Brush>)(method??throw new Exception("Streaming method missing")).CreateDelegate(typeof(Action<string,FontFamily,Brush>),body)
            : null;
        body.Measure(new Size(640,480)); body.Arrange(new Rect(0,0,640,480)); body.UpdateLayout();
        dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        using var process=Process.GetCurrentProcess();
        var cpu=process.TotalProcessorTime;
        long allocated=GC.GetTotalAllocatedBytes(true), memory=process.WorkingSet64;
        var clock=Stopwatch.StartNew();
        int updates=0, callbacks=0; long processed=0;
        double maxDelay=0, totalDelay=0;
        for(int end=Math.Min(step,size); ;end=Math.Min(end+step,size))
        {
            long queued=Stopwatch.GetTimestamp();
            dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(()=>
            {
                double ms=Stopwatch.GetElapsedTime(queued).TotalMilliseconds;
                maxDelay=Math.Max(maxDelay,ms); totalDelay+=ms; callbacks++;
            }));
            string prefix=source[..end];
            if(update==null) { body.SetPlain(ResponseTextNormalizer.ForDisplay(prefix,prefs)); processed+=end; }
            else update(prefix,font,brush);
            updates++;
            body.UpdateLayout();
            dispatcher.Invoke(()=>{},DispatcherPriority.Background);
            if(end==size) break;
        }
        if(mode=="stream")Finish(body,source,font,brush);
        else body.SetFormatted(source,font,brush);
        updates++;
        long streamChars=mode=="stream" ? (long)(typeof(ChatMessageBody).GetProperty("StreamProcessedChars",BindingFlags.Instance|BindingFlags.NonPublic)?.GetValue(body)??0L) : processed;
        int parses=mode=="stream" ? (int)(typeof(ChatMessageBody).GetProperty("StreamParseCount",BindingFlags.Instance|BindingFlags.NonPublic)?.GetValue(body)??0) : 1;
        long built=mode=="stream" ? (long)(typeof(ChatMessageBody).GetProperty("StreamBlockBuildCount",BindingFlags.Instance|BindingFlags.NonPublic)?.GetValue(body)??0L) : 0;
        body.UpdateLayout(); dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        clock.Stop(); process.Refresh();
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            mode,size,step,shape,visualUpdates=updates,parserCalls=parses,processedChars=streamChars,
            streamBlocksBuilt=built,elapsedMs=Math.Round(clock.Elapsed.TotalMilliseconds,2),
            cpuMs=Math.Round((process.TotalProcessorTime-cpu).TotalMilliseconds,2),
            maxInputDelayMs=Math.Round(maxDelay,2),meanInputDelayMs=Math.Round(totalDelay/Math.Max(1,callbacks),2),
            allocatedBytes=GC.GetTotalAllocatedBytes(true)-allocated,
            initialWorkingSetBytes=memory,finalWorkingSetBytes=process.WorkingSet64,peakWorkingSetBytes=process.PeakWorkingSet64
        }));
    }

    static void MeasureRestore(string mode,int size,int messageSize)
    {
        string unit="## Пример / Example\n\nТекст с **жирным** и *курсивом*.\n\n- Один\n- Two\n\n";
        string text=string.Concat(Enumerable.Repeat(unit,messageSize/unit.Length+1))[..messageSize];
        var font=new FontFamily("Segoe UI");var brush=Brushes.White;
        using var host=new HwndSource(new HwndSourceParameters("Orfen restore benchmark")
            {Width=640,Height=480,WindowStyle=unchecked((int)0x80000000)});
        var panel=new System.Windows.Controls.StackPanel();
        host.RootVisual=new System.Windows.Controls.ScrollViewer{Content=panel};
        var dispatcher=Dispatcher.CurrentDispatcher;
        dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
        using var process=Process.GetCurrentProcess();
        var cpu=process.TotalProcessorTime;long allocated=GC.GetTotalAllocatedBytes(true);
        var clock=Stopwatch.StartNew();
        int count=(size+messageSize-1)/messageSize;
        for(int i=0;i<count;i++)
        {
            var body=new ChatMessageBody{Width=600,FontFamily=font,Foreground=brush};
            string source=text[..Math.Min(messageSize,size-i*messageSize)];
            if(mode=="restore-baseline")
            {body.Document=ChatMarkdownRenderer.Render(source,font,brush,body);}
            else body.SetFormatted(source,font,brush);
            panel.Children.Add(new System.Windows.Controls.Border{Child=body,Margin=new Thickness(0,0,0,15)});
        }
        long queued=Stopwatch.GetTimestamp();double delay=0;
        dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(()=>delay=Stopwatch.GetElapsedTime(queued).TotalMilliseconds));
        ((System.Windows.UIElement)host.RootVisual).UpdateLayout();dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        clock.Stop();process.Refresh();
        Console.WriteLine(JsonSerializer.Serialize(new{mode,size,messageSize,messages=count,
            elapsedMs=Math.Round(clock.Elapsed.TotalMilliseconds,2),cpuMs=Math.Round((process.TotalProcessorTime-cpu).TotalMilliseconds,2),
            inputDelayMs=Math.Round(delay,2),allocatedBytes=GC.GetTotalAllocatedBytes(true)-allocated,
            peakWorkingSetBytes=process.PeakWorkingSet64}));
    }

    static void MeasureFinalize(string mode,int size)
    {
        string unit="## Пример / Example\n\nОбычный **текст** с *выделением*.\n\n- Первый пункт\n- Second item\n\n> Цитата\n\n";
        string source=string.Concat(Enumerable.Repeat(unit,size/unit.Length+1))[..size];
        var body=new ChatMessageBody{Width=640,Height=480};
        using var host=new HwndSource(new HwndSourceParameters("Orfen finalization benchmark")
            {Width=640,Height=480,WindowStyle=unchecked((int)0x80000000)});
        host.RootVisual=body;
        var dispatcher=Dispatcher.CurrentDispatcher;
        var font=new FontFamily("Segoe UI");var brush=Brushes.White;
        if(mode=="finalize-stream")body.UpdateStreaming(source,font,brush);else body.SetPlain(source);
        body.UpdateLayout();dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        long queued=Stopwatch.GetTimestamp();double delay=0;
        long lastTick=queued;double maxGap=0;
        var timer=new DispatcherTimer(DispatcherPriority.Input,dispatcher){Interval=TimeSpan.FromMilliseconds(10)};
        timer.Tick+=(_,_)=>{long now=Stopwatch.GetTimestamp();
            maxGap=Math.Max(maxGap,Stopwatch.GetElapsedTime(lastTick,now).TotalMilliseconds);lastTick=now;};
        timer.Start();
        dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(()=>delay=Stopwatch.GetElapsedTime(queued).TotalMilliseconds));
        using var process=Process.GetCurrentProcess();var cpu=process.TotalProcessorTime;
        long allocated=GC.GetTotalAllocatedBytes(true);var clock=Stopwatch.StartNew();
        if(mode=="finalize-stream")Finish(body,source,font,brush);
        else body.SetFormatted(source,font,brush);
        body.UpdateLayout();
        dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        maxGap=Math.Max(maxGap,Stopwatch.GetElapsedTime(lastTick).TotalMilliseconds);
        timer.Stop();clock.Stop();process.Refresh();
        Console.WriteLine(JsonSerializer.Serialize(new{mode,size,elapsedMs=Math.Round(clock.Elapsed.TotalMilliseconds,2),
            inputDelayMs=Math.Round(delay,2),maxInputGapMs=Math.Round(maxGap,2),cpuMs=Math.Round((process.TotalProcessorTime-cpu).TotalMilliseconds,2),
            allocatedBytes=GC.GetTotalAllocatedBytes(true)-allocated,peakWorkingSetBytes=process.PeakWorkingSet64}));
    }

    static void Finish(ChatMessageBody body,string source,FontFamily font,Brush brush)
    {
        var dispatcher=Dispatcher.CurrentDispatcher;
        var oldContext=SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
        try
        {
        var task=body.FinishStreamingAsync(source,font,brush);
        if(!task.IsCompleted)
        {
            var frame=new DispatcherFrame();
            task.ContinueWith(_=>dispatcher.BeginInvoke(new Action(()=>frame.Continue=false)));
            Dispatcher.PushFrame(frame);
        }
        if(!task.GetAwaiter().GetResult())throw new Exception("Final formatting was interrupted.");
        }
        finally{SynchronizationContext.SetSynchronizationContext(oldContext);}
    }
}
