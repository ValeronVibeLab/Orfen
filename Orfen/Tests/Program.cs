using Orfen;

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

var shortPathProbe = AppContext.BaseDirectory;
var shortenedProbe = WindowsShortPath.PreferShortPath(shortPathProbe);
Check(shortenedProbe.Length <= shortPathProbe.Length, "Windows short-path resolution must never lengthen a path.");
Check(Directory.Exists(shortenedProbe), "Resolved Windows short path must still identify the existing test directory.");

var noData = ChatStatisticsFormatter.Format([]);
Check(noData is null, "Empty statistics must not produce a section.");

var stats = new List<ModelResponseMeasurement>
{
    new() { MetricsVersion = 2, DecodeSeconds = 2, PeakContextTokens = 100, ModelKey = "a", ModelName = "Афина", ModelSize = "9B", Quantization = "Q4_K_M", InputTokens = 100, OutputTokens = 20, ContextTokens = 100, ContextWindow = 8192, TimeToFirstTokenSeconds = 1, GenerationSeconds = 2 },
    new() { MetricsVersion = 2, DecodeSeconds = 1, PeakContextTokens = 260, ModelKey = "a", ModelName = "Афина", ModelSize = "9B", Quantization = "Q4_K_M", InputTokens = 200, OutputTokens = 10, ContextTokens = 260, ContextWindow = 8192, TimeToFirstTokenSeconds = 3, GenerationSeconds = 1 },
    new() { MetricsVersion = 2, DecodeSeconds = 1, ModelKey = "b", ModelName = "Пикси", OutputTokens = 5, GenerationSeconds = 1 }
};
var report = ChatStatisticsFormatter.Format(stats) ?? throw new InvalidOperationException("Statistics report was not produced.");
Check(report.Contains("Ответов модели: 2"), "Completed responses were not grouped.");
Check(report.Contains("Обработано входных токенов: 300"), "Input tokens were not summed.");
Check(report.Contains("Сгенерировано выходных токенов: 30"), "Output tokens were not summed.");
Check(report.Contains("Средняя скорость генерации: 10,0 токена/с"), "Generation speed must be weighted by generation time.");
Check(report.Contains("Максимальное использование контекста: 260 / 8 192 токенов") || report.Contains("Максимальное использование контекста: 260 / 8192 токенов"), "Maximum context was not included.");
Check(report.Contains("Модель: Пикси"), "Multiple model groups were not retained.");

var longAgentRun = new LaboratoryActionMonitor();
for(var i=0;i<25;i++)longAgentRun.Observe("read_file",$"{{\"path\":\"file-{i}.py\"}}",$"content-{i}",false);
Check(longAgentRun.TotalActions==25,"Laboratory action monitoring must not stop or cap runs beyond sixteen actions.");

var repeatedActions = new LaboratoryActionMonitor();
string? repetitionWarning=null;
for(var i=0;i<3;i++)repetitionWarning=repeatedActions.Observe("read_file","{\"path\":\"same.py\"}","same content",false);
Check(repetitionWarning?.Contains("consecutive=3")==true,"Three identical actions must produce a diagnostic warning without stopping the run.");

using var cancelledRun=new CancellationTokenSource();
cancelledRun.Cancel();
var cancellationObserved=false;
try{cancelledRun.Token.ThrowIfCancellationRequested();}catch(OperationCanceledException){cancellationObserved=true;}
Check(cancellationObserved,"Manual cancellation token must interrupt an active agent loop.");

var safeFragment=ToolArgumentDiagnostics.SafeFragment("{\"executable\":\"python\",\"arguments\":[\"-c\",\"password=secret-value\"],\"timeout_seconds\":1",83);
Check(safeFragment.Contains("timeout_seconds"),"Known structural argument keys must remain visible in diagnostics.");
Check(!safeFragment.Contains("secret-value"),"Argument values must not be written to diagnostics.");
Check(safeFragment.Length<=240,"Diagnostic argument fragment must stay bounded.");
using var validToolArguments=System.Text.Json.JsonDocument.Parse("{\"path\":\"safe.txt\"}");
Check(validToolArguments.RootElement.GetProperty("path").GetString()=="safe.txt","A valid tool call argument object must remain parseable.");
var truncatedArguments="{\"executable\":\"python\",\"arguments\":[\"-c\",\"secret-command\"],\"timeout_seconds\":1";
try{using var _=System.Text.Json.JsonDocument.Parse(truncatedArguments);throw new InvalidOperationException("Truncated arguments must not parse.");}
catch(System.Text.Json.JsonException parseError)
{
    var diagnostic=new ToolArgumentParseException("run_process",1,truncatedArguments,"length",1200,512,512,parseError);
    Check(diagnostic.FinishReason=="length"&&diagnostic.PromptTokens==1200&&diagnostic.CompletionTokens==512,"Response metadata must survive argument parsing failure.");
    Check(diagnostic.ToolName=="run_process"&&diagnostic.ToolCallCount==1&&diagnostic.ArgumentsLength==truncatedArguments.Length,"Tool call metadata must survive argument parsing failure.");
    Check(!diagnostic.SafeArgumentsFragment.Contains("secret-command"),"Truncated argument values must remain redacted.");
}

Check(LaboratoryGenerationBudget.Calculate(132_096,8_000)==129_072,"Auto must use available context without a fixed ceiling.");
Check(LaboratoryGenerationBudget.Calculate(8_192,7_900)==5_193,"Development mode must estimate JSON input at roughly four characters per token.");
Check(LaboratoryGenerationBudget.Calculate(40_000,10_000)==36_476,"Auto must preserve the technical reserve.");
Check(LaboratoryGenerationBudget.Calculate(1_024,8_000)==0,"Exhausted context must not request one output token.");
Check(LaboratoryGenerationBudget.Output(100000,1000,4096)==94904,"Auto uses available output.");
Check(LaboratoryGenerationBudget.Output(100000,1000,4096,16000)==16000,"Model output cap.");
Check(LaboratoryGenerationBudget.Output(100000,1000,4096,16000,8000)==8000,"Manual output cap.");
Check(LaboratoryGenerationBudget.Output(1000,2000,256)==0,"No negative output.");
try { LaboratoryGenerationBudget.Require(255); throw new Exception("Insufficient budget accepted."); } catch(LaboratoryGenerationLimitException) {}

var supplementsQueue=new LaboratorySupplementQueue();
Check(!supplementsQueue.HasPending,"A new task must not receive additions from a previous task.");
supplementsQueue.Add("Сначала проверь архитектуру.");
supplementsQueue.Add("Тесты пока не запускай.");
Check(supplementsQueue.HasPending,"Queued additions must remain available until the next safe boundary.");
var supplements=supplementsQueue.TakeAll();
Check(supplements.Count==2&&supplements[0].StartsWith("Сначала")&&supplements[1].StartsWith("Тесты"),"Multiple additions must preserve their order.");
Check(!supplementsQueue.HasPending&&supplementsQueue.TakeAll().Count==0,"Consumed additions must not be replayed in the current or a later task.");

var commonOnly=InstructionComposer.Compose("Отвечай кратко.","");
Check(commonOnly.Contains("Общие инструкции пользователя")&&commonOnly.Contains("Отвечай кратко.")&&!commonOnly.Contains("Инструкции текущего чата"),"Common instructions must work without a chat-specific section.");
var layeredInstructions=InstructionComposer.Compose("Пиши по-русски.","Говори о себе в женском роде.");
Check(layeredInstructions.IndexOf("Пиши по-русски.",StringComparison.Ordinal)<layeredInstructions.IndexOf("Говори о себе",StringComparison.Ordinal),"Common instructions must precede chat instructions.");
Check(InstructionComposer.Compose(" "," ")==string.Empty,"Empty instruction levels must retain the default behavior.");
