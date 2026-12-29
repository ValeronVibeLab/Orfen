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
    public string? ParticipantId { get; set; }
    public string ModelName { get; set; } = string.Empty;
    /// <summary>Resolved participant label captured when the measurement was recorded.</summary>
    public string? ParticipantDisplayName { get; set; }
    public string? ModelSize { get; set; }
    public string? Quantization { get; set; }
    public int? InputTokens { get; set; }
    public int? OutputTokens { get; set; }
    public int? CachedTokens { get; set; }
    public int? CacheWriteTokens { get; set; }
    // Reasoning tokens are already part of OutputTokens; keep this as a subset metric.
    public int? ReasoningTokens { get; set; }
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
    static string TokenCount(int value)=>value.ToString(CultureInfo.InvariantCulture);
    static string MeasurementKey(ModelResponseMeasurement value)=>string.IsNullOrWhiteSpace(value.ParticipantId)
        ?value.ModelKey:value.ParticipantId+"\u001f"+value.ModelKey;

    public static string? FormatMessage(ModelResponseMeasurement? measurement)
    {
        if(measurement==null)return null;
        var values=new List<string>();
        if(measurement.InputTokens is int input)values.Add($"{AppText.Pick("Вход","Input")} {TokenCount(input)}");
        if(measurement.OutputTokens is int output)values.Add($"{AppText.Pick("Выход","Output")} {TokenCount(output)}");
        if(measurement.CachedTokens is int cached&&cached>0)values.Add($"{AppText.Pick("Кеш","Cache")} {TokenCount(cached)}");
        if(measurement.CacheWriteTokens is int written&&written>0)values.Add($"{AppText.Pick("Запись","Write")} {TokenCount(written)}");
        if(measurement.ReasoningTokens is int reasoning&&reasoning>0)values.Add($"{AppText.Pick("Рассуждение","Reasoning")} {TokenCount(reasoning)}");
        if(values.Count==0)return null;
        string transport=measurement.ModelKey.StartsWith("openai:",StringComparison.OrdinalIgnoreCase)?"API":
            string.IsNullOrWhiteSpace(measurement.ModelKey)?AppText.Pick("Модель","Model"):"GGUF";
        string? display=ChatAttribution.ParticipantDisplayLabel(measurement.ParticipantDisplayName,measurement.ModelName);
        return (string.IsNullOrWhiteSpace(display)?transport:display+" · "+transport)+" · "+string.Join(" · ",values);
    }

    public static string? FormatMessageDetails(ModelResponseMeasurement? measurement)=>
        measurement==null?null:Format([measurement]);

    public static string? FormatConversationSummary(IReadOnlyCollection<ModelResponseMeasurement> measurements)
    {
        if(measurements.Count==0)return null;
        bool disambiguateParticipants=measurements.Where(x=>!string.IsNullOrWhiteSpace(x.ParticipantId))
            .GroupBy(x=>x.ModelKey,StringComparer.OrdinalIgnoreCase)
            .Any(group=>group.Select(x=>x.ParticipantId).Distinct(StringComparer.OrdinalIgnoreCase).Count()>1);
        var groups=measurements.GroupBy(MeasurementKey,StringComparer.OrdinalIgnoreCase);
        var parts=new List<string>();
        foreach(var group in groups)
        {
            var entries=group.ToArray();var values=new List<string>();
            // A total is shown only when every response in that transport supplied it.
            if(entries.All(x=>x.InputTokens.HasValue))values.Add($"{AppText.Pick("вход","input")} {entries.Sum(x=>x.InputTokens!.Value):N0}");
            if(entries.All(x=>x.OutputTokens.HasValue))values.Add($"{AppText.Pick("выход","output")} {entries.Sum(x=>x.OutputTokens!.Value):N0}");
            if(entries.All(x=>x.CachedTokens.HasValue))values.Add($"{AppText.Pick("кеш (в составе входа)","cached (included in input)")} {entries.Sum(x=>x.CachedTokens!.Value):N0}");
            if(entries.All(x=>x.ReasoningTokens.HasValue))values.Add($"{AppText.Pick("рассуждение (в составе выхода)","reasoning (included in output)")} {entries.Sum(x=>x.ReasoningTokens!.Value):N0}");
            if(values.Count>0)
            {
                var first=entries[0];
                string transport=first.ModelKey.StartsWith("openai:",StringComparison.OrdinalIgnoreCase)?"API":
                    string.IsNullOrWhiteSpace(first.ModelKey)?AppText.Pick("Модель","Model"):"GGUF";
                string? display=ChatAttribution.ParticipantDisplayLabel(first.ParticipantDisplayName,first.ModelName);
                if(disambiguateParticipants&&string.IsNullOrWhiteSpace(first.ParticipantDisplayName)&&!string.IsNullOrWhiteSpace(first.ParticipantId))
                    display=string.IsNullOrWhiteSpace(display)?first.ParticipantId:display+" · "+first.ParticipantId;
                parts.Add((string.IsNullOrWhiteSpace(display)?transport:display+" · "+transport)+" · "+string.Join(" · ",values));
            }
        }
        return parts.Count==0?null:string.Join(" | ",parts);
    }

    public static string? Format(IReadOnlyCollection<ModelResponseMeasurement> measurements)
    {
        var completed = measurements.ToArray();
        if (completed.Length == 0) return null;

        var result = new StringBuilder();
        bool disambiguateParticipants=completed.Where(x=>!string.IsNullOrWhiteSpace(x.ParticipantId))
            .GroupBy(x=>x.ModelKey,StringComparer.OrdinalIgnoreCase)
            .Any(group=>group.Select(x=>x.ParticipantId).Distinct(StringComparer.OrdinalIgnoreCase).Count()>1);
        if(completed.Select(MeasurementKey).Distinct(StringComparer.OrdinalIgnoreCase).Count()>1)
        {
            result.AppendLine(AppText.Pick("Итого по диалогу","Conversation total"));
            if(completed.All(x=>x.InputTokens.HasValue))
                result.AppendLine($"{AppText.Pick("Входные токены","Input tokens")}: {completed.Sum(x=>x.InputTokens!.Value):N0}");
            if(completed.All(x=>x.OutputTokens.HasValue))
                result.AppendLine($"{AppText.Pick("Выходные токены","Output tokens")}: {completed.Sum(x=>x.OutputTokens!.Value):N0}");
        }
        foreach (var group in completed.GroupBy(MeasurementKey, StringComparer.OrdinalIgnoreCase))
        {
            var entries = group.ToArray();
            var first = entries[0];
            if (result.Length > 0) result.AppendLine().AppendLine();
            result.AppendLine("---").AppendLine().AppendLine(AppText.Pick("Статистика Orfen","Orfen Statistics")).AppendLine();
            var model = ChatAttribution.ParticipantDisplayLabel(first.ParticipantDisplayName,first.ModelName)??first.ModelName;
            if (!string.IsNullOrWhiteSpace(first.ModelSize)) model += $" · {first.ModelSize}";
            if (!string.IsNullOrWhiteSpace(first.Quantization)) model += $" · {first.Quantization}";
            if(string.IsNullOrWhiteSpace(first.ParticipantDisplayName)&&disambiguateParticipants&&!string.IsNullOrWhiteSpace(first.ParticipantId))model+=$" · {first.ParticipantId}";
            result.AppendLine($"{AppText.Pick("Модель","Model")}: {model}").AppendLine();
            result.AppendLine($"{AppText.Pick("Ответов модели","Model responses")}: {entries.Length:N0}");
            if (entries.All(x => x.InputTokens.HasValue)) result.AppendLine($"{AppText.Pick("Обработано входных токенов","Input tokens processed")}: {entries.Sum(x => x.InputTokens!.Value):N0}");
            if (entries.All(x => x.OutputTokens.HasValue)) result.AppendLine($"{AppText.Pick("Сгенерировано выходных токенов","Output tokens generated")}: {entries.Sum(x => x.OutputTokens!.Value):N0}");
            if(entries.All(x=>x.CachedTokens.HasValue))result.AppendLine($"{AppText.Pick("Кешированные токены (в составе входа)","Cached tokens (included in input)")}: {entries.Sum(x=>x.CachedTokens!.Value):N0}");
            if(entries.All(x=>x.CacheWriteTokens.HasValue))result.AppendLine($"{AppText.Pick("Запись в кеш (в составе входа)","Cache write tokens (included in input)")}: {entries.Sum(x=>x.CacheWriteTokens!.Value):N0}");
            if(entries.All(x=>x.ReasoningTokens.HasValue))result.AppendLine($"{AppText.Pick("Токены рассуждения (в составе выхода)","Reasoning tokens (included in output)")}: {entries.Sum(x=>x.ReasoningTokens!.Value):N0}");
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
