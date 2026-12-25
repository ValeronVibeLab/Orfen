using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using ProgressBar=System.Windows.Controls.ProgressBar;

namespace Orfen;

// Display formatting only. Measurements and exported values retain their original units.
internal readonly record struct MetricReading(string Value,string Unit="")
{
    internal string Display=>Value=="—"||Unit.Length==0?Value:Value+" "+Unit;
}
internal static class MonitoringNumbers
{
    static CultureInfo Culture=>CultureInfo.GetCultureInfo(AppText.IsEnglish?"en-US":"ru-RU");
    internal static string Number(double? value,int digits=1)=>value is double n&&double.IsFinite(n)
        ?n.ToString("N"+digits,Culture):"—";
    internal static MetricReading Read(double? value,string unit="",int digits=1,bool estimated=false)
    {
        if(value is not double n||!double.IsFinite(n))return new("—");
        if(unit=="ms"&&n>=1000){n/=1000;unit="s";digits=2;}
        else if(unit=="ms"&&n>=1)digits=0;
        return new((estimated?"≈ ":"")+Number(n,digits),unit);
    }
    internal static MetricReading Read(Measurement value,string unit="",int digits=1)
        =>Read(value.Value,unit,digits,value.Quality==MeasurementQuality.Estimated);
    internal static string Duration(TimeSpan elapsed)=>$"{(long)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";
    internal static MetricReading Memory(double? bytes)=>Read(bytes/1073741824.0,"GiB");
    internal static MetricReading MemoryRatio(double? used,double? total) => used==null&&total==null?new("—"):new(Number(used/1073741824.0)+" / "+Number(total/1073741824.0),"GiB");
    internal static MetricReading Ratio(double? numerator,double? denominator,string unit="")
        =>new(Number(numerator,0)+" / "+Number(denominator,0),unit);
}

internal sealed class MetricHeadline : StackPanel
{
    readonly TextBlock title;
    readonly System.Windows.Documents.Run number=new(),unit=new();
    readonly MetricProgress? progress;
    System.Windows.Media.Brush? categoryColor;

    internal MetricHeadline(ResourceDictionary styles,string title,string? caption=null,bool withProgress=false)
    {
        this.title=new TextBlock{Text=title,Style=(Style)styles["MonitoringMetricLabel"]};
        Children.Add(this.title);
        var line=new Grid{Height=UiLayout.ButtonHeight};
        line.ColumnDefinitions.Add(new ColumnDefinition());
        var text=new TextBlock{Style=(Style)styles["MonitoringMetricValue"]};
        unit.Style=(Style)styles["MonitoringMetricUnit"];
        text.Inlines.Add(number);text.Inlines.Add(unit);line.Children.Add(text);
        if(withProgress)
        {
            line.ColumnDefinitions.Add(new ColumnDefinition());
            progress=new MetricProgress(styles){VerticalAlignment=VerticalAlignment.Center};
            Grid.SetColumn(progress,1);line.Children.Add(progress);
        }
        Children.Add(line);
        Children.Add(new TextBlock{Text=caption??"",Style=(Style)styles["MonitoringMetricCaption"]});
        Set(new("—"));
    }
    internal void Set(MetricReading value)
    {
        if(number.Text!=value.Value)number.Text=value.Value;
        if(unit.Text!=(value.Unit.Length==0?"":" "+value.Unit))unit.Text=value.Unit.Length==0?"":" "+value.Unit;
        UpdateNumberColor();
        ToolTip=value.Display;
    }
    internal void SetProgress(Measurement value)=>progress?.Set(value);
    internal void SetCategoryColor(System.Windows.Media.Brush color)
    {
        categoryColor=color;
        UpdateNumberColor();
        progress?.SetCategoryColor(color);
    }
    void UpdateNumberColor()=>number.Foreground=number.Text=="—"
        ?System.Windows.Application.Current.FindResource("NeutralSecondaryBrush") as System.Windows.Media.Brush
        :categoryColor??System.Windows.Application.Current.FindResource("TextBrushE0E0E0") as System.Windows.Media.Brush;
}
internal sealed class MetricRow : Grid
{
    readonly TextBlock label;
    readonly TextBlock value=new();
    System.Windows.Media.Brush? categoryColor;
    internal MetricRow(ResourceDictionary styles,string title)
    {
        Height=UiLayout.CompactButtonHeight;
        ColumnDefinitions.Add(new ColumnDefinition());
        ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(UiLayout.MetricValueWidth)});
        label=new TextBlock{Text=title,Style=(Style)styles["MonitoringMetricLabel"],ToolTip=title};
        Children.Add(label);value.Style=(Style)styles["MonitoringMetricRowValue"];
        SetColumn(value,1);Children.Add(value);Set(new("—"));
    }
    internal void Set(MetricReading reading)
    {
        if(value.Text!=reading.Display)value.Text=reading.Display;
        UpdateValueColor();
        value.ToolTip=reading.Display;
    }
    internal void SetCategoryColor(System.Windows.Media.Brush color)
    {
        categoryColor=color;
        UpdateValueColor();
    }
    void UpdateValueColor()=>value.Foreground=categoryColor!=null&&value.Text!="—"
        ?categoryColor
        :System.Windows.Application.Current.FindResource("TextBrushD0D0D0") as System.Windows.Media.Brush;
}

internal sealed class MetricProgress : ProgressBar
{
    System.Windows.Media.Brush? categoryColor;
    bool hasMeasurement;
    internal MetricProgress(ResourceDictionary styles)
    {
        Style=(Style)styles["MonitoringMetricProgress"];Minimum=0;Maximum=100;
    }
    internal void Set(Measurement measurement)
    {
        var value=measurement.Value;
        hasMeasurement=value is double&&double.IsFinite(value.Value);
        Value=hasMeasurement?Math.Clamp(value!.Value,0,100):0;
        UpdateForeground();
        ToolTip=MonitoringNumbers.Read(measurement,"%",2).Display;
    }
    internal void SetCategoryColor(System.Windows.Media.Brush color)
    {
        categoryColor=color;
        UpdateForeground();
    }
    void UpdateForeground()=>Foreground=hasMeasurement&&categoryColor!=null
        ?categoryColor
        :System.Windows.Application.Current.FindResource("NeutralDisabledBrush") as System.Windows.Media.Brush;
}

internal sealed class MetricGroup : StackPanel
{
    readonly List<MetricHeadline> headlines=[];
    readonly List<MetricRow> rows=[];
    internal MetricGroup(ResourceDictionary styles,(string Title,string? Caption)[] primary,string[] secondary,bool withProgress=false)
    {
        if(primary.Length>0)
        {
            var grid=new Grid();
            for(int i=0;i<primary.Length;i++)grid.ColumnDefinitions.Add(new ColumnDefinition());
            for(int i=0;i<primary.Length;i++)
            {
                var h=new MetricHeadline(styles,primary[i].Title,primary[i].Caption,withProgress&&i==0);
                if(i>0)h.Margin=UiLayout.HorizontalInset;
                Grid.SetColumn(h,i);grid.Children.Add(h);headlines.Add(h);
            }
            Children.Add(grid);
        }
        foreach(var title in secondary){var row=new MetricRow(styles,title);rows.Add(row);Children.Add(row);}
    }
    internal void Set(MetricReading[] primary,params MetricReading[] secondary)
    {
        for(int i=0;i<headlines.Count;i++)headlines[i].Set(primary[i]);
        for(int i=0;i<rows.Count;i++)rows[i].Set(secondary[i]);
    }
    internal void SetProgress(Measurement value){if(headlines.Count>0)headlines[0].SetProgress(value);}
    internal void SetCategoryColors(string?[] primary,string?[] secondary)
    {
        for(int i=0;i<Math.Min(primary.Length,headlines.Count);i++)
            if(primary[i] is { } key&&TryFindResource(key) is System.Windows.Media.Brush brush)headlines[i].SetCategoryColor(brush);
        for(int i=0;i<Math.Min(secondary.Length,rows.Count);i++)
            if(secondary[i] is { } key&&TryFindResource(key) is System.Windows.Media.Brush brush)rows[i].SetCategoryColor(brush);
    }
}
