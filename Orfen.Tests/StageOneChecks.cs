using System.Diagnostics;
using System.Text.Json;
using Orfen;

static class StageOneChecks
{
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
    public static void Unit()
    {
        Check(AgentModuleSettings.IsExplicitMemoryRequest(" /remember сохрани")&&!AgentModuleSettings.IsExplicitMemoryRequest("/remembering")&&!AgentModuleSettings.IsExplicitMemoryRequest("прочитай память"),"Explicit request boundary");
        var settings=new AgentModuleSettings();
        Check(settings.MemoryRead&&!settings.CanWrite(false)&&settings.CanWrite(true),"Default permission");
        settings.MemoryWrite=MemoryWriteMode.Off;Check(!settings.CanWrite(true),"Off");
        settings.MemoryWrite=MemoryWriteMode.Automatic;Check(settings.CanWrite(false),"Automatic");
        var plan=new ReflectivePlan{Modules=new MemoryModuleOptions()};
        string Write(string json){using var d=JsonDocument.Parse(json);return plan.MemoryWrite(d.RootElement);}
        Check(Write("""{"section":"Project","id":"a","text":"Привет"}""").Contains("created"),"Create");
        int version=plan.Version;
        Check(Write("""{"section":"Project","id":"a","text":"Привет"}""").Contains("unchanged")&&plan.Version==version,"No-op revision");
        Check(Write("""{"section":"Project","id":"a","text":"Обновлено"}""").Contains("updated"),"Update");
        Check(ToolResultDelivery.Allocate(new[]{100,10,20},80).SequenceEqual(new[]{50,10,20}),"Fair sharing");
        string big=new string('я',30000);var id=Guid.NewGuid();
        Check(!ToolResultDelivery.PrepareTokens(big,id,40000,30000).Partial,"Large full result");
        var partial=ToolResultDelivery.PrepareTokens(big,id,500,30000);
        Check(partial.Partial&&partial.Text.Contains(id.ToString()),"Continuation");
        Check(ToolResultDelivery.Page(big,id,0,int.MaxValue).EndsWith(big),"Full page");
    }
    public static async Task RunReal()
    {
        string model=Environment.GetEnvironmentVariable("ORFEN_TEST_MODEL")??throw new Exception("Model required");
        string runtime=Environment.GetEnvironmentVariable("ORFEN_REAL_RUNTIME")??throw new Exception("Runtime required");
        string output=Environment.GetEnvironmentVariable("ORFEN_STAGE1_OUTPUT")??throw new Exception("Output required");
        if(Process.GetProcessesByName("llama-server").Length!=0)throw new Exception("Existing server is running");
        Directory.CreateDirectory(output);
        ContextInspector.TestDirectory=Path.Combine(output,"inspector");ContextInspector.Enabled=true;
        var engine=new HybridModelEngine(runtime);
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(25));
        var peak=0L;var sampling=Task.Run(async()=>{
            while(!timeout.IsCancellationRequested)
            {
                foreach(var p in Process.GetProcessesByName("llama-server"))
                    using(p){try{peak=Math.Max(peak,p.WorkingSet64);}catch{}}
                try{await Task.Delay(1000,timeout.Token);}catch(OperationCanceledException){break;}
            }
        });
        var clock=Stopwatch.StartNew();
        try
        {
            await engine.StartAsync(model,new ModelProfile{AutomaticContext=false,ContextSize=32768,MaxTokens=8192,Temperature=0.7});
            var agent=new LaboratoryAgent(engine,new LaboratoryWorkspace((Environment.GetEnvironmentVariable("ORFEN_TEST_WORKSPACE")??throw new Exception("Workspace required")),Path.Combine(output,"operations")))
            {ArchiveRoot=Path.Combine(output,"archive"),Modules=new(){MemoryRead=true,MemoryWrite=MemoryWriteMode.OnRequest,InitialAnalysis=false,PeriodicAnalysis=false}};
            agent.ExecutionApprovalAsync=(_,_)=>Task.FromResult(false);
            string answer=await agent.RunAsync([new ChatMessage("user","Посмотри что за программа в папке проекта и расскажи простыми словами о ней мне потом")],timeout.Token);
            File.WriteAllText(Path.Combine(output,"result.json"),JsonSerializer.Serialize(new{answer,usage=agent.LastUsage,elapsedSeconds=clock.Elapsed.TotalSeconds,peakServerWorkingSetBytes=peak},new JsonSerializerOptions{WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping}));
            Console.WriteLine(answer);
        }
        finally{await engine.StopAsync();timeout.Cancel();await sampling;}
    }
}
