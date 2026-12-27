using System.Text.Json;
using System.Net;
using System.Net.Http;
using Orfen;

static class StageTwoChecks
{
    sealed class SyntheticLlamaHandler:HttpMessageHandler
    {
        internal int Templates,Tokenizes,Chats;
        internal bool FailTokenize;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            string path=request.RequestUri?.AbsolutePath??"";
            var status=path=="/tokenize"&&FailTokenize?HttpStatusCode.ServiceUnavailable:HttpStatusCode.OK;
            string body=path switch
            {
                "/apply-template"=>Interlocked.Increment(ref Templates)>0?"{\"prompt\":\"synthetic prompt\"}":"{}",
                "/tokenize"=>Interlocked.Increment(ref Tokenizes)>0?"{\"tokens\":[1,2,3,4,5,6]}":"{}",
                "/v1/chat/completions"=>Interlocked.Increment(ref Chats)>0?
                    "data: {\"choices\":[{\"delta\":{\"content\":\"ok\"},\"finish_reason\":null}]}\n\n"+
                    "data: {\"choices\":[{\"delta\":{},\"finish_reason\":\"stop\"}],\"usage\":{\"prompt_tokens\":6,\"completion_tokens\":1},\"timings\":{\"prompt_n\":6,\"cache_n\":0,\"prompt_ms\":12.5,\"predicted_ms\":3.0}}\n\n"+
                    "data: [DONE]\n\n":"",
                _=>"{}"
            };
            return Task.FromResult(new HttpResponseMessage(status){Content=new StringContent(body)});
        }
    }
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
    public static void Unit()
    {
        var now=DateTimeOffset.UtcNow;
        var models=new List<ModelMetric>();
        foreach(var (input,output,cached,processed,prefill,decode) in new[]{
            (4747,30,0,4747,83246.944,2642.164),(4864,45,4776,88,2532.294,3872.971),
            (6723,25,4908,1815,35424.187,2218.866),(8417,548,6747,1670,35457.323,52987.855)})
            models.Add(new(Guid.NewGuid(),"work",models.Count+1,now,0,32768,8192,new(input,output,cached,processed,prefill,decode),null,null));
        var m=new TaskMetrics(Guid.NewGuid(),Guid.NewGuid(),"test",32768,now,223590,"completed",true,models,[],[],[],0,0)
            {Configuration=new{api_key="sk-verysecret12345678901234"}};
        Check(m.InputSum==24751&&m.OutputSum==648&&m.PeakInput==8417&&m.LastInput==8417,"Token aggregation");
        Check(Math.Abs(m.CacheRate()!.Value-66.4)<0.05&&Math.Abs(m.CacheRate(true)!.Value-100.0*16431/20004)<0.001,"Weighted cache");
        Check(Math.Abs(m.PrefillMs!.Value-156660.748)<0.01&&Math.Abs(m.DecodeMs!.Value-61721.856)<0.01,"Server timings");
        Check(Math.Abs(m.DecodeSpeed!.Value-648000/61721.856)<0.001,"Decode speed");
        var missing=m with{Models=[new(Guid.NewGuid(),"work",1,now,10,32768,null,null,null,"failed")]};
        Check(missing.InputSum==null&&missing.CacheRate()==null&&missing.DecodeSpeed==null,"Missing data");
        Check(m.ProcessedSum==8320&&m.PrefillSpeed is >0&&missing.PrefillSpeed==null,"Processed prompt throughput and unavailable timing");
        using var root=JsonDocument.Parse("""{"usage":{"prompt_tokens":12,"completion_tokens":2,"prompt_tokens_details":{"cached_tokens":5}},"timings":{"prompt_n":7,"cache_n":5,"prompt_ms":20,"predicted_ms":10}}""");
        Check(ServerTiming.Parse(root.RootElement)==new ServerTiming(12,2,5,7,20,10),"Server parsing");
        var (md,json)=MonitoringExport.Build(m,false);
        Check(md.Contains("8417")&&json.Contains("[REDACTED]")&&!json.Contains("verysecret")&&!json.Contains("request.json"),"Safe export");
        Check(json.Contains("\"snapshots\": null"),"Snapshots opt-in");
        using(var monitor=new TaskMonitor(Guid.NewGuid(),Guid.NewGuid(),"test",32768,false,
            ()=>new(DateTimeOffset.UtcNow,null,null,null,null,null,null),
            _=>throw new InvalidOperationException("diagnostics callback")))
        {
            monitor.Starting(4);
            monitor.Model(models[0]);
            monitor.Tool(new(Guid.NewGuid(),"read_file","x",now,12,2,"Succeeded",false,10,10,3,true,false,null,100,90,false),"{}");
            monitor.Tool(new(Guid.NewGuid(),"run_process","x",now,5,0,"Cancelled",null,0,0,null,false,false,"cancelled",0,0,false),"{}");
            var done=monitor.Finish("cancelled");
            Check(!done.Detailed&&done.CurrentStep==4&&done.ToolOperationCount==2&&done.CancelledOperations==1&&done.ReadOperations==1,"Minimal monitoring and cancellation");
            Check(done.Tools.Count==2&&done.Tools.All(t=>t.Arguments==null),"Detailed arguments disabled");
        }
        Check(TaskMonitor.Current==null,"Monitor scope restored");
        var emptyPeaks=new SampledResourcePeakAccumulator().Snapshot();
        Check(emptyPeaks==SampledResourcePeaks.Empty,"No resource samples must remain unavailable");
        var peakSamples=new SampledResourcePeakAccumulator();
        peakSamples.Add(new(now,64000,40000,1200,1800,300,500,0,0,0));
        peakSamples.Add(new(now.AddSeconds(2),64000,36000,1000,2200,400,450,0,0,0));
        Check(peakSamples.Snapshot()==new SampledResourcePeaks(1200,2200,400,500,36000),"Sampled RAM peaks and minimum available memory");
        var prep=new ContextPreparationAccumulator();
        prep.ChatBuild(5);prep.ChatSelection(4);prep.WorkingSelection(6,false);prep.BudgetCalculation(7,false);
        prep.Endpoint("/apply-template",2,false);prep.Endpoint("/tokenize",3,false);prep.TokenCount(true);prep.MemoUse(true);
        var prepSnapshot=prep.Snapshot();
        var preparationId=Guid.NewGuid();var taskGroupId=Guid.NewGuid();var firstTaskId=Guid.NewGuid();var secondTaskId=Guid.NewGuid();
        Check(prepSnapshot.ChatContextBuildCalls==1&&prepSnapshot.ChatContextBuildMs==5&&prepSnapshot.ApplyTemplateCalls==1&&
            prepSnapshot.TokenizeCalls==1&&prepSnapshot.ExactTokenCountResults==1&&prepSnapshot.PreparedTokenCountMemoHits==1&&
            prepSnapshot.WorkingContextSelectionCalls==1&&prepSnapshot.BudgetCalculationCalls==1,
            "Context preparation aggregation");
        using(var firstParticipant=new TaskMonitor(Guid.NewGuid(),firstTaskId,"p1",32768,false,()=>new(DateTimeOffset.UtcNow,null,null,null,null,null,null),taskGroupId:taskGroupId,participantId:"participant-1"))
        {
            firstParticipant.Starting(1);
            firstParticipant.ImportPreparedContext(preparationId,prepSnapshot);firstParticipant.ImportPreparedContext(preparationId,prepSnapshot);
            var first=firstParticipant.Finish("completed");
            Check(first.TaskId==firstTaskId&&first.TaskGroupId==taskGroupId&&first.ParticipantId=="participant-1"&&first.CurrentStep==1&&
                first.ContextPreparation.ChatContextBuildCalls==1&&first.ContextPreparation.ApplyTemplateCalls==1,
                "A cached preparation may be imported once per participant report");
        }
        using(var secondParticipant=new TaskMonitor(Guid.NewGuid(),secondTaskId,"p2",32768,false,()=>new(DateTimeOffset.UtcNow,null,null,null,null,null,null),taskGroupId:taskGroupId,participantId:"participant-2"))
        {
            secondParticipant.Starting(2);
            secondParticipant.ImportPreparedContext(preparationId,prepSnapshot);
            var second=secondParticipant.Finish("completed");
            Check(second.TaskId==secondTaskId&&second.TaskGroupId==taskGroupId&&second.ParticipantId=="participant-2"&&second.CurrentStep==2&&
                firstTaskId!=second.TaskId&&second.ContextPreparation.ChatContextBuildCalls==1,
                "Preparation metrics must stay isolated per participant");
        }
        SyntheticPreparationFlow();
        var old=new ModelResponseMeasurement{InputTokens=24751,ContextTokens=24751,ContextWindow=32768,GenerationSeconds=223};
        Check(ChatStatisticsFormatter.Format([old])!.Contains("неполные")||ChatStatisticsFormatter.Format([old])!.Contains("incomplete"),"Legacy flag");
        string originalStatisticsLanguage=AppText.Language;
        AppText.Language="ru";
        var local=new ModelResponseMeasurement{ModelKey="C:\\models\\local.gguf",InputTokens=100,OutputTokens=20,CachedTokens=40,ReasoningTokens=5};
        var cloud=new ModelResponseMeasurement{ModelKey="openai:gpt-example",InputTokens=50,OutputTokens=15,CacheWriteTokens=3,ReasoningTokens=4};
        string localLine=ChatStatisticsFormatter.FormatMessage(local)!;string cloudLine=ChatStatisticsFormatter.FormatMessage(cloud)!;
        Check(localLine=="GGUF · Вход 100 · Выход 20 · Кеш 40 · Рассуждение 5"&&
            cloudLine=="API · Вход 50 · Выход 15 · Запись 3 · Рассуждение 4","Compact per-response RU statistics: "+localLine+" / "+cloudLine);
        string? details=ChatStatisticsFormatter.FormatMessageDetails(local);
        Check(details!=null&&details.Contains("Кешированные токены (в составе входа)")&&details.Contains("Токены рассуждения (в составе выхода)"),"Detailed tooltip should explain cache and reasoning token composition");
        var noExtras=new ModelResponseMeasurement{ModelKey="C:\\models\\plain.gguf",InputTokens=0,OutputTokens=0,CachedTokens=0,CacheWriteTokens=0,ReasoningTokens=0};
        Check(ChatStatisticsFormatter.FormatMessage(noExtras)=="GGUF · Вход 0 · Выход 0","Present zero input/output stay visible while zero optional metrics are hidden");
        Check(ChatStatisticsFormatter.FormatMessage(new ModelResponseMeasurement{ModelKey="openai:model",InputTokens=17})=="API · Вход 17","Missing output stays hidden without hiding present input");
        Check(ChatStatisticsFormatter.FormatMessage(new ModelResponseMeasurement{ModelKey="openai:model"})==null,"Empty message statistics stay hidden");
        string savedLanguage=AppText.Language;
        try
        {
            AppText.Language="en";
            var english=new ModelResponseMeasurement{ModelKey="openai:gpt-example",InputTokens=8240,OutputTokens=396,CachedTokens=6144,CacheWriteTokens=1024,ReasoningTokens=126};
            Check(ChatStatisticsFormatter.FormatMessage(english)=="API · Input 8240 · Output 396 · Cache 6144 · Write 1024 · Reasoning 126","Compact per-response EN statistics");
            string? englishDetails=ChatStatisticsFormatter.FormatMessageDetails(english);
            Check(englishDetails!=null&&englishDetails.Contains("Cached tokens (included in input)")&&englishDetails.Contains("Reasoning tokens (included in output)"),"Detailed tooltip EN token composition");
        }
        finally{AppText.Language=savedLanguage;}
        string summary=ChatStatisticsFormatter.FormatConversationSummary([local,cloud])!;
        Check(summary.Contains("GGUF")&&summary.Contains("API")&&summary.Contains("100")&&summary.Contains("50"),"Conversation summary omitted engine totals");
        Check(!ChatStatisticsFormatter.FormatConversationSummary([local,new ModelResponseMeasurement{ModelKey=local.ModelKey,OutputTokens=4}])!.Contains("100"),"Incomplete data was summed as a complete total");
        var activityLabels=new[]{
            (ModelActivityPhase.NotConnected,"Не подключена","Not connected"),(ModelActivityPhase.NotLoaded,"Не загружена","Not loaded"),
            (ModelActivityPhase.Connecting,"Подключение","Connecting"),(ModelActivityPhase.Loading,"Загрузка","Loading"),
            (ModelActivityPhase.Disconnecting,"Отключение","Disconnecting"),(ModelActivityPhase.Unloading,"Выгрузка","Unloading"),
            (ModelActivityPhase.Ready,"Готова","Ready"),(ModelActivityPhase.NotParticipating,"Не участвует","Not in chat"),
            (ModelActivityPhase.Queued,"Ожидает очереди","Queued"),(ModelActivityPhase.PreparingContext,"Подготовка контекста","Preparing context"),
            (ModelActivityPhase.Processing,"Обработка запроса","Processing"),(ModelActivityPhase.Thinking,"Размышление","Thinking"),
            (ModelActivityPhase.Generating,"Генерация","Generating"),(ModelActivityPhase.RunningTools,"Выполнение инструментов","Running tools"),
            (ModelActivityPhase.Stopping,"Остановка","Stopping"),(ModelActivityPhase.Error,"Ошибка","Error")};
        var savedActivityLanguage=AppText.Language;
        try
        {
            foreach(var item in activityLabels)
            {
                AppText.Language="ru";Check(ModelActivityPresentation.Label(item.Item1)==item.Item2,"RU model activity label "+item.Item1);
                AppText.Language="en";Check(ModelActivityPresentation.Label(item.Item1)==item.Item3,"EN model activity label "+item.Item1);
            }
            AppText.Language="ru";
            var activityTooltip=ModelActivityPresentation.Tooltip(ModelSourceKind.OpenAiApi,"openai:gpt-example",ModelActivityPhase.Generating,
                ModelSourceKind.LocalGguf,"C:\\models\\Qwen-Example.gguf");
            Check(activityTooltip.Contains("OpenAI API · gpt-example · Генерация")&&activityTooltip.Contains("Local GGUF · Qwen-Example · Ожидает очереди"),"Joint-response activity tooltip must identify active and queued participants");
        }
        finally{AppText.Language=savedActivityLanguage;}
        var reasoningMetrics=m with{Models=[new(Guid.NewGuid(),"work",1,now,1,32768,null,new(10,4,0,10,1,1){ReasoningTokens=2},null,null)]};
        Check(reasoningMetrics.ReasoningSum==2&&reasoningMetrics.OutputSum==4,"Reasoning subset was double counted or omitted");
        AppText.Language=originalStatisticsLanguage;
    }

    static void SyntheticPreparationFlow()
    {
        var handler=new SyntheticLlamaHandler();
        using var client=new HttpClient(handler){BaseAddress=new Uri("http://localhost")};
        var server=new LlamaServer();server.UseDiagnosticClient(client);
        var selected=server.BuildContextAsync([new ChatMessage("user","synthetic")],true,"","",CancellationToken.None).GetAwaiter().GetResult();
        using var monitor=new TaskMonitor(Guid.NewGuid(),Guid.NewGuid(),"synthetic",32768,false,()=>new(DateTimeOffset.UtcNow,null,null,null,null,null,null));
        object[] budgetMessages=[new{role="user",content="synthetic budget"}];
        var budget=server.GetFullHistoryBudgetAsync(budgetMessages,Array.Empty<object>(),CancellationToken.None).GetAwaiter().GetResult();
        var result=server.ChatAsync(selected,null,_=>{},null,CancellationToken.None).GetAwaiter().GetResult();
        monitor.Model(new(Guid.NewGuid(),"chat",1,DateTimeOffset.UtcNow,18.0,32768,null,result.Timing,null,null)
            {TimeToFirstTokenMs=result.TimeToFirstToken?.TotalMilliseconds});
        var report=monitor.Finish("completed");
        Check(budget>0&&handler.Templates==2&&handler.Tokenizes==2&&handler.Chats==1,
            "Synthetic local flow should count chat preparation, budget preparation and inference requests");
        Check(report.ContextPreparation.ChatContextBuildCalls==1&&report.ContextPreparation.ChatHistorySelectionCalls==1&&
            report.ContextPreparation.BudgetCalculationCalls==1&&report.ContextPreparation.BudgetCalculationFailures==0&&
            report.ContextPreparation.ApplyTemplateCalls==2&&report.ContextPreparation.TokenizeCalls==2&&
            report.ContextPreparation.PreparedTokenCountMemoHits==1&&report.ContextPreparation.PreparedTokenCountMemoMisses==0,
            "Prepared chat telemetry did not reach the participant report exactly once");
        Check(report.InputSum==6&&report.ProcessedSum==6&&report.OutputSum==1&&report.PrefillMs==12.5&&
            report.PrefillSpeed is >0&&report.DecodeMs==3.0&&report.DecodeSpeed is >0&&report.RequestDurationMs==18.0,
            "Synthetic inference measures and derived throughput");
        var failedHandler=new SyntheticLlamaHandler{FailTokenize=true};
        using var failedClient=new HttpClient(failedHandler){BaseAddress=new Uri("http://localhost")};
        var failedServer=new LlamaServer();failedServer.UseDiagnosticClient(failedClient);
        using var failedMonitor=new TaskMonitor(Guid.NewGuid(),Guid.NewGuid(),"synthetic-fallback",32768,false,()=>new(DateTimeOffset.UtcNow,null,null,null,null,null,null));
        var fallback=failedServer.CountDeliveryTokensAsync("synthetic fallback",CancellationToken.None).GetAwaiter().GetResult();
        var failedReport=failedMonitor.Finish("completed");
        Check(!fallback.Exact&&failedReport.ContextPreparation.TokenizeCalls==1&&failedReport.ContextPreparation.TokenizeFailures==1&&
            failedReport.ContextPreparation.EstimatedTokenCountResults==1&&failedReport.ContextPreparation.ApplyTemplateMs==null,
            "Missing exact-token metrics must remain unavailable and failure must be counted once");
    }
}
