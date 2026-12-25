using DataGrid=System.Windows.Controls.DataGrid;
using DataGridTextColumn=System.Windows.Controls.DataGridTextColumn;
using Pen=System.Windows.Media.Pen;
using Brushes=System.Windows.Media.Brushes;
using Brush=System.Windows.Media.Brush;
using Point=System.Windows.Point;
using ToolTip=System.Windows.Controls.ToolTip;
using Application=System.Windows.Application;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Orfen;

// Shared drawing surface. Samples retain their native units; missing values break the line.
internal sealed class MonitorChart : FrameworkElement
{
    internal sealed record Series(string Name,string Color,(DateTimeOffset Time,double? Value)[] Points);
    internal static class Colors
    {
        internal const string Cpu="MonitoringCpuBrush",Ram="MonitoringRamBrush",Context="MonitoringContextBrush";
        internal const string Speed="MonitoringSpeedBrush",Latency="MonitoringLatencyBrush",KvReuse="MonitoringKvReuseBrush";
        internal const string System="ChartSystemBrush",Model="ChartModelBrush",Orfen="ChartSuccessBrush";
        internal const string Axis="TextBrushBEBEBE",Grid="BorderBrush2D2C37";
    }
    Series[] series=[];
    DateTimeOffset[] times=[];
    double?[][] values=[];
    string unit="",displayUnit="";
    string? note;
    bool requestAxis;
    double maximum=1, divisor=1;
    readonly ToolTip tip=new();
    int inspected=-1;
    bool showSummary;
    internal bool ShowSummary
    {
        get=>showSummary;
        set {showSummary=value;Height=value?UiLayout.ChartDetailHeight:UiLayout.ChartCompactHeight;}
    }
    internal sealed record SummaryRow(string Series,string Last,string Average,string Peak);
    internal DataGrid SummaryTable {get;}=new()
    {
        IsReadOnly=true,AutoGenerateColumns=false,CanUserAddRows=false,CanUserDeleteRows=false,
        CanUserSortColumns=false,CanUserReorderColumns=false,CanUserResizeColumns=false,CanUserResizeRows=false,
        Margin=UiLayout.SectionTopMargin,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility=ScrollBarVisibility.Disabled
    };
    void PrepareSummary()
    {
        if(TryFindResource("MonitoringStaticTable") is Style tableStyle)SummaryTable.Style=tableStyle;
        if(SummaryTable.Columns.Count==0)
        {
            void Column(string header,string path,bool numeric,double width)
            {
                var column=new DataGridTextColumn{Header=header,Binding=new System.Windows.Data.Binding(path),
                    Width=new DataGridLength(width,DataGridLengthUnitType.Star)};
                if(TryFindResource(numeric?"OrfenTableNumericTextStyle":"OrfenTableTextStyle") is Style style)
                    column.ElementStyle=style;
                SummaryTable.Columns.Add(column);
            }
            Column(AppText.Pick("Серия","Series")+" · "+displayUnit,nameof(SummaryRow.Series),false,2);
            Column(AppText.Pick("Посл.","Last"),nameof(SummaryRow.Last),true,1);
            Column(AppText.Pick("Сред.","Average"),nameof(SummaryRow.Average),true,1);
            Column(AppText.Pick("Пик","Peak"),nameof(SummaryRow.Peak),true,1);
        }
    }
    public MonitorChart()
    {
        Height=UiLayout.ChartCompactHeight;MinWidth=120;ClipToBounds=true;
        Loaded+=(_,_)=>{if(TryFindResource("MonitoringChartToolTipStyle") is Style style)tip.Style=style;};
        SummaryTable.Loaded+=(_,_)=>PrepareSummary();
        MouseMove+=(_,e)=>Inspect(e.GetPosition(this));
        MouseLeave+=(_,_)=>ClearInspection();
    }
    internal void SetTime(string u,double? fixedMaximum,string? explanation,params Series[] s)
        =>Set(u,false,fixedMaximum,explanation,s);
    internal void SetRequests(string u,params Series[] s)=>Set(u,true,null,null,s);
    static bool Valid(double? value)=>value is double n&&double.IsFinite(n)&&n>=0;
    void Set(string u,bool requests,double? fixedMaximum,string? explanation,Series[] s)
    {
        bool sameScale=unit==u&&requestAxis==requests;
        unit=u;requestAxis=requests;series=s;note=explanation;
        times=requests?[]:s.SelectMany(x=>x.Points.Select(p=>p.Time)).Distinct().Order().ToArray();
        int count=requests?s.Select(x=>x.Points.Length).DefaultIfEmpty().Max():times.Length;
        values=new double?[s.Length][];
        for(int i=0;i<s.Length;i++)
        {
            values[i]=new double?[count];
            if(requests)
            {
                for(int j=0;j<s[i].Points.Length;j++)values[i][j]=Valid(s[i].Points[j].Value)?s[i].Points[j].Value:null;
            }
            else
            {
                foreach(var p in s[i].Points)
                {
                    int j=Array.BinarySearch(times,p.Time);
                    if(j>=0)values[i][j]=Valid(p.Value)?p.Value:null;
                }
            }
        }
        double peak=values.SelectMany(x=>x).Where(Valid).Select(v=>v!.Value).DefaultIfEmpty(0).Max();
        double target=NiceCeiling(peak);
        if(fixedMaximum is double f&&f>0&&peak<=f)maximum=f;
        else if(sameScale&&maximum>=peak&&maximum>=target&&peak>maximum*0.4) { }
        else maximum=target;
        divisor=u=="ms"&&maximum>=1000?1000:1;
        displayUnit=divisor==1000?"s":u;
        if(showSummary)
        {
            string Format(double value)=>MonitoringNumbers.Read(value,displayUnit,2).Value;
            var summaries=s.Select(item=>
            {
                var v=item.Points.Where(p=>Valid(p.Value)).Select(p=>p.Value!.Value/divisor).ToArray();
                return v.Length==0?new SummaryRow(item.Name,"—","—","—"):
                    new SummaryRow(item.Name,Format(v.Last()),Format(v.Average()),Format(v.Max()));
            }).ToArray();
            if(SummaryTable.Columns.Count>0)SummaryTable.Columns[0].Header=AppText.Pick("Серия","Series")+" · "+displayUnit;
            SummaryTable.ItemsSource=summaries;
        }
        ClearInspection();InvalidateVisual();
    }
    internal static double NiceCeiling(double value)
    {
        if(!double.IsFinite(value)||value<=0)return 1;
        double power=Math.Pow(10,Math.Floor(Math.Log10(value)));
        if(power==0)return value;
        double n=value/power;
        return (n<=1?1:n<=2?2:n<=2.5?2.5:n<=5?5:10)*power;
    }
    static string Number(double n)=>MonitoringNumbers.Number(n,n>=100?0:n>=10?1:2);
    static Brush B(string key)=>Application.Current.TryFindResource(key) as Brush??Brushes.Gray;
    FormattedText Text(string text,Brush brush,double size=UiTypography.Technical)=>new(text,CultureInfo.CurrentCulture,
        System.Windows.FlowDirection.LeftToRight,new Typeface("Segoe UI"),size,brush,VisualTreeHelper.GetDpi(this).PixelsPerDip);
    Rect Plot=>new(UiLayout.ChartAxisWidth,UiLayout.ChartLegendHeight+UiLayout.SectionGap+(note==null?0:UiLayout.ChartLegendHeight),
        Math.Max(1,ActualWidth-UiLayout.ChartAxisWidth-UiLayout.GraphInset),
        Math.Max(1,ActualHeight-UiLayout.ChartLegendHeight-UiLayout.SectionGap-(note==null?0:UiLayout.ChartLegendHeight)-UiLayout.ChartAxisHeight));
    int Count=>values.Length==0?0:values[0].Length;
    double Position(int index)
    {
        if(Count<=1)return .5;
        if(requestAxis)return (double)index/(Count-1);
        double span=(times[^1]-times[0]).TotalSeconds;
        return span<=0?.5:(times[index]-times[0]).TotalSeconds/span;
    }
    Point At(Rect plot,int index,double value)=>new(plot.Left+Position(index)*plot.Width,plot.Bottom-value/maximum*plot.Height);
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if(ActualWidth<UiLayout.ChartAxisWidth+UiLayout.GraphInset+10)return;
        var plot=Plot;var fg=B(Colors.Axis);
        double legendX=0;
        foreach(var s in series)
        {
            var brush=B(s.Color);var label=Text(s.Name,B("NeutralSecondaryBrush"),UiTypography.Control);
            dc.DrawEllipse(brush,null,new Point(legendX+UiLayout.ChartMarkerSize/2,UiLayout.ChartLegendHeight/2),
                UiLayout.ChartMarkerSize/2,UiLayout.ChartMarkerSize/2);
            dc.DrawText(label,new Point(legendX+UiLayout.ChartMarkerSize+4,2));
            legendX+=UiLayout.ChartMarkerSize+4+label.Width+UiLayout.ChartLegendGap;
        }
        if(note!=null)
        {
            var caption=Text(note,fg);caption.MaxTextWidth=Math.Max(1,ActualWidth);caption.Trimming=TextTrimming.CharacterEllipsis;
            dc.DrawText(caption,new Point(0,UiLayout.ChartLegendHeight));
        }
        bool any=values.Any(v=>v.Any(Valid));
        var grid=new Pen(B(Colors.Grid),UiLayout.ChartGridThickness);
        for(int i=0;any&&i<=2;i++)
        {
            double y=plot.Bottom-plot.Height*i/2;
            dc.DrawLine(grid,new Point(plot.Left,y),new Point(plot.Right,y));
            double value=maximum*i/2/divisor;
            var label=Text(value.ToString("0.###",CultureInfo.CurrentCulture),fg);
            dc.DrawText(label,new Point(Math.Max(0,plot.Left-4-label.Width),y-label.Height/2));
        }
        if(!any)
        {
            var empty=Text(AppText.Pick("Нет измерений","No samples"),fg);
            dc.DrawText(empty,new Point(plot.Left+(plot.Width-empty.Width)/2,plot.Top+(plot.Height-empty.Height)/2));
        }
        dc.PushClip(new RectangleGeometry(new Rect(plot.Left-3,plot.Top-3,plot.Width+6,plot.Height+6)));
        for(int i=0;i<series.Length;i++)
        {
            var brush=B(series[i].Color);var pen=new Pen(brush,UiLayout.GraphLineThickness);
            Point? previous=null;
            for(int j=0;j<Count;j++)
            {
                if(values[i][j] is not double v){previous=null;continue;}
                var at=At(plot,j,v);
                if(previous is Point old)dc.DrawLine(pen,old,at);
                else dc.DrawEllipse(brush,null,at,UiLayout.ChartMarkerSize/2,UiLayout.ChartMarkerSize/2);
                previous=at;
            }
        }
        dc.Pop();
        var unitLabel=Text(displayUnit,fg);
        dc.DrawText(unitLabel,new Point(0,plot.Bottom+5));
        if(Count==0)return;
        int ticks=Count==1?1:plot.Width>=180?3:2;
        for(int t=0;t<ticks;t++)
        {
            double fraction=Count==1?.5:(double)t/(ticks-1);
            int index=Count==1?0:(int)Math.Round((Count-1)*fraction);
            string text;
            if(requestAxis)text="#"+(index+1).ToString(CultureInfo.CurrentCulture);
            else
            {
                var time=times[0]+TimeSpan.FromTicks((long)((times[^1]-times[0]).Ticks*fraction));
                text=time.ToLocalTime().ToString((times[^1]-times[0]).TotalHours>=1?"HH:mm":"HH:mm:ss",CultureInfo.CurrentCulture);
            }
            var label=Text(text,fg);
            double x=Math.Clamp(plot.Left+fraction*plot.Width-label.Width/2,plot.Left,Math.Max(plot.Left,plot.Right-label.Width));
            dc.DrawText(label,new Point(x,plot.Bottom+5));
        }
    }
    void ClearInspection()
    {
        inspected=-1;tip.IsOpen=false;ToolTip=null;
    }
    void Inspect(Point mouse)
    {
        var plot=Plot;
        if(!plot.Contains(mouse)||Count==0){ClearInspection();return;}
        double fraction=Math.Clamp((mouse.X-plot.Left)/plot.Width,0,1);
        int index=0;
        if(requestAxis)index=(int)Math.Round(fraction*(Count-1));
        else if(Count>1)
        {
            var target=times[0]+TimeSpan.FromTicks((long)((times[^1]-times[0]).Ticks*fraction));
            index=Array.BinarySearch(times,target);
            if(index<0)
            {
                index=~index;
                if(index>=Count)index=Count-1;
                else if(index>0&&(target-times[index-1])<(times[index]-target))index--;
            }
        }
        if(index==inspected)return;
        inspected=index;
        string heading=requestAxis?AppText.Pick("Запрос ","Request ")+(index+1):times[index].ToLocalTime().ToString("G",CultureInfo.CurrentCulture);
        var lines=new List<string>{heading};
        for(int i=0;i<series.Length;i++)
            lines.Add(series[i].Name+": "+(values[i][index] is double v?Number(v/divisor)+" "+displayUnit:"—"));
        tip.Content=string.Join(Environment.NewLine,lines);
        if(ToolTip!=tip)ToolTip=tip;
    }
}
