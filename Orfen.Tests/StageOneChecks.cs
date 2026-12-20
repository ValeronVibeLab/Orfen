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
        var limits=new AgentExecutionOptions(MaxIterations:2);
        Check(!limits.IterationLimitReached(1)&&limits.IterationLimitReached(2)&&
            !new AgentExecutionOptions().IterationLimitReached(100000),"Agent iteration limits");
        var review=new AgentModuleSettings{PeriodicAnalysis=true,AnalysisInterval=2};
        Check(!review.ReviewDue(1)&&review.ReviewDue(2),"Periodic analysis uses work iterations");
        Check(settings.MemoryRead&&settings.CanWrite(false)&&settings.CanWrite(true),"Default permission");
        settings.MemoryWrite=MemoryWriteMode.OnRequest;Check(!settings.CanWrite(false)&&settings.CanWrite(true),"OnRequest");
        settings.MemoryWrite=MemoryWriteMode.Off;Check(!settings.CanWrite(true),"Off");
        settings.MemoryWrite=MemoryWriteMode.Automatic;Check(settings.CanWrite(false),"Automatic");
        var modules=new MemoryModuleOptions();
        var plan=new ReflectivePlan{Modules=modules};
        var schemas=LaboratoryToolArgumentValidator.CreateSchemas(ReflectivePlan.MemoryTools());
        string ValidatedWrite(object args)
        {
            var json=JsonSerializer.SerializeToElement(args);
            var error=LaboratoryToolArgumentValidator.Validate("memory_write",json,schemas,modules);
            Check(error==null,"Memory write validation: "+error);
            return plan.MemoryWrite(json);
        }
        foreach(var section in new[]{"Progress","Completion Criteria"})
        {
            Check(ValidatedWrite(new{section,id="item",text="Task requirement"}).Contains("created"),section+" create");
            string status=section=="Progress"?"Completed":"Verified";
            Check(ValidatedWrite(new{section,id="item",field="status",value=status}).Contains("updated"),section+" status");
            string storage=section.ToLowerInvariant().Replace(' ','_');
            Check(plan.Document![storage]![0]!["status"]!.ToString()==status,section+" stored status");
        }
        var invalid=JsonSerializer.SerializeToElement(new{section="Unknown",text="x"});
        Check(LaboratoryToolArgumentValidator.Validate("memory_write",invalid,schemas,modules)!=null,"Unknown section");
        Check(ValidatedWrite(new{section="Progress",id="item",field="status",value="Invalid"}).StartsWith("ERROR:"),"Invalid progress status");
        Check(ValidatedWrite(new{section="Completion Criteria",id="item",field="status",value="Invalid"}).StartsWith("ERROR:"),"Invalid criterion status");
        string Write(string json){using var d=JsonDocument.Parse(json);return plan.MemoryWrite(d.RootElement);}
        Check(Write("""{"section":"Project","id":"a","text":"Привет"}""").Contains("created"),"Create");
        int version=plan.Version;
        Check(Write("""{"section":"Project","id":"a","text":"Привет"}""").Contains("unchanged")&&plan.Version==version,"No-op revision");
        Check(Write("""{"section":"Project","id":"a","text":"Обновлено"}""").Contains("updated"),"Update");
        TaskMemoryLifecycle();
        HistoryProjectionAndRestore();
        Check(ToolResultDelivery.Allocate(new[]{100,10,20},80).SequenceEqual(new[]{50,10,20}),"Fair sharing");
        string big=new string('я',30000);var id=Guid.NewGuid();
        Check(!ToolResultDelivery.PrepareTokens(big,id,40000,30000).Partial,"Large full result");
        var partial=ToolResultDelivery.PrepareTokens(big,id,500,30000);
        Check(partial.Partial&&partial.Text.Contains(id.ToString()),"Continuation");
        Check(ToolResultDelivery.Page(big,id,0,int.MaxValue).EndsWith(big),"Full page");
    }
    static void HistoryProjectionAndRestore()
    {
        string root=Path.Combine(Path.GetTempPath(),"Orfen-history-check-"+Guid.NewGuid().ToString("N"));
        Guid chat=Guid.NewGuid();var user=new ChatMessage("user","Task");
        try
        {
            var archive=new AgentHistoryArchive(root,user.Id);
            archive.Record("dialogue-link",new{chatId=chat,messageId=user.Id});
            var calls=new[]{new{id="a",type="function",function=new{name="read_file",arguments="{}"}},
                new{id="b",type="function",function=new{name="read_file",arguments="{}"}}};
            var output=new object[]{new{type="reasoning",encrypted_content="secret"},
                new{type="function_call",call_id="a",name="read_file",arguments="{}"},
                new{type="function_call",call_id="b",name="read_file",arguments="{}"}};
            var assistant=new{role="assistant",content="",tool_calls=calls,_responses_output=output};
            archive.Record("dialogue-assistant",assistant);
            archive.Record("dialogue-tool",new{id="a",message=new{role="tool",tool_call_id="a",content="result"},success=true});
            var restored=AgentHistoryArchive.RestoreDialogue(root,chat,new[]{user});
            var wire=OpenAiApiEngine.ResponsesInput(restored.Messages).ToJsonString();
            Check(wire.Contains("secret")&&wire.Contains("\"call_id\":\"a\"")&&!wire.Contains("\"call_id\":\"b\""),"Restore only completed calls and reasoning");
            var plan=new ReflectivePlan();plan.RecordMessage(assistant);
            string view=plan.ReadMessages(JsonSerializer.SerializeToElement(new{}));
            Check(!view.Contains("_responses_output")&&!view.Contains("encrypted_content")&&!view.Contains("secret")&&view.Contains("read_file"),"History readable projection");
            Check(File.ReadAllText(Path.Combine(root,user.Id.ToString("N"),"history.jsonl")).Contains("secret"),"Archive retains original");
        }
        finally { if(Directory.Exists(root))Directory.Delete(root,true); }
    }
    static void TaskMemoryLifecycle()
    {
        string root=Path.Combine(Path.GetTempPath(),"Orfen-task-check-"+Guid.NewGuid().ToString("N"));
        Guid chat=Guid.NewGuid();
        try
        {
            var plan=new ReflectivePlan{Modules=new MemoryModuleOptions()};
            var session=new TaskMemorySession(root,chat,plan);
            JsonElement J(object value)=>JsonSerializer.SerializeToElement(value);
            // Omit optional properties when absent.
            string Action(string action,Guid? id=null,string? title=null)
            {
                var args=new Dictionary<string,object>{{"action",action}};
                if(id.HasValue)args["task_id"]=id.Value;
                if(title!=null)args["title"]=title;
                return session.Manage(J(args),true,true);
            }
            Guid Create(string title)=>JsonDocument.Parse(Action("create",title:title)).RootElement.GetProperty("id").GetGuid();
            Check(session.Write(J(new{section="Project",text="x"})).Contains("no active task"),"No active task");
            Guid first=Create("First");
            Check(JsonSerializer.Serialize(session.Current()).Contains(first.ToString()),"Active metadata after create");
            Check(session.Write(J(new{section="Progress",id="p",text="Work"})).Contains("created"),"Task write");
            Guid second=Create("Second");
            Check(JsonSerializer.Serialize(session.Current()).Contains(second.ToString()),"Active metadata after switch");
            Check(session.Read(J(new{task_id=first,section="Progress",id="p"})).Contains("Work"),"Archive read");
            Check(session.Write(J(new{section="Project",id="q",text="Second data"})).Contains("created"),"Second write");
            plan=new ReflectivePlan{Modules=new MemoryModuleOptions()};
            session=new TaskMemorySession(root,chat,plan);
            Check(session.Read(J(new{section="Project",id="q"})).Contains("Second data"),"Restart restore");
            string file=Path.Combine(root,"Tasks",chat.ToString("N"),first.ToString("N"),"memory-current.json");
            string valid=File.ReadAllText(file);
            File.WriteAllText(file,"{broken");
            Check(Action("activate",first).StartsWith("ERROR:"),"Corrupt archive rejected");
            Check(session.Read(J(new{section="Project",id="q"})).Contains("Second data"),"Failed switch preserves active");
            File.WriteAllText(file,valid);
            Check(!Action("activate",first).StartsWith("ERROR:"),"Activate archive");
            Check(session.Read(J(new{section="Progress",id="p"})).Contains("Work"),"Activated content");
            Check(!Action("archive",first).StartsWith("ERROR:"),"Archive active");
            session=new TaskMemorySession(root,chat,new ReflectivePlan{Modules=new MemoryModuleOptions()});
            Check(session.Read(J(new{})).Contains("no active task"),"Archived restart");
            Check(session.Read(J(new{task_id=second,section="Project",id="q"})).Contains("Second data"),"Archived after restart");
            File.WriteAllText(Path.Combine(root,"Tasks",chat.ToString("N"),"tasks.json"),"{broken");
            session=new TaskMemorySession(root,chat,new ReflectivePlan{Modules=new MemoryModuleOptions()});
            Check(session.Read(J(new{})).Contains("restoration failed"),"Corrupt index distinguished");
            Check(Action("create",title:"Do not overwrite").StartsWith("ERROR:"),"Corrupt index preserved");
        }
        finally { if(Directory.Exists(root))Directory.Delete(root,true); }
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
