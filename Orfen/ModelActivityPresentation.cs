namespace Orfen;

public enum ModelActivityPhase
{
    NotConnected,
    NotLoaded,
    Connecting,
    Loading,
    Disconnecting,
    Unloading,
    Ready,
    NotParticipating,
    Queued,
    PreparingContext,
    Processing,
    Planning,
    Thinking,
    Generating,
    RunningTools,
    Stopping,
    Error
}

internal static class ModelActivityPresentation
{
    internal static string Label(ModelActivityPhase phase)=>phase switch
    {
        ModelActivityPhase.NotConnected=>AppText.Pick("Не подключена","Not connected"),
        ModelActivityPhase.NotLoaded=>AppText.Pick("Не загружена","Not loaded"),
        ModelActivityPhase.Connecting=>AppText.Pick("Подключение","Connecting"),
        ModelActivityPhase.Loading=>AppText.Pick("Загрузка","Loading"),
        ModelActivityPhase.Disconnecting=>AppText.Pick("Отключение","Disconnecting"),
        ModelActivityPhase.Unloading=>AppText.Pick("Выгрузка","Unloading"),
        ModelActivityPhase.Ready=>AppText.Pick("Готова","Ready"),
        ModelActivityPhase.NotParticipating=>AppText.Pick("Не участвует","Not in chat"),
        ModelActivityPhase.Queued=>AppText.Pick("Ожидает очереди","Queued"),
        ModelActivityPhase.PreparingContext=>AppText.Pick("Подготовка контекста","Preparing context"),
        ModelActivityPhase.Processing=>AppText.Pick("Обработка запроса","Processing"),
        ModelActivityPhase.Planning=>AppText.Pick("Планирование","Planning"),
        ModelActivityPhase.Thinking=>AppText.Pick("Размышление","Thinking"),
        ModelActivityPhase.Generating=>AppText.Pick("Генерация","Generating"),
        ModelActivityPhase.RunningTools=>AppText.Pick("Выполнение инструментов","Running tools"),
        ModelActivityPhase.Stopping=>AppText.Pick("Остановка","Stopping"),
        ModelActivityPhase.Error=>AppText.Pick("Ошибка","Error"),
        _=>throw new ArgumentOutOfRangeException(nameof(phase))
    };

    internal static string SourceLabel(string source)=>ModelSourceKind.Normalize(source)==ModelSourceKind.OpenAiApi?"API":"GGUF";
    internal static string SourceName(string source)=>ModelSourceKind.Normalize(source)==ModelSourceKind.OpenAiApi?"OpenAI API":"Local GGUF";

    internal static string Tooltip(string source,string modelPath,ModelActivityPhase phase,string? queuedSource=null,string? queuedPath=null)
    {
        string model=string.IsNullOrWhiteSpace(modelPath)?SourceLabel(source):ModelIdentity.FromPath(modelPath).Name;
        string result=$"{SourceName(source)} · {model} · {Label(phase)}";
        if(queuedSource!=null&&queuedPath!=null)
            result+=Environment.NewLine+$"{SourceName(queuedSource)} · {ModelIdentity.FromPath(queuedPath).Name} · {Label(ModelActivityPhase.Queued)}";
        return result;
    }
}
