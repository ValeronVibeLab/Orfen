using System.Diagnostics;
using System.Text.Json;
using Orfen;

static class StageOneChecks
{
    sealed class TemplateStub:HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            string json=request.RequestUri!.AbsolutePath switch
            {
                "/apply-template"=>"""{"prompt":"synthetic"}""",
                "/tokenize"=>"""{"tokens":[1,2,3]}""",
                _=>throw new Exception("Unexpected local endpoint")
            };
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                {Content=new StringContent(json)});
        }
    }

    static void HybridParticipantRequests()
    {
        var human=new ChatMessage("user","Compare approaches.");
        var local=new ChatMessage("assistant","Use A."){ModelKey="local",ModelName="Qwen"};
        var api=new ChatMessage("assistant","Use B."){ModelKey="openai:model",ModelName="Luna"};
        var followup=new ChatMessage("user","Explain.");
        var history=JsonSerializer.Deserialize<ChatMessage[]>(JsonSerializer.Serialize(new[]{human,local,api,followup}))!;
        var unknown=ChatAttribution.ForHybridRecipient(new[]{new ChatMessage("assistant","Older reply")},"local");
        Check(unknown[0].role=="user"&&unknown[0].content.Contains("[Unattributed earlier assistant]"),"Unknown legacy author remains explicit");
        var forLocal=ChatAttribution.ForHybridRecipient(history,"local");
        var forApi=ChatAttribution.ForHybridRecipient(new[]{human,local},"openai:model");
        Check(forLocal.Count(m=>m.role=="assistant")==1&&forLocal[1].content=="Use A.","Own local response remains assistant");
        Check(forLocal[^1].content.Contains("External participant \"Luna\"")&&
            forLocal[^1].content.Contains("[Human user]\nExplain."),"Foreign and human contributions remain distinct when merged");
        Check(forApi.Length==1&&forApi[0].content.Contains("[Human user]")&&
            forApi[0].content.Contains("External participant \"Qwen\"")&&forApi[0].content.Contains("Use A."),"Second model receives first response");
        var apiFirstHistory=ChatAttribution.ForHybridRecipient(new[]{human,api},"local");
        Check(apiFirstHistory.Length==1&&apiFirstHistory[0].role=="user"&&
            apiFirstHistory[0].content.Contains("[Human user]")&&
            apiFirstHistory[0].content.Contains("External participant \"Luna\"")&&
            apiFirstHistory[0].content.Contains("Use B."),"GGUF receives API-first response as a foreign participant");
        string localInstructions=ChatAttribution.HybridInstructions("Qwen","Luna");
        string apiInstructions=ChatAttribution.HybridInstructions("Luna","Qwen");
        Check(localInstructions==ChatAttribution.HybridInstructions("Qwen","Luna")&&localInstructions!=apiInstructions,"Stable per-recipient instructions");
        using var template=new HttpClient(new TemplateStub()){BaseAddress=new Uri("http://localhost")};
        var engine=new HybridModelEngine();
        engine.UseDiagnosticClient(template,8192);
        var localContext=engine.BuildContextAsync(forLocal,true,"","",CancellationToken.None,localInstructions).GetAwaiter().GetResult();
        var localWire=JsonSerializer.SerializeToElement(LlamaServer.CreateRequest(localContext,false,null,new ModelProfile())).GetProperty("messages");
        Check(localWire[0].GetProperty("role").GetString()=="system"&&
            localWire[0].GetProperty("content").GetString()!.Contains("\"Qwen\"")&&
            localWire[2].GetProperty("role").GetString()=="assistant","GGUF request roles and identity");
        Console.WriteLine("Hybrid sample GGUF: "+JsonSerializer.Serialize(localWire.EnumerateArray()
            .Select(m=>new {role=m.GetProperty("role").GetString(),content=m.GetProperty("content").GetString()})));
        var oldKey=Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        try
        {
            Environment.SetEnvironmentVariable("OPENAI_API_KEY","synthetic-only");
            engine.ConnectCloudAsync("gpt-6-test").GetAwaiter().GetResult();
            engine.SelectTransport(ModelSourceKind.OpenAiApi);
            var apiContext=engine.BuildContextAsync(forApi,true,"","",CancellationToken.None,apiInstructions).GetAwaiter().GetResult();
            var wire=OpenAiApiEngine.ResponsesInput(apiContext).ToArray();
            Check(wire[0]!["role"]!.GetValue<string>()=="system"&&
                wire[0]!["content"]!.GetValue<string>().Contains("\"Luna\"")&&
                wire[1]!["role"]!.GetValue<string>()=="user"&&
                wire[1]!["content"]!.GetValue<string>().Contains("Use A."),"Responses request roles and identity");
            Console.WriteLine("Hybrid sample Responses: "+JsonSerializer.Serialize(wire));
            var plain=engine.BuildContextAsync(new[]{human},true,"","",CancellationToken.None).GetAwaiter().GetResult();
            Check(plain.All(m=>m.role!="system")&&plain[0].content==human.content,"Single-model context unchanged");
        }
        finally{Environment.SetEnvironmentVariable("OPENAI_API_KEY",oldKey);engine.StopAllAsync().GetAwaiter().GetResult();}
        Check(history[1].ModelName=="Qwen"&&history[2].ModelName=="Luna"&&history[0].content=="Compare approaches.","Stored history unchanged");
    }
    static void HybridConnectionStates()
    {
        // The local diagnostic client stands in for a loaded GGUF engine.
        using var http=new HttpClient();
        var engine=new HybridModelEngine();
        engine.UseDiagnosticClient(http,12345);
        var previous=Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        try
        {
            Environment.SetEnvironmentVariable("OPENAI_API_KEY","synthetic-test-key");
            engine.ConnectCloudAsync("gpt-5").GetAwaiter().GetResult();
            Check(!engine.IsCloud&&engine.ContextSize==12345,"Cloud connection must not change local routing");
            engine.SelectTransport(ModelSourceKind.OpenAiApi);
            Check(engine.IsCloud,"Explicit cloud selection");
            engine.DisconnectCloudAsync().GetAwaiter().GetResult();
            engine.SelectTransport(ModelSourceKind.LocalGguf);
            Check(engine.ContextSize==12345&&engine.SupportsTools,"Cloud disconnect must preserve local connection");
        }
        finally { Environment.SetEnvironmentVariable("OPENAI_API_KEY",previous); }
    }
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
    static void InteractionOrderContract()
    {
        string local=ModelSourceKind.LocalGguf,api=ModelSourceKind.OpenAiApi;
        foreach(var order in new[]{new[]{local,api},new[]{api,local}})
        {
            Check(ModelExecutionOrder.Participants(order,new[]{local,api}).SequenceEqual(order),
                $"Both active participants preserve the configured order: {string.Join(" -> ",order)}");
            Check(ModelExecutionOrder.Participants(order,new[]{local}).SequenceEqual(new[]{local}),
                "Only the active local participant is selected");
            Check(ModelExecutionOrder.Participants(order,new[]{api}).SequenceEqual(new[]{api}),
                "Only the active API participant is selected");
            Check(ModelExecutionOrder.Participants(order,Array.Empty<string>()).Length==0,
                "No active participants produces an empty roster for the caller's existing guard");
        }

        // These are opaque future participant IDs. Two may share a transport kind;
        // this verifies list ordering only, not runtime support for multiple engines.
        string[] futureRoster=["gguf:writer","gguf:reviewer","api:reviewer"];
        string[] futureOrder=["gguf:reviewer","api:reviewer","gguf:writer"];
        var normalized=ModelExecutionOrder.Normalize(futureOrder,futureRoster);
        Check(normalized.SequenceEqual(futureOrder)&&
            ModelExecutionOrder.Participants(normalized,futureRoster).SequenceEqual(futureOrder),
            "Opaque participant IDs retain order, including two IDs with the same source prefix");

        var preferences=new AppPreferences();
        var stableIds=preferences.Participants.Select(x=>x.ParticipantId).ToArray();
        preferences.ModelOrder=[local,api];
        preferences.ModelSource=ModelSourceKind.Both;
        preferences.LastModelPath="C:\\models\\replacement.gguf";
        Check(preferences.Participants.Select(x=>x.ParticipantId).Order(StringComparer.Ordinal).SequenceEqual(stableIds.Order(StringComparer.Ordinal))&&
            preferences.Participants.Select(x=>x.ParticipantId).SequenceEqual(new[]{ModelParticipantCatalog.LocalParticipantId,ModelParticipantCatalog.ApiParticipantId})&&
            preferences.Participants[0].ParticipantId==ModelParticipantCatalog.LocalParticipantId&&
            preferences.Participants[0].ModelReference==preferences.LastModelPath,
            "Replacing a model preserves its participant identity and order");
        var apiFirstPlan=ModelParticipantResolver.ResolveBySource(preferences.Participants,source=>source==api?"openai:test-model":source==local?"C:\\models\\replacement.gguf":null);
        Check(apiFirstPlan.IsReady&&apiFirstPlan.Targets.Select(x=>x.Source).SequenceEqual(new[]{local,api}),
            "Resolver returns active participants in canonical order");
        preferences.ModelOrder=[api,local];
        var reversePlan=ModelParticipantResolver.ResolveBySource(preferences.Participants,source=>source==api?"openai:test-model":source==local?"C:\\models\\replacement.gguf":null);
        Check(reversePlan.IsReady&&reversePlan.Targets.Select(x=>x.Source).SequenceEqual(new[]{api,local}),
            "Resolver preserves API-first order");
        preferences.ModelSource=api;
        var apiOnly=ModelParticipantResolver.ResolveBySource(preferences.Participants,source=>source==api?"openai:test-model":null);
        Check(apiOnly.IsReady&&apiOnly.Targets.Count==1&&apiOnly.Targets[0].ParticipantId==ModelParticipantCatalog.ApiParticipantId,
            "Only an active connected participant is resolved");
        var unavailable=ModelParticipantResolver.ResolveBySource(preferences.Participants,source=>null);
        Check(!unavailable.IsReady&&unavailable.Error?.Contains("No active model participant is ready",StringComparison.Ordinal)==true,
            "No active participant is executable when all configured runtimes are unavailable");
        var partial=ModelParticipantResolver.ResolveBySource(ModelParticipantCatalog.FactoryDefaults(),source=>source==local?"C:\\models\\ready.gguf":null);
        Check(partial.IsReady&&partial.Targets.Count==1&&partial.Targets[0].Source==local,
            "A ready active participant runs independently when the other active participant is unavailable");
        var mismatched=ModelParticipantResolver.ResolveBySource([
            new ModelParticipantSettings{ParticipantId=ModelParticipantCatalog.LocalParticipantId,SourceKind=local,ModelReference="C:\\models\\selected.gguf",IsActive=true}
        ],_=>"C:\\models\\loaded.gguf");
        Check(!mismatched.IsReady,"A different loaded GGUF cannot stand in for the selected GGUF");
        Check(ModelParticipantCatalog.ReferenceMatchesRuntime(api,"gpt-6-luna","openai:gpt-6-luna")&&
            ModelParticipantCatalog.ReferenceMatchesRuntime(local,"C:\\models\\ready.gguf","C:\\models\\READY.gguf"),
            "Selected and runtime references are compared by source-aware identity");
        var allOff=ModelParticipantResolver.ResolveBySource([
            new ModelParticipantSettings{ParticipantId=ModelParticipantCatalog.ApiParticipantId,SourceKind=api,IsActive=false},
            new ModelParticipantSettings{ParticipantId=ModelParticipantCatalog.LocalParticipantId,SourceKind=local,IsActive=false}
        ],_=>null);
        Check(!allOff.IsReady&&allOff.Error?.Contains("No model participants are active",StringComparison.Ordinal)==true,
            "All participants may be switched off without creating an executable plan");
        for(int mask=0;mask<16;mask++)
        {
            bool localActive=(mask&1)!=0,apiActive=(mask&2)!=0,localReady=(mask&4)!=0,apiReady=(mask&8)!=0;
            var matrix=ModelParticipantCatalog.FactoryDefaults().Select(item=>item.ParticipantId==ModelParticipantCatalog.LocalParticipantId
                ?item with{IsActive=localActive}:item with{IsActive=apiActive}).ToArray();
            var matrixPlan=ModelParticipantResolver.ResolveBySource(matrix,source=>source==local
                ?localReady?"C:\\models\\matrix.gguf":null
                :apiReady?"openai:matrix-api":null);
            int expected=(localActive&&localReady?1:0)+(apiActive&&apiReady?1:0);
            Check(matrixPlan.Targets.Count==expected&&matrixPlan.IsReady==(expected>0),
                $"Participant availability matrix state {mask} resolves only active ready participants");
        }
        preferences.Participants=[];
        Check(ModelParticipantResolver.ResolveBySource(preferences.Participants,_=>null).Error?.Contains("No model participants",StringComparison.Ordinal)==true,
            "An empty canonical roster is retained and cannot execute");
        ModelParticipantSettings[] future=[
            new ModelParticipantSettings{ParticipantId="writer",SourceKind=local,ModelReference="a.gguf",IsActive=false},
            new ModelParticipantSettings{ParticipantId="reviewer",SourceKind=local,ModelReference="b.gguf",IsActive=false},
            new ModelParticipantSettings{ParticipantId=ModelParticipantCatalog.LocalParticipantId,SourceKind=local,IsActive=true}
        ];
        var futurePrefs=new AppPreferences{Participants=future.ToList()};
        Check(futurePrefs.Participants.Count==3&&futurePrefs.Participants[0].ParticipantId=="writer"&&
            futurePrefs.Participants[1].ParticipantId=="reviewer"&&
            ModelParticipantResolver.ResolveBySource(futurePrefs.Participants,_=>"C:\\models\\one.gguf").Targets.Count==1,
            "Multiple same-source participant identities are preserved without launching extra runtimes");
        var canonical=JsonSerializer.Deserialize<AppPreferences>(JsonSerializer.Serialize(futurePrefs))!;
        Check(canonical.Participants.Select(x=>x.ParticipantId).SequenceEqual(futurePrefs.Participants.Select(x=>x.ParticipantId)),
            "Canonical participant IDs survive JSON round trip");
    }
    static void ChatAttributionChecks()
    {
        var user=new ChatMessage("user","Question");
        var local=new ChatMessage("assistant","Local answer"){ModelKey="local",ModelName="Local"};
        var api=new ChatMessage("assistant","API answer"){ModelKey="openai:model",ModelName="API"};
        var toApi=ChatAttribution.ForRecipient(new[]{user,local},"openai:model");
        Check(toApi.Length==1&&toApi[0].role=="user"&&toApi[0].content.Contains("Model Local response")&&toApi[0].content.Contains("Question"),"Foreign response passed with current request");
        var toLocal=ChatAttribution.ForRecipient(new[]{user,local,api},"local");
        Check(toLocal.Length==3&&toLocal[1].role=="assistant"&&toLocal[2].role=="user"&&toLocal[2].content.Contains("Model API response"),"Own and foreign authors distinguished");
        var restored=JsonSerializer.Deserialize<ChatMessage>(JsonSerializer.Serialize(local))!;
        Check(restored.ModelKey=="local"&&restored.ModelName=="Local"&&restored.Id==local.Id,"Author round trip");
        var legacy=new ChatSession{Messages=[new ChatMessage("assistant","Old") ]};
        legacy.Measurements.Add(new ModelResponseMeasurement{MessageId=legacy.Messages[0].Id,ModelKey="openai:model",ModelName="API"});
        ChatStorage.RestoreLegacy(legacy);
        Check(legacy.Messages[0].ModelName=="API","Legacy author restored from measurement");
    }

    public static void Unit()
    {
        InteractionOrderContract();
        var defaultOrder=ModelExecutionOrder.Normalize(null,ModelExecutionOrder.CurrentModels);
        Check(defaultOrder.SequenceEqual(ModelExecutionOrder.CurrentModels),"Legacy preferences keep default order");
        Check(!ModelExecutionOrder.Move(new List<string>{ModelSourceKind.LocalGguf},ModelSourceKind.LocalGguf,-1)&&
            !ModelExecutionOrder.Move(new List<string>{ModelSourceKind.LocalGguf},ModelSourceKind.LocalGguf,1),
            "A single model has no available move");
        Check(ModelExecutionOrder.Move(defaultOrder,ModelSourceKind.OpenAiApi,-1)&&
            defaultOrder.SequenceEqual(new[]{ModelSourceKind.OpenAiApi,ModelSourceKind.LocalGguf}),"API moves above GGUF");
        Check(!ModelExecutionOrder.Move(defaultOrder,ModelSourceKind.OpenAiApi,-1)&&
            ModelExecutionOrder.Move(defaultOrder,ModelSourceKind.OpenAiApi,1)&&
            defaultOrder.SequenceEqual(ModelExecutionOrder.CurrentModels),"Boundary and reverse movement");
        var expanded=ModelExecutionOrder.Normalize(new[]{ModelSourceKind.OpenAiApi,ModelSourceKind.LocalGguf,ModelSourceKind.OpenAiApi},
            new[]{ModelSourceKind.LocalGguf,ModelSourceKind.OpenAiApi,"future-model"});
        Check(expanded.SequenceEqual(new[]{ModelSourceKind.OpenAiApi,ModelSourceKind.LocalGguf,"future-model"})&&
            ModelExecutionOrder.Move(expanded,ModelSourceKind.LocalGguf,1)&&expanded[^1]==ModelSourceKind.LocalGguf,
            "Order storage supports a future participant without duplicate entries");
        var apiFirst=new[]{ModelSourceKind.OpenAiApi,ModelSourceKind.LocalGguf};
        Check(ModelExecutionOrder.Participants(apiFirst,ModelExecutionOrder.CurrentModels).SequenceEqual(apiFirst)&&
            ModelExecutionOrder.Participants(apiFirst,new[]{ModelSourceKind.LocalGguf}).SequenceEqual(new[]{ModelSourceKind.LocalGguf}),
            "Execution follows visual order and skips inactive participants");
        var savedOrder=JsonSerializer.Deserialize<AppPreferences>(JsonSerializer.Serialize(new AppPreferences{ModelOrder=apiFirst.ToList()}))!;
        Check(savedOrder.ModelOrder.SequenceEqual(apiFirst),"Model order persists in preferences");
        Check(ModelSourceKind.FromParticipation(true,false)==ModelSourceKind.LocalGguf&&
            ModelSourceKind.FromParticipation(false,true)==ModelSourceKind.OpenAiApi&&
            ModelSourceKind.FromParticipation(true,true)==ModelSourceKind.Both&&
            ModelSourceKind.FromParticipation(false,false)==null,"Participation modes and last participant guard");
        Check(ModelSourceKind.NormalizeMode(ModelSourceKind.Both)==ModelSourceKind.Both,"Hybrid mode persists");
        var recent=new List<LocalModelHistoryEntry>();
        var first=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"Orfen-test","a.gguf");
        var second=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"Orfen-test","b.gguf");
        LocalModelHistory.Remember(recent,first);
        LocalModelHistory.Remember(recent,second);
        LocalModelHistory.Remember(recent,first.ToUpperInvariant());
        var restored=JsonSerializer.Deserialize<AppPreferences>(JsonSerializer.Serialize(new AppPreferences{LocalModelHistory=recent,ModelSource=ModelSourceKind.Both}))!;
        Check(restored.LocalModelHistory.Count==2&&string.Equals(restored.LocalModelHistory[0].Path,first,StringComparison.OrdinalIgnoreCase)&&
            restored.ModelSource==ModelSourceKind.Both,"Recent models deduplicate, reorder and serialize");
        HybridParticipantRequests();
        HybridConnectionStates();
        ChatAttributionChecks();
        HybridExecutionChecks();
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
    static void HybridExecutionChecks()
    {
        string root=Path.Combine(Path.GetTempPath(),"Orfen-handoff-check-"+Guid.NewGuid().ToString("N"));
        var chat=Guid.NewGuid();var user=new ChatMessage("user","Update file");
        try
        {
            var archive=new AgentHistoryArchive(root,user.Id);
            archive.Record("dialogue-link",new{chatId=chat,messageId=user.Id,modelKey="local"});
            archive.Record("dialogue-assistant",new{role="assistant",content="",tool_calls=new[]{
                new{id="a",type="function",function=new{name="write_file",arguments="{\"path\":\"a\",\"content\":\"x\"}"}},
                },_responses_output=new object[]{new{type="reasoning",encrypted_content="private"}}});
            archive.Record("dialogue-tool",new{id="a",message=new{role="tool",tool_call_id="a",content="created"},success=true});
            var foreign=AgentHistoryArchive.RestoreDialogue(root,chat,new[]{user},"openai:api",true);
            Check(!JsonSerializer.Serialize(foreign.Messages).Contains("private"),"Foreign reasoning omitted");
            var actions=AgentHistoryArchive.CompletedActions(foreign);
            Check(actions.Count==1&&actions[0].Name=="write_file","Successful action available for handoff");
            var local=AgentHistoryArchive.RestoreDialogue(root,chat,new[]{user},"local",false);
            Check(!JsonSerializer.Serialize(local.Messages).Contains("_responses_output"),"Local wire strips Responses fields");
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
        try
        {
            var a=MonitoringData.Loading("llama-server","test.gguf",()=>AgentResourceSample.Capture(null));MonitoringData.Ready(a);
            var b=MonitoringData.Loading("OpenAI API","test-api",()=>AgentResourceSample.Capture(null));MonitoringData.Ready(b);
            var metric=new TaskMetrics(Guid.NewGuid(),Guid.NewGuid(),"test",1000,DateTimeOffset.UtcNow,1,"completed",false,[],[],[],[],0,0);
            MonitoringData.Observe(a,metric,true);
            Check(MonitoringData.Live().Session.Requests==0,"Inactive model does not affect active totals");
            MonitoringData.Activate(a);
            Check(MonitoringData.Live().CurrentOrLastTask?.TaskId==metric.TaskId,"Model session restored");
            MonitoringData.Activate(b);
            Check(MonitoringData.Live().Model?.Name=="test-api","Other model remains independent");
        }
        finally{MonitoringData.Unloaded();}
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
