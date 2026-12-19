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
        bool sampled=false;
        using(var monitor=new TaskMonitor(Guid.NewGuid(),Guid.NewGuid(),"test",32768,false,
            ()=>{sampled=true;return new(DateTimeOffset.UtcNow,null,null,null,null,null,null);},
            _=>throw new InvalidOperationException("diagnostics callback")))
        {
            monitor.Starting(4);
            monitor.Model(models[0]);
            monitor.Tool(new(Guid.NewGuid(),"read_file","x",now,12,2,"Succeeded",false,10,10,3,true,false,null,100,90,false),"{}");
            monitor.Tool(new(Guid.NewGuid(),"run_process","x",now,5,0,"Cancelled",null,0,0,null,false,false,"cancelled",0,0,false),"{}");
            var done=monitor.Finish("cancelled");
            Check(!sampled&&!done.Detailed&&done.CurrentStep==4&&done.ToolOperationCount==2&&done.CancelledOperations==1&&done.ReadOperations==1,"Minimal monitoring and cancellation");
            Check(done.Tools.Count==0&&done.Resources.Count==0,"Disabled detailed monitoring");
        }
        Check(TaskMonitor.Current==null,"Monitor scope restored");
        var old=new ModelResponseMeasurement{InputTokens=24751,ContextTokens=24751,ContextWindow=32768,GenerationSeconds=223};
        Check(ChatStatisticsFormatter.Format([old])!.Contains("неполные")||ChatStatisticsFormatter.Format([old])!.Contains("incomplete"),"Legacy flag");
    }
}
