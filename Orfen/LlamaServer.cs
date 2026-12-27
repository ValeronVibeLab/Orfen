using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;

namespace Orfen;

public sealed record ChatResult(bool HasContent, bool HadReasoning, string? FinishReason, int? PromptTokens, int? CompletionTokens, TimeSpan? TimeToFirstToken, TimeSpan? GenerationDuration)
{
    internal ServerTiming? Timing {get;init;}
    internal InputTokenCount? PreparedInput {get;init;}
}
public sealed record ToolCall(string Id,string Name,JsonElement Arguments);
public sealed record ToolChatResult(string Content,IReadOnlyList<ToolCall> ToolCalls,JsonElement Message,string? FinishReason,int? PromptTokens,int? CompletionTokens)
{
    internal ServerTiming? Timing {get;init;}
    internal double? HttpMilliseconds {get;init;}
    internal string? IncompleteToolName {get;init;}
}
sealed record LlamaProcessState(int ProcessId,int Port,string ModelPath,string ExecutablePath,DateTime StartTimeUtc,ModelProfile? Profile=null);

public sealed class LlamaServer
{
    static readonly TimeSpan StartupTimeout = TimeSpan.FromMinutes(5);
    const int ParallelSequenceCount = 4;
    readonly string runtimeDirectory;
    Process? process;
    HttpClient? http;
    int port;
    int contextSize=8192;
    ModelProfile activeProfile=new();

    public event EventHandler<string>? StatusChanged;
    public ThinkingSupport ThinkingSupport { get; private set; }=ThinkingSupport.Unknown;
    public bool SupportsThinking=>ThinkingSupport==ThinkingSupport.Supported;
    public bool SupportsSystemRole { get; private set; }
    public bool SupportsTools { get; private set; }
    internal bool? ReportedSystemRole { get; private set; }
    internal bool? ReportedTools { get; private set; }
    public int ContextSize => contextSize;
    internal bool IsRuntimeReady
    {
        get
        {
            if(http==null)return false;
            if(diagnosticClient)return true;
            try{return process!=null&&!process.HasExited;}
            catch{return false;}
        }
    }
    internal ModelProfile ActiveProfile=>activeProfile.Copy();
    internal AgentResourceSample ResourceSample()=>AgentResourceSample.Capture(process);
    static string StatePath => Path.Combine(OrfenData.ProfileRoot,"llama-process.json");
    public LlamaServer(string? runtimeDirectory=null)=>this.runtimeDirectory=runtimeDirectory??AppContext.BaseDirectory;
    bool diagnosticClient;
    internal void UseDiagnosticClient(HttpClient client,int diagnosticContextSize=131072)
    { diagnosticClient=true;http=client;SupportsTools=true;SupportsSystemRole=true;contextSize=diagnosticContextSize; }

    public Task StartAsync(string model,ModelProfile? profile=null)=>StartAsync(model,profile,CancellationToken.None);
    internal async Task StartAsync(string model,ModelProfile? profile,CancellationToken cancellationToken)
    {
        if(!File.Exists(model)||!model.EndsWith(".gguf",StringComparison.OrdinalIgnoreCase))throw new FileNotFoundException(AppText.Pick("Выберите существующий файл .gguf.","Select an existing .gguf file."));
        activeProfile=(profile??new ModelProfile()).Copy();var validation=activeProfile.Validate();if(validation!=null)throw new ArgumentException(validation,nameof(profile));contextSize=activeProfile.ContextSize;
        var exe=Path.Combine(runtimeDirectory,"llama-server.exe");
        if(!File.Exists(exe))throw new FileNotFoundException(AppText.Pick("Положите официальный llama-server.exe рядом с приложением.","Place official llama-server.exe next to the application."),exe);
        // A caller may request a replacement runtime without going through the UI unload path.
        // Stop the tracked process before assigning a new handle so the old server cannot remain orphaned.
        if(process is not null||http is not null)await StopAsync();
        port=FreePort();
        var start=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true};
        foreach(var value in BuildProfileArguments(activeProfile))start.ArgumentList.Add(value);
        foreach(var value in new[]{"--model",model,"--host","127.0.0.1","--port",port.ToString(CultureInfo.InvariantCulture),"--log-disable"})
            start.ArgumentList.Add(value);
        process=Process.Start(start)??throw new InvalidOperationException(AppText.Pick("Не удалось запустить llama-server.","Failed to start llama-server."));
        SaveState(new(process.Id,port,Path.GetFullPath(model),Path.GetFullPath(exe),process.StartTime.ToUniversalTime(),activeProfile.Copy()));
        http=CreateClient(port);
        StatusChanged?.Invoke(this,AppText.Pick("Запуск движка…","Starting engine…"));
        try
        {
            var startup=Stopwatch.StartNew();var lastStartupStatusSecond=-1;
            while(startup.Elapsed<StartupTimeout)
            {
                if(process.HasExited)throw new InvalidOperationException(AppText.Pick("llama-server завершился при запуске.","llama-server exited during startup."));
                try
                {
                    if((await http.GetAsync("/health",cancellationToken)).IsSuccessStatusCode)
                    {
                        await DetectCapabilitiesAsync();
                        StatusChanged?.Invoke(this,AppText.Pick($"Готов (порт {port}, контекст {contextSize})",$"Ready (port {port}, context {contextSize})"));
                        return;
                    }
                }
                catch{}
                var elapsedSeconds=(int)startup.Elapsed.TotalSeconds;
                if((elapsedSeconds==0||elapsedSeconds%5==0)&&elapsedSeconds!=lastStartupStatusSecond)
                {
                    lastStartupStatusSecond=elapsedSeconds;
                    StatusChanged?.Invoke(this,AppText.Pick($"Загрузка модели… {elapsedSeconds} с",$"Loading model… {elapsedSeconds} s"));
                }
                await Task.Delay(250,cancellationToken);
            }
            throw new TimeoutException(AppText.Pick($"Движок не подтвердил готовность за {StartupTimeout.TotalMinutes:0} минут. Проверьте журнал и параметры модели.",$"Engine did not become ready within {StartupTimeout.TotalMinutes:0} minutes. Check the log and model settings."));
        }
        catch{await StopAsync();throw;}
    }

    internal static IReadOnlyList<string> BuildProfileArguments(ModelProfile profile,bool forceFlashAttentionOn=false)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if(profile.Validate() is { } error)throw new ArgumentException(error,nameof(profile));
        var args=new List<string>();
        void Arg(string name,string value){args.Add(name);args.Add(value);}
        string Number(int value)=>value.ToString(CultureInfo.InvariantCulture);
        Arg("--ctx-size",Number(profile.ContextSize));
        // Keep the planner's fit-params invocation identical to the server's four-slot default.
        Arg("--parallel",Number(ParallelSequenceCount));
        if(profile.Threads>0)Arg("--threads",Number(profile.Threads));
        if(profile.PromptThreads>0)Arg("--threads-batch",Number(profile.PromptThreads));
        Arg("--batch-size",Number(profile.BatchSize));
        Arg("--ubatch-size",Number(profile.MicroBatchSize));
        if(!string.Equals(profile.LoadMode,"auto",StringComparison.OrdinalIgnoreCase))Arg("--load-mode",profile.LoadMode);
        Arg("--cache-type-k",profile.KvCacheTypeK.ToLowerInvariant());
        Arg("--cache-type-v",profile.KvCacheTypeV.ToLowerInvariant());
        // Standard mode leaves llama.cpp's existing auto mode untouched. Q8 requires FA.
        if(profile.UsesQuantizedKv||forceFlashAttentionOn)Arg("--flash-attn","on");
        return args;
    }

    public async Task<string?> TryAttachExistingAsync()
    {
        LlamaProcessState? state;
        try{state=JsonSerializer.Deserialize<LlamaProcessState>(File.ReadAllText(StatePath));}
        catch{DeleteState();return null;}
        if(state==null||state.Port is<1 or>65535){DeleteState();return null;}
        Process? candidate=null;
        try
        {
            candidate=Process.GetProcessById(state.ProcessId);
            if(candidate.HasExited)throw new InvalidOperationException();
            var actualExe=candidate.MainModule?.FileName;
            if(string.IsNullOrWhiteSpace(actualExe)||!Path.GetFullPath(actualExe).Equals(Path.GetFullPath(state.ExecutablePath),StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException();
            if(Math.Abs((candidate.StartTime.ToUniversalTime()-state.StartTimeUtc).TotalSeconds)>2)throw new InvalidOperationException();
            var client=CreateClient(state.Port);
            var ready=false;
            for(var i=0;i<40&&!candidate.HasExited;i++)
            {
                try{using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(1));using var response=await client.GetAsync("/health",timeout.Token);if(response.IsSuccessStatusCode){ready=true;break;}}
                catch{}
                await Task.Delay(250);
            }
            if(!ready){client.Dispose();try{candidate.Kill(true);await candidate.WaitForExitAsync();}catch{}throw new InvalidOperationException();}
            process=candidate;candidate=null;http=client;port=state.Port;activeProfile=(state.Profile??new ModelProfile()).Copy();contextSize=activeProfile.ContextSize;await DetectCapabilitiesAsync();StatusChanged?.Invoke(this,$"Готов (восстановлен, порт {port}, контекст {contextSize})");return state.ModelPath;
        }
        catch{candidate?.Dispose();DeleteState();return null;}
    }

    async Task DetectCapabilitiesAsync()
    {
        ThinkingSupport=ThinkingSupport.Unknown;SupportsSystemRole=false;SupportsTools=false;
        ReportedSystemRole=null;ReportedTools=null;
        if(http==null)return;
        try
        {
            using var response=await http.GetAsync("/props");
            response.EnsureSuccessStatusCode();
            using var json=JsonDocument.Parse(await response.Content.ReadAsStreamAsync());
            if(json.RootElement.TryGetProperty("chat_template",out var template)&&template.ValueKind==JsonValueKind.String)
                ThinkingSupport=await ThinkingTemplateProbe.DetectAsync(http,template.GetString());
            if(json.RootElement.TryGetProperty("chat_template_caps",out var caps)&&caps.TryGetProperty("supports_system_role",out var systemRole))
            {
                SupportsSystemRole=systemRole.ValueKind==JsonValueKind.True;
                if(systemRole.ValueKind is JsonValueKind.True or JsonValueKind.False)ReportedSystemRole=SupportsSystemRole;
            }
            if(json.RootElement.TryGetProperty("chat_template_caps",out caps)&&caps.TryGetProperty("supports_tools",out var tools))
            {
                SupportsTools=tools.ValueKind==JsonValueKind.True;
                if(tools.ValueKind is JsonValueKind.True or JsonValueKind.False)ReportedTools=SupportsTools;
            }
        }
        catch{}
    }

    IReadOnlyList<ChatMessage>? preparedChatMessages;
    InputTokenCount? preparedChatCount;
    bool? preparedChatThinking;
    (Guid Id,ContextPreparationMetrics Metrics)? preparedChatPreparation;

    public async Task<IReadOnlyList<ChatMessage>> BuildContextAsync(IReadOnlyList<ChatMessage> savedMessages,bool includeHistory,string commonInstructions,string chatInstructions,CancellationToken cancellationToken,
        int? historyLimit=null,Action<long,int>? historyStats=null,string? participantInstructions=null,
        HistoryWindowCursor? window=null,string? selectionRevision=null)
    {
        if(http==null)throw new InvalidOperationException(AppText.Pick("Движок не загружен.","Engine is not loaded."));
        var preparation=new ContextPreparationAccumulator();var buildClock=Stopwatch.StartNew();
        IReadOnlyList<ChatMessage> selected;InputTokenCount selectedCount;bool? thinking=activeProfile.ThinkingEnabled;
        try
        {
            var text=InstructionComposer.Compose(commonInstructions,chatInstructions,participantInstructions);
            var instructions=new List<ChatMessage>();
            if(!string.IsNullOrWhiteSpace(text))instructions.Add(new ChatMessage("system",text));
            var counts=new Dictionary<IReadOnlyList<ChatMessage>,InputTokenCount>();
            async Task<long> Count(IReadOnlyList<ChatMessage> messages,CancellationToken token)
            {
                var n=await CountPreparedChatAsync(messages,thinking,token,preparation);
                counts[messages]=n;return n.Count;
            }
            var selectionClock=Stopwatch.StartNew();
            try
            {
                selected=await ChatHistorySelection.SelectAsync(savedMessages,includeHistory,instructions,
                    contextSize,LaboratoryGenerationBudget.LocalChatReserve,activeProfile.MaxTokens,Count,cancellationToken,
                    historyLimit:historyLimit,historyStats:historyStats,window:window,selectionRevision:selectionRevision);
            }
            finally{preparation.ChatSelection(selectionClock.Elapsed.TotalMilliseconds);}
            selectedCount=counts[selected];
        }
        finally{preparation.ChatBuild(buildClock.Elapsed.TotalMilliseconds);}
        preparedChatMessages=selected;preparedChatCount=selectedCount;preparedChatThinking=thinking;
        preparedChatPreparation=(Guid.NewGuid(),preparation.Snapshot());
        return selected;
    }

    public async Task<ChatResult> ChatAsync(IReadOnlyList<ChatMessage> messages,bool? thinking,Action<string> contentToken,Action<bool>? reasoningState,CancellationToken cancellationToken)
    {
        if(http==null)throw new InvalidOperationException(AppText.Pick("Движок не загружен.","Engine is not loaded."));
        var clock=Stopwatch.StartNew(); TimeSpan? firstTokenAt=null;
        var wireMessages=InstructionComposer.AdaptForTemplate(messages,SupportsSystemRole);
        var request=CreateRequest(wireMessages,SupportsThinking,thinking,activeProfile);
        bool reused=ReferenceEquals(messages,preparedChatMessages)&&thinking==preparedChatThinking&&preparedChatCount is not null;
        var monitor=TaskMonitor.Current;
        if(reused&&preparedChatPreparation is { } measurement)monitor?.ImportPreparedContext(measurement.Id,measurement.Metrics);
        monitor?.PreparedTokenCountMemoUse(reused);
        var prepared=reused?preparedChatCount!:await CountPreparedChatAsync(messages,thinking,cancellationToken);
        int output=LaboratoryGenerationBudget.Require(LaboratoryGenerationBudget.Output(contextSize,prepared.Count,LaboratoryGenerationBudget.LocalChatReserve,manual:activeProfile.MaxTokens),activeProfile.MaxTokens);
        request["max_tokens"]=output;
        TaskMonitor.Current?.ChatPrepared(prepared,output);
        using var query=new HttpRequestMessage(HttpMethod.Post,"/v1/chat/completions"){Content=JsonContent.Create(request)};
        using var response=await http.SendAsync(query,HttpCompletionOption.ResponseHeadersRead,cancellationToken);
        response.EnsureSuccessStatusCode();
        await using var stream=await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader=new StreamReader(stream);
        var hasContent=false;var hadReasoning=false;var reasoningText=new LiveApplicationEvents.TextStream("Reasoning");string? finishReason=null;int? promptTokens=null;int? completionTokens=null;ServerTiming? timing=null;
        while(await reader.ReadLineAsync(cancellationToken) is{ } line)
        {
            if(!line.StartsWith("data: "))continue;
            var data=line[6..];if(data=="[DONE]")break;
            using var json=JsonDocument.Parse(data);
            if(json.RootElement.TryGetProperty("timings",out _))timing=ServerTiming.Parse(json.RootElement);
            if(json.RootElement.TryGetProperty("usage",out var usage)&&usage.ValueKind==JsonValueKind.Object)
            {
                if(usage.TryGetProperty("prompt_tokens",out var prompt)&&prompt.TryGetInt32(out var promptValue))promptTokens=promptValue;
                if(usage.TryGetProperty("completion_tokens",out var completion)&&completion.TryGetInt32(out var completionValue))completionTokens=completionValue;
            }
            if(!json.RootElement.TryGetProperty("choices",out var choices)||choices.GetArrayLength()==0)continue;
            var choice=choices[0];
            if(choice.TryGetProperty("finish_reason",out var finish)&&finish.ValueKind==JsonValueKind.String)finishReason=finish.GetString();
            if(!choice.TryGetProperty("delta",out var delta))continue;
            if(delta.TryGetProperty("reasoning_content",out var reasoning)&&reasoning.ValueKind==JsonValueKind.String&&!string.IsNullOrEmpty(reasoning.GetString()))
            {
                firstTokenAt??=clock.Elapsed;
                if(!hadReasoning)reasoningState?.Invoke(true);
                hadReasoning=true;
                reasoningText.Append(reasoning.GetString());
            }
            if(delta.TryGetProperty("content",out var content)&&content.ValueKind==JsonValueKind.String)
            {
                var text=content.GetString();
                if(!string.IsNullOrEmpty(text))
                {
                    firstTokenAt??=clock.Elapsed;
                    if(!hasContent)reasoningState?.Invoke(false);
                    hasContent=true;contentToken(text);
                }
            }
        }
        reasoningText.Flush();
        TimeSpan? generationDuration=firstTokenAt is { } first ? clock.Elapsed-first : null;
        if(timing!=null)timing=timing with{Input=timing.Input??promptTokens,Output=timing.Output??completionTokens};
        return new ChatResult(hasContent,hadReasoning,finishReason,promptTokens,completionTokens,firstTokenAt,generationDuration){Timing=timing,PreparedInput=prepared};
    }

    async Task<InputTokenCount> CountPreparedChatAsync(IReadOnlyList<ChatMessage> messages,bool? thinking,CancellationToken token,ContextPreparationAccumulator? preparation=null)
    {
        var wireMessages=InstructionComposer.AdaptForTemplate(messages,SupportsSystemRole);
        try
        {
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(PreparationTimeoutSeconds,1,600)));
            var body=new Dictionary<string,object>{{"messages",wireMessages},{"add_generation_prompt",true}};
            ThinkingTemplateProbe.Apply(body,SupportsThinking,thinking);
            using var template=await PreparationPostAsync("/apply-template",body,timeout.Token,preparation);
            template.EnsureSuccessStatusCode();
            using var rendered=JsonDocument.Parse(await template.Content.ReadAsStreamAsync(timeout.Token));
            string prompt=rendered.RootElement.GetProperty("prompt").GetString()??throw new InvalidOperationException();
            using var response=await PreparationPostAsync("/tokenize",new{content=prompt,add_special=true},timeout.Token,preparation);
            response.EnsureSuccessStatusCode();
            using var tokens=JsonDocument.Parse(await response.Content.ReadAsStreamAsync(timeout.Token));
            var result=new InputTokenCount(tokens.RootElement.GetProperty("tokens").GetArrayLength(),"prepared_prompt_exact");
            if(preparation!=null)preparation.TokenCount(true);else TaskMonitor.Current?.TokenCount(true);
            return result;
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested){throw;}
        catch(Exception)
        {
            if(preparation!=null)preparation.TokenCount(false);else TaskMonitor.Current?.TokenCount(false);
            return new(System.Text.Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(wireMessages)),"estimated_utf8");
        }
    }

    internal async Task<ToolChatResult> ToolChatAsync(IReadOnlyList<object> messages,IReadOnlyList<object> tools,bool requireTool,CancellationToken cancellationToken,int? maxTokensOverride=null,ContextSnapshot? snapshot=null)
    {
        if(http==null)throw new InvalidOperationException(AppText.Pick("Движок не загружен.","Engine is not loaded."));
        if(tools.Count>0&&!SupportsTools)throw new InvalidOperationException(AppText.Pick("Шаблон загруженной модели не поддерживает вызовы инструментов.","The loaded model template does not support tool calls."));
        messages=InstructionComposer.AdaptForTemplate(messages,SupportsSystemRole);
        var maxTokens=maxTokensOverride??await GetFullHistoryBudgetAsync(messages,tools,cancellationToken);
        if(activeProfile.MaxTokens>0 && maxTokens>0)maxTokens=Math.Min(maxTokens,activeProfile.MaxTokens);
        LaboratoryGenerationBudget.Require(maxTokens,activeProfile.MaxTokens);
        var request=new Dictionary<string,object>{{"model","local"},{"messages",messages},{"tools",tools},{"tool_choice",requireTool?"required":"auto"},{"stream",false},{"temperature",activeProfile.Temperature},{"top_p",activeProfile.TopP},{"top_k",activeProfile.TopK},{"min_p",activeProfile.MinP},{"repeat_penalty",activeProfile.RepeatPenalty},{"frequency_penalty",activeProfile.FrequencyPenalty},{"presence_penalty",activeProfile.PresencePenalty},{"seed",activeProfile.Seed},{"max_tokens",maxTokens},};
        ThinkingTemplateProbe.Apply(request,SupportsThinking,activeProfile.ThinkingEnabled);
        if(tools.Count==0){request.Remove("tools");request.Remove("tool_choice");}
        using var diagnosticRequest=snapshot==null?null:new HttpRequestMessage(HttpMethod.Post,"/v1/chat/completions");
        var httpClock=Stopwatch.StartNew();
        using var response=snapshot==null?await http.PostAsJsonAsync("/v1/chat/completions",request,cancellationToken):await ContextInspector.SendAsync(http,diagnosticRequest!,request,snapshot,cancellationToken);
        if(!response.IsSuccessStatusCode)
        {
            var details=await response.Content.ReadAsStringAsync(cancellationToken);
            if(details.Length>800)details=details[..800]+"…";
            throw new HttpRequestException($"llama-server вернул {(int)response.StatusCode} ({response.ReasonPhrase}): {details}",null,response.StatusCode);
        }
        using var json=JsonDocument.Parse(await response.Content.ReadAsStreamAsync(cancellationToken));
        var choice=json.RootElement.GetProperty("choices")[0];
        var message=choice.GetProperty("message");var content=message.TryGetProperty("content",out var contentElement)&&contentElement.ValueKind==JsonValueKind.String?contentElement.GetString()??string.Empty:string.Empty;
        var finishReason=choice.TryGetProperty("finish_reason",out var finishElement)&&finishElement.ValueKind==JsonValueKind.String?finishElement.GetString():null;
        int? promptTokens=null,completionTokens=null;
        if(json.RootElement.TryGetProperty("usage",out var usage)&&usage.ValueKind==JsonValueKind.Object)
        {
            if(usage.TryGetProperty("prompt_tokens",out var prompt)&&prompt.TryGetInt32(out var promptValue))promptTokens=promptValue;
            if(usage.TryGetProperty("completion_tokens",out var completion)&&completion.TryGetInt32(out var completionValue))completionTokens=completionValue;
        }
        var calls=new List<ToolCall>();
        if(message.TryGetProperty("tool_calls",out var toolCalls)&&toolCalls.ValueKind==JsonValueKind.Array)
            foreach(var call in toolCalls.EnumerateArray())
            {
                if(!call.TryGetProperty("function",out var function))continue;
                var name=function.TryGetProperty("name",out var nameElement)?nameElement.GetString()??string.Empty:string.Empty;
                var rawArguments=function.TryGetProperty("arguments",out var argumentElement)?argumentElement:default;
                JsonElement arguments;
                if(rawArguments.ValueKind==JsonValueKind.String)
                {
                    var raw=rawArguments.GetString()??"{}";
                    try{using var parsed=JsonDocument.Parse(raw);arguments=parsed.RootElement.Clone();}
                    catch(JsonException error){throw new ToolArgumentParseException(name,toolCalls.GetArrayLength(),raw,finishReason,promptTokens,completionTokens,maxTokens,error);}
                }
                else arguments=rawArguments.ValueKind==JsonValueKind.Undefined?JsonDocument.Parse("{}").RootElement.Clone():rawArguments.Clone();
                calls.Add(new(call.TryGetProperty("id",out var idElement)?idElement.GetString()??Guid.NewGuid().ToString("N"):Guid.NewGuid().ToString("N"),name,arguments));
            }
        return new(content,calls,message.Clone(),finishReason,promptTokens,completionTokens){Timing=ServerTiming.Parse(json.RootElement),HttpMilliseconds=snapshot?.HttpMilliseconds??httpClock.Elapsed.TotalMilliseconds};
    }

    public int ActiveMaxTokens=>activeProfile.MaxTokens;
    public int GetLaboratoryMaxTokens(IReadOnlyList<object> messages,IReadOnlyList<object> tools)
        =>LaboratoryGenerationBudget.Calculate(contextSize,JsonSerializer.Serialize(messages).Length+JsonSerializer.Serialize(tools).Length);

    async Task<HttpResponseMessage> PreparationPostAsync(string endpoint,object body,CancellationToken token,ContextPreparationAccumulator? preparation=null)
    {
        using var span=TaskMonitor.Span(endpoint);
        var clock=Stopwatch.StartNew();
        try
        {
            var response=await http!.PostAsJsonAsync(endpoint,body,token);
            var failed=!response.IsSuccessStatusCode;
            if(preparation!=null)preparation.Endpoint(endpoint,clock.Elapsed.TotalMilliseconds,failed);
            else TaskMonitor.Current?.PreparationEndpoint(endpoint,clock.Elapsed.TotalMilliseconds,failed);
            return response;
        }
        catch
        {
            if(preparation!=null)preparation.Endpoint(endpoint,clock.Elapsed.TotalMilliseconds,true);
            else TaskMonitor.Current?.PreparationEndpoint(endpoint,clock.Elapsed.TotalMilliseconds,true);
            throw;
        }
    }

    internal async Task<(int Count,bool Exact)> CountDeliveryTokensAsync(string text,CancellationToken token)
    {
        try
        {
            if(http==null)throw new InvalidOperationException();
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(PreparationTimeoutSeconds,1,600)));
            using var response=await PreparationPostAsync("/tokenize",new{content=text,add_special=false},timeout.Token);
            response.EnsureSuccessStatusCode();
            using var json=JsonDocument.Parse(await response.Content.ReadAsStreamAsync(timeout.Token));
            var count=json.RootElement.GetProperty("tokens").GetArrayLength();
            TaskMonitor.Current?.TokenCount(true);
            return (count,true);
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested){throw;}
        catch(Exception){TaskMonitor.Current?.TokenCount(false);return (System.Text.Encoding.UTF8.GetByteCount(text),false);}
    }

    public static int PreparationTimeoutSeconds {get;set;}=30;
    internal async Task<int> GetFullHistoryBudgetAsync(IReadOnlyList<object> messages,IReadOnlyList<object> tools,CancellationToken token,bool delivery=false)
    {
        using var budgetSpan=TaskMonitor.Span("context-budget");
        var budgetClock=Stopwatch.StartNew();bool complete=false;
        try
        {
        if(http==null)throw new InvalidOperationException("Engine is not loaded.");
        var adapted=InstructionComposer.AdaptForTemplate(messages,SupportsSystemRole);
        bool requiresRoleFallback=!ReferenceEquals(adapted,messages),templateRendered=false;
        messages=adapted;
        // Reconstruct with the same template inputs as the completion request.
        // Fail closed if the server cannot provide a count.
        try
        {
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(PreparationTimeoutSeconds,1,600)));
            var watch=Stopwatch.StartNew();
            var templateRequest=new Dictionary<string,object>{{"messages",messages},{"tools",tools},{"tool_choice","auto"},{"add_generation_prompt",true}};
            ThinkingTemplateProbe.Apply(templateRequest,SupportsThinking,activeProfile.ThinkingEnabled);
            using var template=await PreparationPostAsync("/apply-template",templateRequest,timeout.Token);
            template.EnsureSuccessStatusCode();
            var templateMs=watch.ElapsedMilliseconds;watch.Restart();
            using var rendered=JsonDocument.Parse(await template.Content.ReadAsStreamAsync(timeout.Token));
            var prompt=rendered.RootElement.GetProperty("prompt").GetString()??throw new InvalidOperationException("Missing rendered prompt.");
            templateRendered=true;
            using var response=await PreparationPostAsync("/tokenize",new{content=prompt,add_special=true},timeout.Token);
            response.EnsureSuccessStatusCode();
            using var tokens=JsonDocument.Parse(await response.Content.ReadAsStreamAsync(timeout.Token));
            LaboratoryDiagnostics.Log($"context preparation: apply_template_ms={templateMs}, tokenize_ms={watch.ElapsedMilliseconds}");
            var count=tokens.RootElement.GetProperty("tokens").GetArrayLength();
            TaskMonitor.Current?.TokenCount(true);
            TaskMonitor.Current?.SetPreparedInput(new(count,"prepared_prompt_exact"));
            var result=LaboratoryGenerationBudget.Output(contextSize,count,LaboratoryGenerationBudget.LocalAgentReserve,manual:delivery?0:activeProfile.MaxTokens);
            complete=true;return result;
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested){throw;}
        catch(Exception error)
        {
            if(requiresRoleFallback&&!templateRendered)
                throw new InvalidOperationException(AppText.Pick(
                    "Шаблон GGUF не подтвердил обработку инструкций агента без системной роли. Задача остановлена.",
                    "The GGUF template could not render agent instructions without a system role. The task was stopped."),error);
            // The template/tokenizer may be unavailable on older servers. UTF-8
            // bytes plus framing provide a conservative fallback; no history is removed.
            int bytes=System.Text.Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(new{messages,tools}));
            TaskMonitor.Current?.TokenCount(false);
            TaskMonitor.Current?.SetPreparedInput(new(bytes,"estimated_utf8"));
            LaboratoryDiagnostics.Log($"context preparation: estimated_tokens_utf8_bytes={bytes}, framing_reserve=4096, reason={error.GetType().Name}");
            var result=LaboratoryGenerationBudget.Output(contextSize,(long)bytes+4096,LaboratoryGenerationBudget.LocalAgentReserve,manual:delivery?0:activeProfile.MaxTokens);
            complete=true;return result;
        }
        }
        finally{TaskMonitor.Current?.BudgetCalculation(budgetClock.Elapsed.TotalMilliseconds,!complete);}
    }

    public void UpdateGenerationSettings(ModelProfile profile)
    {
        var validation=profile.Validate();if(validation!=null)throw new ArgumentException(validation,nameof(profile));
        activeProfile.Temperature=profile.Temperature;activeProfile.TopP=profile.TopP;activeProfile.TopK=profile.TopK;activeProfile.MinP=profile.MinP;
        activeProfile.RepeatPenalty=profile.RepeatPenalty;activeProfile.FrequencyPenalty=profile.FrequencyPenalty;activeProfile.PresencePenalty=profile.PresencePenalty;
        activeProfile.ThinkingEnabled=profile.ThinkingEnabled;activeProfile.Seed=profile.Seed;activeProfile.MaxTokens=profile.MaxTokens;activeProfile.StopSequences=[..profile.StopSequences];
    }

    public async Task StopAsync()
    {
        if(process!=null){try{if(!process.HasExited){process.Kill(true);await process.WaitForExitAsync();}}catch{}process.Dispose();process=null;}
        http?.Dispose();http=null;ThinkingSupport=ThinkingSupport.Unknown;SupportsSystemRole=false;SupportsTools=false;ReportedSystemRole=null;ReportedTools=null;if(!diagnosticClient)DeleteState();diagnosticClient=false;
        StatusChanged?.Invoke(this,AppText.EngineNotLoaded);
    }

    public static string Json(IReadOnlyList<ChatMessage> messages,bool supportsThinking=false,bool? thinking=null,ModelProfile? profile=null)
    {
        var request=CreateRequest(messages,supportsThinking,thinking,profile??new());
        return JsonSerializer.Serialize(request,new JsonSerializerOptions{WriteIndented=true});
    }

    internal static Dictionary<string,object> CreateRequest(IReadOnlyList<object> messages,bool supportsThinking,bool? thinking,ModelProfile profile)
    {
        var request=new Dictionary<string,object>{{"model","local"},{"messages",messages},{"stream",true},{"stream_options",new{include_usage=true}},{"temperature",profile.Temperature},{"top_p",profile.TopP},{"top_k",profile.TopK},{"min_p",profile.MinP},{"repeat_penalty",profile.RepeatPenalty},{"frequency_penalty",profile.FrequencyPenalty},{"presence_penalty",profile.PresencePenalty},{"seed",profile.Seed}};
        if(profile.MaxTokens>0)request["max_tokens"]=profile.MaxTokens;if(profile.StopSequences.Count>0)request["stop"]=profile.StopSequences;ThinkingTemplateProbe.Apply(request,supportsThinking,thinking);return request;
    }

    static int FreePort(){using var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();return((IPEndPoint)listener.LocalEndpoint).Port;}
    static HttpClient CreateClient(int serverPort)=>new(){BaseAddress=new Uri($"http://127.0.0.1:{serverPort}"),Timeout=Timeout.InfiniteTimeSpan};
    static void SaveState(LlamaProcessState state){var folder=Path.GetDirectoryName(StatePath)!;Directory.CreateDirectory(folder);var temporary=StatePath+".tmp";File.WriteAllText(temporary,JsonSerializer.Serialize(state,new JsonSerializerOptions{WriteIndented=true}));File.Move(temporary,StatePath,true);}
    static void DeleteState(){try{File.Delete(StatePath);}catch{}}
}
