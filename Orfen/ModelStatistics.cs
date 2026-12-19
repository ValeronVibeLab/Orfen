using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Orfen;

public sealed class ModelResponseMeasurement
{
    public int MetricsVersion {get;set;}
    public int? PeakContextTokens {get;set;}
    public double? PrefillSeconds {get;set;}
    public double? DecodeSeconds {get;set;}
    public double? TaskSeconds {get;set;}
    public Guid MessageId { get; set; }
    public string ModelKey { get; set; } = string.Empty;
    public string ModelName { get; set; } = string.Empty;
    public string? ModelSize { get; set; }
    public string? Quantization { get; set; }
    public int? InputTokens { get; set; }
    public int? OutputTokens { get; set; }
    public int? ContextTokens { get; set; }
    public int ContextWindow { get; set; }
    public double? TimeToFirstTokenSeconds { get; set; }
    public double? GenerationSeconds { get; set; }
    public DateTime RecordedAt { get; set; } = DateTime.UtcNow;
}

public static class ModelIdentity
{
    static readonly Regex SizePattern = new(@"(?<!\d)(\d+(?:[.,]\d+)?)B\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex QuantPattern = new(@"\b(Q\d+(?:_[A-Z]+(?:_[A-Z])?)?)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static (string Key, string Name, string? Size, string? Quantization) FromPath(string path)
    {
        if(path.StartsWith("openai:",StringComparison.OrdinalIgnoreCase))
        {
            var model=path["openai:".Length..];
            return ("openai:"+model,model,null,null);
        }
        var name = Path.GetFileNameWithoutExtension(path);
        var size = SizePattern.Match(name) is { Success: true } sizeMatch ? sizeMatch.Groups[1].Value.ToUpperInvariant() : null;
        var quantization = QuantPattern.Match(name) is { Success: true } quantMatch ? quantMatch.Groups[1].Value.ToUpperInvariant() : null;
        return (Path.GetFullPath(path), name, size, quantization);
    }
}

public static class ChatStatisticsFormatter
{
    public static string? Format(IReadOnlyCollection<ModelResponseMeasurement> measurements)
    {
        var completed = measurements.ToArray();
        if (completed.Length == 0) return null;

        var result = new StringBuilder();
        foreach (var group in completed.GroupBy(x => x.ModelKey, StringComparer.OrdinalIgnoreCase))
        {
            var entries = group.ToArray();
            var first = entries[0];
            if (result.Length > 0) result.AppendLine().AppendLine();
            result.AppendLine("---").AppendLine().AppendLine(AppText.Pick("Статистика Orfen","Orfen Statistics")).AppendLine();
            var model = first.ModelName;
            if (!string.IsNullOrWhiteSpace(first.ModelSize)) model += $" · {first.ModelSize}";
            if (!string.IsNullOrWhiteSpace(first.Quantization)) model += $" · {first.Quantization}";
            result.AppendLine($"{AppText.Pick("Модель","Model")}: {model}").AppendLine();
            result.AppendLine($"{AppText.Pick("Ответов модели","Model responses")}: {entries.Length:N0}");
            var input = entries.Where(x => x.InputTokens.HasValue).Sum(x => x.InputTokens!.Value);
            if (entries.Any(x => x.InputTokens.HasValue)) result.AppendLine($"{AppText.Pick("Обработано входных токенов","Input tokens processed")}: {input:N0}");
            var outputEntries = entries.Where(x => x.OutputTokens.HasValue).ToArray();
            var output = outputEntries.Sum(x => x.OutputTokens!.Value);
            if (outputEntries.Length > 0) result.AppendLine($"{AppText.Pick("Сгенерировано выходных токенов","Output tokens generated")}: {output:N0}");
            var timed = entries.Where(x => x.MetricsVersion>=2 && x.DecodeSeconds is > 0 && x.OutputTokens is > 0).ToArray();
            var duration = timed.Sum(x => x.DecodeSeconds!.Value);
            var timedOutput = timed.Sum(x => x.OutputTokens!.Value);
            if (duration > 0 && timedOutput > 0) result.AppendLine($"{AppText.Pick("Средняя скорость генерации","Average generation speed")}: {FormatNumber(timedOutput / duration)} {AppText.Pick("токена/с","tok/s")}");
            var ttft = entries.Where(x => x.TimeToFirstTokenSeconds is >= 0).Select(x => x.TimeToFirstTokenSeconds!.Value).ToArray();
            if (ttft.Length > 0) result.AppendLine($"{AppText.Pick("Среднее время до первого токена","Average time to first token")}: {FormatNumber(ttft.Average())} {AppText.Pick("с","s")}");
            if(entries.Any(x=>x.MetricsVersion<2))result.AppendLine(AppText.Pick("Часть записей использует прежние неполные измерения.","Some records use legacy, incomplete measurements."));
            var prefill=entries.Where(x=>x.MetricsVersion>=2&&x.PrefillSeconds.HasValue).Sum(x=>x.PrefillSeconds!.Value);
            if(prefill>0)result.AppendLine($"{AppText.Pick("Обработка входа","Prefill")}: {FormatDuration(TimeSpan.FromSeconds(prefill))}");
            var allTimedDuration = entries.Where(x=>x.MetricsVersion>=2&&x.TaskSeconds is >0).Sum(x=>x.TaskSeconds!.Value);
            if (allTimedDuration > 0) result.AppendLine($"{AppText.Pick("Полное время задач","Total task time")}: {FormatDuration(TimeSpan.FromSeconds(allTimedDuration))}");
            var contexts = entries.Where(x => x.MetricsVersion>=2&&x.PeakContextTokens.HasValue).ToArray();
            if (contexts.Length > 0)
            {
                var maximum = contexts.Max(x => x.PeakContextTokens!.Value);
                var window = contexts.Max(x => x.ContextWindow);
                result.AppendLine($"{AppText.Pick("Максимальное использование контекста","Peak context usage")}: {maximum:N0} / {window:N0} {AppText.Pick("токенов","tokens")}");
            }
            result.AppendLine().Append("---");
        }
        return result.ToString();
    }

    static string FormatNumber(double value) => value.ToString("0.0", CultureInfo.GetCultureInfo(AppText.IsEnglish ? "en-US" : "ru-RU"));
    static string FormatDuration(TimeSpan value) => AppText.IsEnglish
        ? (value.TotalHours >= 1 ? $"{(int)value.TotalHours} h {value.Minutes} m {value.Seconds} s" : value.TotalMinutes >= 1 ? $"{value.Minutes} m {value.Seconds} s" : $"{Math.Max(1, value.Seconds)} s")
        : (value.TotalHours >= 1 ? $"{(int)value.TotalHours} ч {value.Minutes} мин {value.Seconds} с" : value.TotalMinutes >= 1 ? $"{value.Minutes} мин {value.Seconds} с" : $"{Math.Max(1, value.Seconds)} с");
}
