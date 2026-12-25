using System.Text.Json;
using Orfen;

static class StageTwoChecks
{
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
}
