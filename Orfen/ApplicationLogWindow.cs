using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using RichTextBox=System.Windows.Controls.RichTextBox;
using FontFamily=System.Windows.Media.FontFamily;

namespace Orfen;

internal sealed record ApplicationLogEntry(DateTimeOffset Time,string Source,string Level,string Text);

// Transient events for the existing viewer. Nothing is written to a new log.
internal static class LiveApplicationEvents
{
    internal sealed class TextStream(string kind)
    {
        readonly StringBuilder pending=new();
        readonly System.Diagnostics.Stopwatch clock=System.Diagnostics.Stopwatch.StartNew();
        internal void Append(string? text)
        {
            pending.Append(text);
            // Emit complete lines only so split credentials are redacted together.
            if(text==null||!text.Contains('\n')||(clock.ElapsedMilliseconds<500&&pending.Length<8192))return;
            var value=pending.ToString();
            var end=value.LastIndexOf('\n');
            if(end>=0&&(clock.ElapsedMilliseconds>=500||pending.Length>=8192))
            {
                Add(kind,value[..(end+1)]);pending.Remove(0,end+1);clock.Restart();
            }
        }
        internal void Flush(){if(pending.Length==0)return;Add(kind,pending.ToString());pending.Clear();clock.Restart();}
    }
    static readonly object Gate=new();
    static readonly Queue<(long Id,ApplicationLogEntry Entry)> Entries=new();
    static long sequence;
    internal static readonly System.Threading.AsyncLocal<string?> Model=new();
    internal static void Add(string kind,string? text,string level="INFO",string? model=null)
    {
        if(string.IsNullOrEmpty(text))return;
        try
        {
            var (safe,_)=ContextInspector.Sanitize(new {text});
            var clean=safe?["text"]?.GetValue<string>()??"[REDACTED]";
            clean=Regex.Replace(clean,@"(?i)\b(?:sk-[a-z0-9_-]{12,}|gh[pousr]_[a-z0-9_]{15,}|Bearer\s+\S+)","[REDACTED]");
            lock(Gate)
            {
                Entries.Enqueue((++sequence,new(DateTimeOffset.Now,$"{kind} · {model??Model.Value??"Orfen"}",level,clean)));
                while(Entries.Count>1200)Entries.Dequeue();
            }
        }
        catch { /* Diagnostics must not interrupt generation. */ }
    }
    internal static ApplicationLogEntry[] Since(ref long cursor)
    {
        lock(Gate)
        {
            var last=cursor;
            var result=Entries.Where(x=>x.Id>last).Select(x=>x.Entry).ToArray();
            cursor=sequence;return result;
        }
    }
    internal static void Clear(){lock(Gate){Entries.Clear();sequence=0;}}
    internal static void Data(string kind,object value)
    {
        try { var (safe,_)=ContextInspector.Sanitize(value);Add(kind,ContextInspector.SerializeReadableJson(safe)); }
        catch { }
    }
}

internal sealed class ApplicationLogFeed
{
    sealed class SourceState(string path,string label)
    {
        internal readonly string Path=path,Label=label;
        internal long Position;
        internal string Pending="";
        internal DateTimeOffset? LastTime;
        internal bool Started;
    }
    const int InitialBytes=256*1024;
    const int UpdateBytes=256*1024;
    static readonly Regex SecretWords=new(@"(?i)\b(?:api[_ -]?key|password|passwd|secret|authorization|bearer|credential|private[_ -]?key)\b",RegexOptions.Compiled|RegexOptions.CultureInvariant);
    static readonly Regex QuerySecrets=new(@"(?i)([?&](?:key|token|password|secret|access_token|api_key)=)[^&\s]+",RegexOptions.Compiled|RegexOptions.CultureInvariant);
    readonly SourceState[] sources;
    internal ApplicationLogFeed(params (string Path,string Label)[] paths)=>sources=paths.Select(p=>new SourceState(p.Path,p.Label)).ToArray();

    internal IReadOnlyList<ApplicationLogEntry> Poll()
    {
        var found=new List<(ApplicationLogEntry Entry,int Source,int Order)>();
        for(int source=0;source<sources.Length;source++)
        {
            var state=sources[source];
            try
            {
                if(!File.Exists(state.Path))continue;
                using var stream=new FileStream(state.Path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                if(stream.Length<state.Position){state.Position=0;state.Pending="";state.LastTime=null;}
                var skipPartial=false;
                if(!state.Started)
                {
                    state.Started=true;
                    state.Position=Math.Max(0,stream.Length-InitialBytes);
                    skipPartial=state.Position>0;
                }
                if(stream.Length-state.Position>UpdateBytes)
                {
                    state.Position=stream.Length-UpdateBytes;
                    state.Pending="";
                    skipPartial=true;
                }
                stream.Seek(state.Position,SeekOrigin.Begin);
                var start=state.Position;
                using var reader=new StreamReader(stream,Encoding.UTF8,true,leaveOpen:true);
                var chunk=reader.ReadToEnd();state.Position=stream.Position;
                if(chunk.Length==0)continue;
                var combined=state.Pending+chunk;
                if(skipPartial&&start>0)
                {
                    var firstBreak=combined.IndexOf('\n');
                    if(firstBreak<0)continue;
                    combined=combined[(firstBreak+1)..];
                }
                var lastBreak=combined.LastIndexOf('\n');
                if(lastBreak<0){state.Pending=combined;continue;}
                state.Pending=combined[(lastBreak+1)..];
                var lines=combined[..lastBreak].Split('\n');
                for(int order=0;order<lines.Length;order++)
                {
                    var line=lines[order].TrimEnd('\r');
                    if(line.Length==0)continue;
                    var entry=Parse(line,state);
                    found.Add((entry,source,order));
                }
            }
            catch(IOException) { }
            catch(UnauthorizedAccessException) { }
        }
        return found.OrderBy(x=>x.Entry.Time).ThenBy(x=>x.Source).ThenBy(x=>x.Order).Select(x=>x.Entry).ToArray();
    }
    internal void Reset(){foreach(var state in sources){state.Position=0;state.Pending="";state.LastTime=null;state.Started=true;}}

    static ApplicationLogEntry Parse(string line,SourceState state)
    {
        DateTimeOffset time;
        string text=line;
        var divider=line.IndexOf(" | ",StringComparison.Ordinal);
        if(divider>0&&DateTimeOffset.TryParseExact(line[..divider],"yyyy-MM-dd HH:mm:ss.fff",CultureInfo.InvariantCulture,DateTimeStyles.AssumeLocal,out var laboratoryTime))
        {time=laboratoryTime;text=line[(divider+3)..];}
        else
        {
            var space=line.IndexOf(' ');
            if(space>0&&DateTimeOffset.TryParse(line[..space],CultureInfo.InvariantCulture,DateTimeStyles.None,out var applicationTime))
            {time=applicationTime;text=line[(space+1)..];}
            else time=state.LastTime??DateTimeOffset.Now;
        }
        state.LastTime=time;
        var level=DiagnosticLevels.Parse(ref text);
        text=LaboratoryOperationDiagnostics.Redact(text)??string.Empty;
        text=QuerySecrets.Replace(text,"$1[REDACTED]");
        if(SecretWords.IsMatch(text))text="[REDACTED]";
        return new(time,state.Label,level,text);
    }
}

internal sealed class ApplicationLogWindow : Window
{
    const int MaxEntries=1200;
    readonly ApplicationLogFeed feed;
    readonly RichTextBox view=new();
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(500)};
    long eventCursor;

    internal ApplicationLogWindow():this(new ApplicationLogFeed((AppDiagnostics.LogPath,AppText.Pick("Приложение","App")),
        (LaboratoryDiagnostics.LogPath,AppText.Pick("Лаборатория","Laboratory")))){}
    internal ApplicationLogWindow(ApplicationLogFeed feed)
    {
        this.feed=feed;
        Title=AppText.Pick("Логи","Logs");Width=850;Height=560;MinWidth=520;MinHeight=300;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        view.IsReadOnly=true;view.IsUndoEnabled=false;view.IsDocumentEnabled=true;
        view.FontFamily=new FontFamily("Consolas");view.FontSize=12;
        view.Background=OrfenPalette.Get("InputBrush");view.Foreground=OrfenPalette.Get("TextBrushC8C8C8");
        view.BorderThickness=new Thickness(0);view.Padding=new Thickness(8);
        view.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;view.HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled;
        view.Document.PagePadding=new Thickness(0);
        var footer=new System.Windows.Controls.Button{Content=AppText.Pick("Удалить логи","Delete logs"),Width=112,MinWidth=0,
            Foreground=OrfenPalette.Get("TextBrushC79B68"),
            HorizontalAlignment=System.Windows.HorizontalAlignment.Right,Margin=new Thickness(0,8,0,0)};
        footer.Click+=DeleteLogs_Click;
        var layout=new Grid();layout.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
        layout.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        Grid.SetRow(view,0);Grid.SetRow(footer,1);layout.Children.Add(view);layout.Children.Add(footer);
        Content=new Border{Margin=UiLayout.AuxiliaryContentPadding,Child=layout};
        OrfenAuxiliaryTheme.Apply(this,true);
        footer.Style=TryFindResource("OrfenButtonBaseStyle") as Style;
        timer.Tick+=(_,_)=>Refresh();
        Loaded+=(_,_)=>StartHostedUpdates();
        Closed+=(_,_)=>StopHostedUpdates();
    }

    internal UIElement DetachHostedContent()
    {
        return OrfenAuxiliaryTheme.DetachHostedBody(this);
    }
    internal void StartHostedUpdates(){Refresh();timer.Start();}
    internal void StopHostedUpdates()=>timer.Stop();
    Window DialogOwner=>Window.GetWindow(view)??this;

    void DeleteLogs_Click(object? sender,RoutedEventArgs e)
    {
        if(!OrfenDialog.Confirm(DialogOwner,AppText.Pick("Удалить логи","Delete logs"),
            AppText.Pick("Удалить файлы логов безвозвратно?","Permanently delete log files?"),
            AppText.Pick("Будут удалены накопленные диагностические журналы Orfen. История диалогов, архив операций, память и настройки останутся без изменений.",
                "Accumulated Orfen diagnostic log files will be permanently deleted. Chat history, operation archives, memory and settings will remain unchanged."),
            AppText.Pick("Удалить логи","Delete logs"),AppText.Pick("Отмена","Cancel")))return;
        try
        {
            foreach(var path in new[]{AppDiagnostics.LogPath,LaboratoryDiagnostics.LogPath}.Distinct(StringComparer.OrdinalIgnoreCase))
                if(File.Exists(path))File.Delete(path);
            feed.Reset();LiveApplicationEvents.Clear();eventCursor=0;view.Document.Blocks.Clear();
        }
        catch(Exception error)
        {
            OrfenDialog.Show(DialogOwner,AppText.Pick("Логи","Logs"),AppText.Pick("Не удалось удалить логи","Could not delete logs"),error.Message,OrfenDialogKind.Error);
        }
    }

    static ScrollViewer? FindScroll(DependencyObject root)
    {
        if(root is ScrollViewer scroll)return scroll;
        for(var i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            if(FindScroll(VisualTreeHelper.GetChild(root,i)) is { } result)return result;
        return null;
    }
    static Paragraph FormatEntry(ApplicationLogEntry row)
    {
        var muted=OrfenPalette.Get("TextBrush8F8F8F");
        var normal=OrfenPalette.Get("TextBrushC8C8C8");
        var ink=OrfenPalette.Get(row.Level switch{"ERROR"=>"StatusErrorBrush","WARN"=>"StatusWarningBrush","TRACE"=>"NeutralDisabledBrush","DEBUG"=>"NeutralTextBrush",_=>"NeutralTextBrush"});
        var paragraph=new Paragraph{Margin=new Thickness(0),Foreground=normal};
        var source=row.Source;
        var text=row.Text;
        var modelSeparator=source.IndexOf(" · ",StringComparison.Ordinal);
        if(modelSeparator>=0)
        {
            var model=source[(modelSeparator+3)..];source=source[..modelSeparator];
            text=$"[{model}] {text}";
        }
        var continuation=Regex.IsMatch(text,@"^\s*(?:at\s|---\s|--->|\S*Exception:)",RegexOptions.CultureInvariant);
        if(continuation)
            paragraph.Inlines.Add(new Run(new string(' ',46)));
        else
        {
            paragraph.Inlines.Add(new Run($"{row.Time:yyyy-MM-dd HH:mm:ss.fff}  "){Foreground=muted});
            paragraph.Inlines.Add(new Run($"{row.Level,-5}  "){Foreground=ink});
            paragraph.Inlines.Add(new Run($"{source,-12}  "){Foreground=muted});
        }
        // Keep the event text intact. Tint parameter names without changing their values.
        var position=0;
        foreach(Match match in Regex.Matches(text,@"(?<!\S)[A-Za-z_][\w.-]*(?==|\s*:\s)",RegexOptions.CultureInvariant))
        {
            if(match.Index>position)paragraph.Inlines.Add(new Run(text[position..match.Index]));
            paragraph.Inlines.Add(new Run(match.Value){Foreground=ink});
            position=match.Index+match.Length;
        }
        if(position<text.Length)paragraph.Inlines.Add(new Run(text[position..]));
        return paragraph;
    }
    void Refresh()
    {
        var rows=feed.Poll().Concat(LiveApplicationEvents.Since(ref eventCursor)).OrderBy(x=>x.Time).ToArray();if(rows.Length==0)return;
        var scroll=FindScroll(view);
        var follow=scroll==null||scroll.VerticalOffset+scroll.ViewportHeight>=scroll.ExtentHeight-20;
        foreach(var row in rows.TakeLast(MaxEntries))
        {
            view.Document.Blocks.Add(FormatEntry(row));
        }
        while(view.Document.Blocks.Count>MaxEntries)view.Document.Blocks.Remove(view.Document.Blocks.FirstBlock!);
        if(follow)view.ScrollToEnd();
    }
}
