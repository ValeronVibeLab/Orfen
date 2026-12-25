
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Orfen;

static class StageFourChecks
{
    static void Check(bool condition,string message){if(!condition)throw new Exception(message);}
    sealed class FakeTransport(bool cloud):HttpMessageHandler
    {
        internal readonly List<JsonObject> Requests=[];
        internal int Turns;
        internal int FailAt=-1;
        internal bool ReplaceScenario;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            string path=request.RequestUri!.AbsolutePath;
            JsonObject body=JsonNode.Parse(await request.Content!.ReadAsStringAsync(token))!.AsObject();
            JsonNode reply;
            if(path=="/apply-template")reply=new JsonObject{["prompt"]="synthetic prompt"};
            else if(path=="/tokenize")reply=new JsonObject{["tokens"]=new JsonArray(Enumerable.Range(0,20).Select(i=>(JsonNode?)JsonValue.Create(i)).ToArray())};
            else if(cloud&&path=="/v1/responses/input_tokens")reply=new JsonObject{["input_tokens"]=100};
            else
            {
                Check(cloud?path=="/v1/responses":path=="/v1/chat/completions","Unexpected endpoint "+path);
                Requests.Add(body);
                int turn=Turns++;
                if(turn==FailAt)throw new HttpRequestException("synthetic transport failure");
                string? name=null;
                object? args=null;
                if(ReplaceScenario)
                {
                    if(!cloud&&turn==0){name="replace_file";args=new{path="sample.txt",content="first"};}
                    else if(cloud&&turn<3){name="replace_file";args=new{path="sample.txt",content=turn==1?"second":"first"};}
                }
                else if(!cloud)
                {
                    if(turn==0){name="task_manage";args=new{action="create",title="Hybrid task"};}
                    else if(turn==1){name="memory_write";args=new{section="Project",id="p",text="Shared state"};}
                    else if(turn==2){name="write_file";args=new{path="sample.txt",content="first"};}
                }
                else
                {
                    if(turn==0){name="write_file";args=new{path="sample.txt",content="first"};}
                    else if(turn==1){name="memory_read";args=new{section="Project",id="p"};}
                }
                object usage=cloud
                    ?new{input_tokens=100,output_tokens=10,input_tokens_details=new{cached_tokens=40,cache_write_tokens=5}}
                    :(object)new{prompt_tokens=80,completion_tokens=8,prompt_tokens_details=new{cached_tokens=20}};
                if(cloud)
                {
                    object[] output=name==null
                        ?[new{type="message",role="assistant",content=new[]{new{type="output_text",text="API done"}}}]
                        :[new{type="function_call",call_id="api-"+turn,name,arguments=JsonSerializer.Serialize(args)}];
                    reply=JsonSerializer.SerializeToNode(new{status="completed",output,usage})!;
                }
                else
                {
                    object message=name==null?new{role="assistant",content="Local done"}
                        :(object)new{role="assistant",content="",tool_calls=new[]{new{id="local-"+turn,type="function",function=new{name,arguments=args}}}};
                    reply=JsonSerializer.SerializeToNode(new{choices=new[]{new{message,finish_reason=name==null?"stop":"tool_calls"}},usage})!;
                }
            }
            return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(reply.ToJsonString(),Encoding.UTF8,"application/json")};
        }
    }

    static void SetPassport(out Action restore)
    {
        var type=typeof(LaboratoryEnvironmentPassport);
        FieldInfo Field(string name)=>type.GetField(name,BindingFlags.NonPublic|BindingFlags.Static)!;
        var cached=Field("cached");var expires=Field("expires");var path=Field("cachePath");
        var oldCached=cached.GetValue(null);var oldExpires=expires.GetValue(null);var oldPath=path.GetValue(null);
        cached.SetValue(null,new LaboratoryEnvironmentPassport("Synthetic environment","synthetic"));
        expires.SetValue(null,DateTimeOffset.UtcNow.AddMinutes(10));
        path.SetValue(null,Environment.GetEnvironmentVariable("PATH")+"|"+Environment.GetEnvironmentVariable("PATH",EnvironmentVariableTarget.User)+"|"+Environment.GetEnvironmentVariable("PATH",EnvironmentVariableTarget.Machine));
        restore=()=>{cached.SetValue(null,oldCached);expires.SetValue(null,oldExpires);path.SetValue(null,oldPath);};
    }

    static async Task Integration()
    {
        // The standard test runner marks its temporary output portable. Never write to a user's profile.
        if(!OrfenData.IsPortable||!Path.GetFullPath(AppContext.BaseDirectory).StartsWith(Path.GetFullPath(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase))
            throw new Exception("Hybrid integration requires the temporary portable test runner.");
        string root=Path.Combine(Path.GetTempPath(),"Orfen-stage4-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var oldKey=Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        bool oldInspect=ContextInspector.Enabled;string? oldDirectory=ContextInspector.TestDirectory;
        SetPassport(out var restorePassport);
        try
        {
            Environment.SetEnvironmentVariable("OPENAI_API_KEY","synthetic-only");
            ContextInspector.Enabled=true;ContextInspector.TestDirectory=Path.Combine(root,"inspector");
            using var localHandler=new FakeTransport(false);using var cloudHandler=new FakeTransport(true);
            using var localHttp=new HttpClient(localHandler){BaseAddress=new Uri("http://localhost")};
            using var cloudHttp=new HttpClient(cloudHandler);
            var engine=new HybridModelEngine(null,cloudHttp);
            string localPath=Path.Combine(root,"fake.gguf");
            // Connect cloud while local is selected, then attach local while cloud is selected.
            await engine.ConnectCloudAsync("gpt-6-test");
            Check(!engine.IsCloud,"Connecting cloud must not change routing");
            engine.SelectTransport(ModelSourceKind.OpenAiApi);
            var cloudSession=MonitoringData.Binding().Id;
            Check(cloudSession.HasValue,"Cloud connected while inactive has a monitoring session");
            engine.UseDiagnosticClient(localHttp,8192,localPath);
            Check(MonitoringData.Binding().Id==cloudSession,"Inactive local attachment preserves cloud monitoring");
            engine.SelectTransport(ModelSourceKind.LocalGguf);
            var localSession=MonitoringData.Binding().Id;
            Check(localSession.HasValue&&localSession!=cloudSession&&engine.ContextSize==8192,"Independent local context and session");
            var workspace=new LaboratoryWorkspace(Path.Combine(root,"workspace"),Path.Combine(root,"workspace-history"));
            var agent=new LaboratoryAgent(engine,workspace){ArchiveRoot=Path.Combine(root,"archive"),CurrentModelName="Local",
                Modules=new(){InitialAnalysis=false,PeriodicAnalysis=false,MemoryRead=true,MemoryWrite=MemoryWriteMode.Automatic}};
            var user=new ChatMessage("user","Create a file and remember the project.");
            var chat=Guid.NewGuid();var token=CancellationToken.None;
            var first=await agent.RunAsync([user],token,sourceHistory:[user],chatId:chat,messageId:user.Id);
            Check(first=="Local done"&&agent.LastRunCanHandoff,"Local agent completed");
            Check(File.ReadAllText(Path.Combine(workspace.RootPath,"sample.txt"))=="first","First action executed");
            var firstMetrics=agent.LastMetrics!;
            engine.SelectTransport(ModelSourceKind.OpenAiApi);
            Check(MonitoringData.Binding().Id==cloudSession&&engine.ContextSize!=8192,"Cloud context and monitoring are independent");
            agent.CurrentModelName="Cloud";
            var assistant=new ChatMessage("assistant",first){ModelKey=ModelIdentity.FromPath(localPath).Key,ModelName="Local"};
            var second=await agent.RunAsync([user,assistant],token,sourceHistory:[user,assistant],chatId:chat,messageId:assistant.Id,handoff:true);
            Check(second=="API done"&&agent.LastRunCanHandoff,"Cloud agent completed");
            Check(File.ReadAllText(Path.Combine(workspace.RootPath,"sample.txt"))=="first","Handoff did not repeat write");
            var wire=string.Join("\n",cloudHandler.Requests.Select(x=>x.ToJsonString()));
            Check(wire.Contains("function_call_output")&&wire.Contains("Shared state")&&!wire.Contains("_responses_output"),"Cross-transport tool results and shared memory");
            Check(wire.Contains("not executed again"),"Duplicate action returns previous result");
            var tasks=new TaskMemorySession(agent.ArchiveRoot!,chat,new ReflectivePlan{Modules=new MemoryModuleOptions()});
            using var read=JsonDocument.Parse("""{"section":"Project","id":"p"}""");
            Check(tasks.Read(read.RootElement).Contains("Shared state"),"Task memory survived handoff");
            var taskSnapshots=tasks.ReadSnapshots();
            Check(taskSnapshots.Count==1&&taskSnapshots[0].Task.Id==tasks.ActiveTaskId&&taskSnapshots[0].Document==tasks.ActiveDocument,
                "Task archive snapshot must expose validated current task memory.");
            var editedDocument=System.Text.Json.Nodes.JsonNode.Parse(tasks.ActiveDocument!)!.AsObject();
            editedDocument["project"]![0]!["description"]="edited from memory settings";
            tasks.ReplaceActiveDocument(editedDocument.ToJsonString());
            var invalidDocument=System.Text.Json.Nodes.JsonNode.Parse(tasks.ActiveDocument!)!.AsObject();
            invalidDocument["project"]!.AsArray().Add(System.Text.Json.Nodes.JsonNode.Parse("""{"id":"p","description":"duplicate"}"""));
            bool invalidRejected=false;try{tasks.ReplaceActiveDocument(invalidDocument.ToJsonString());}catch(FormatException){invalidRejected=true;}
            Check(invalidRejected&&tasks.ActiveDocument!.Contains("edited from memory settings",StringComparison.Ordinal),
                "Invalid manual memory edit must be rejected without changing the active document.");
            var restoredTasks=new TaskMemorySession(agent.ArchiveRoot!,chat,new ReflectivePlan{Modules=new MemoryModuleOptions()});
            Check(restoredTasks.ActiveDocument!.Contains("edited from memory settings",StringComparison.Ordinal),
                "Manual working-memory edit must persist through the existing validated task store.");
            var otherChatTasks=new TaskMemorySession(agent.ArchiveRoot!,Guid.NewGuid(),new ReflectivePlan{Modules=new MemoryModuleOptions()});
            Check(!otherChatTasks.HasActive&&otherChatTasks.ReadSnapshots().Count==0,
                "Task memory archive must remain isolated when the selected chat changes.");
            var archivedOperations=AgentHistoryArchive.ReadDialogueOperations(agent.ArchiveRoot!,chat);
            Check(archivedOperations.Any(operation=>operation.Tool=="write_file"&&operation.Result.Contains("sample.txt",StringComparison.Ordinal)),
                "Operation archive must project chat-linked tool calls and results.");
            Check(firstMetrics.Model=="Local"&&agent.LastMetrics!.Model=="Cloud"&&agent.LastMetrics.CachedSum>0,"Per-model usage");
            Check(Directory.GetFiles(ContextInspector.TestDirectory!,"request.json",SearchOption.AllDirectories).Length>0,"Inspector captured requests");
            engine.SelectTransport(ModelSourceKind.LocalGguf);
            Check(MonitoringData.Binding().Id==localSession,"Local session restored");
            await engine.DisconnectCloudAsync();
            Check(engine.ContextSize==8192&&MonitoringData.Binding().Id==localSession,"Disconnect cloud preserves local");
            engine.SelectTransport(ModelSourceKind.OpenAiApi);await engine.ConnectCloudAsync("gpt-6-test");
            await engine.DisconnectLocalAsync();
            Check(engine.IsCloud&&MonitoringData.Binding().Id.HasValue,"Disconnect local preserves cloud");
            await engine.StopAllAsync();

            // A repeated mutation becomes necessary after an intervening change.
            using var nextLocalHandler=new FakeTransport(false){ReplaceScenario=true};
            using var nextLocalHttp=new HttpClient(nextLocalHandler){BaseAddress=new Uri("http://localhost")};
            cloudHandler.Turns=0;cloudHandler.ReplaceScenario=true;
            engine.UseDiagnosticClient(nextLocalHttp,8192,localPath);
            await engine.ConnectCloudAsync("gpt-6-test");
            engine.SelectTransport(ModelSourceKind.LocalGguf);
            var replaceWorkspace=new LaboratoryWorkspace(Path.Combine(root,"replace"),Path.Combine(root,"replace-history"));
            string replaceFile=Path.Combine(replaceWorkspace.RootPath,"sample.txt");
            File.WriteAllText(replaceFile,"initial");
            var replaceAgent=new LaboratoryAgent(engine,replaceWorkspace){ArchiveRoot=Path.Combine(root,"replace-archive"),Modules=agent.Modules};
            var replaceUser=new ChatMessage("user","Edit the file.");
            var replaceChat=Guid.NewGuid();
            var replaced=await replaceAgent.RunAsync([replaceUser],token,sourceHistory:[replaceUser],chatId:replaceChat,messageId:replaceUser.Id);
            engine.SelectTransport(ModelSourceKind.OpenAiApi);
            var replaceAnswer=new ChatMessage("assistant",replaced){ModelKey=ModelIdentity.FromPath(localPath).Key};
            await replaceAgent.RunAsync([replaceUser,replaceAnswer],token,sourceHistory:[replaceUser,replaceAnswer],chatId:replaceChat,messageId:replaceAnswer.Id,handoff:true);
            Check(File.ReadAllText(replaceFile)=="first","A necessary repeat after a state change is allowed");

            // A failed transport leaves the already executed operations and task state recoverable.
            nextLocalHandler.Turns=0;nextLocalHandler.ReplaceScenario=false;nextLocalHandler.FailAt=3;
            engine.SelectTransport(ModelSourceKind.LocalGguf);
            var interruptedWorkspace=new LaboratoryWorkspace(Path.Combine(root,"interrupted"),Path.Combine(root,"interrupted-history"));
            var interruptedAgent=new LaboratoryAgent(engine,interruptedWorkspace){ArchiveRoot=Path.Combine(root,"interrupted-archive"),Modules=agent.Modules};
            var interruptedUser=new ChatMessage("user","Create a file and remember the project.");
            var interruptedChat=Guid.NewGuid();
            try
            {
                await interruptedAgent.RunAsync([interruptedUser],token,sourceHistory:[interruptedUser],chatId:interruptedChat,messageId:interruptedUser.Id);
                throw new Exception("Expected synthetic transport failure");
            }
            catch(HttpRequestException){}
            Check(!interruptedAgent.LastRunCanHandoff&&File.ReadAllText(Path.Combine(interruptedWorkspace.RootPath,"sample.txt"))=="first","Partial execution retained");
            var continuation=new ChatMessage("user","Continue.");
            engine.SelectTransport(ModelSourceKind.OpenAiApi);
            Check(interruptedAgent.PreviousExecutorHistory([interruptedUser,continuation],interruptedChat,engine.ActiveModelKey!)?.Count==2,
                "Interrupted task can be handed to the other executor without a final assistant message");
            await engine.StopAllAsync();
        }
        finally
        {
            restorePassport();Environment.SetEnvironmentVariable("OPENAI_API_KEY",oldKey);
            ContextInspector.Enabled=oldInspect;ContextInspector.TestDirectory=oldDirectory;
            MonitoringData.Unloaded();
            if(Directory.Exists(root))Directory.Delete(root,true);
        }
    }
    static void Projection()
    {
        using var doc=JsonDocument.Parse("""{"role":"assistant","content":"","tool_calls":[{"id":"a","type":"function","function":{"name":"write_file","arguments":{"path":"a.txt","content":"x"}}}]}""");
        var normalized=JsonSerializer.SerializeToElement(AgentHistoryArchive.ReadableAssistantMessage(doc.RootElement));
        Check(normalized.GetProperty("tool_calls")[0].GetProperty("function").GetProperty("arguments").ValueKind==JsonValueKind.String,"Object arguments normalized");
        var timing=new ServerTiming(100,10,40,60,null,null){CacheWriteTokens=5};
        Check(timing.OrdinaryInputTokens==55,"Cache accounting");
    }
    public static void Unit()
    {
        Projection();
        try{Integration().GetAwaiter().GetResult();}
        catch(Exception e){throw new Exception(e.ToString(),e);}
    }
}
