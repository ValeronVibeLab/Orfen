using System.Net;
using System.Text;
using System.Text.Json;
using Orfen;

static class DialogueHistoryChecks
{
    public static async Task Run(string root,Action<bool,string> check)
    {
        string archive=Path.Combine(root,"dialogue-archive"), workspace=Path.Combine(root,"dialogue-work");
        Guid chat=Guid.NewGuid();
        using var handler=new DialogueHandler();
        using var http=new HttpClient(handler){BaseAddress=new Uri("http://localhost")};
        var engine=new HybridModelEngine();engine.UseDiagnosticClient(http);
        LaboratoryAgent NewAgent()=>new(engine,new LaboratoryWorkspace(workspace,Path.Combine(root,"dialogue-ops")))
            {ArchiveRoot=archive,Modules=new(){MemoryWrite=MemoryWriteMode.Automatic,InitialAnalysis=true}};
        var u1=new ChatMessage("user","Create the program");
        var a1=new ChatMessage("assistant","Program created");
        var u2=new ChatMessage("user","Where is it?");
        var u3=new ChatMessage("user","Another question");
        handler.Mode=1;
        var observedAgent=NewAgent();
        handler.Observe=()=>{var state=ContextComponents.Read(new(),observedAgent);check(state["environment"].Available&&state["tools"].Available&&state["task_state"].Available&&state["operation_registry"].Available,"live agent context unavailable");};
        check(await observedAgent.RunAsync([u1],CancellationToken.None,null,[u1],chat,u1.Id)=="Done","first task");
        handler.Observe=null;
        check(!ContextComponents.Read(new(),observedAgent)["environment"].Available,"finished agent exposed as live");
        handler.Mode=2;
        check(await NewAgent().RunAsync([u1,a1,u2],CancellationToken.None,null,[u1,a1,u2],chat,u2.Id)=="Done","second task");
        var work=handler.Work.Single();
        var messages=work.GetProperty("messages").EnumerateArray().ToArray();
        check(messages.Count(m=>m.GetProperty("role").GetString()=="tool")==2,"restored tool group");
        var calls=messages.Single(m=>m.TryGetProperty("tool_calls",out _)).GetProperty("tool_calls");
        check(calls.GetArrayLength()==2&&calls[0].GetProperty("id").GetString()=="write-1","call IDs");
        check(messages.Any(m=>m.GetProperty("role").GetString()=="tool"&&m.GetProperty("content").GetString()!.Contains("ERROR")),"failure lost");
        check(handler.Analysis.Single().GetProperty("messages")[1].GetProperty("content").GetString()!.Contains("write-1"),"analysis lost history");
        var captured=Directory.GetFiles(ContextInspector.DirectoryPath,"request.json",SearchOption.AllDirectories)
            .Select(f=>JsonDocument.Parse(File.ReadAllText(f)).RootElement.GetProperty("data").GetProperty("utf8_body").GetString()).ToHashSet();
        check(handler.Bodies.All(captured.Contains),"inspector differs from actual HTTP bodies");
        const string comment="Briefly comment on your actions in the language of the user's task.";
        check(messages[0].GetProperty("content").GetString()!.Split(comment).Length==2,"comment instruction");
        handler.Mode=3;
        var silent=NewAgent();
        silent.Modules.CommentActions=false;
        await silent.RunAsync([u3],CancellationToken.None,null,[u3],Guid.NewGuid(),u3.Id);
        check(!handler.Work.Single().GetProperty("messages")[0].GetProperty("content").GetString()!.Contains(comment),"disabled comment instruction");
        check(!handler.Work.Single().GetProperty("messages").EnumerateArray().Any(m=>m.TryGetProperty("tool_calls",out _)),"chat isolation");
        handler.Mode=3;
        var customized=NewAgent();customized.InstructionTemplates=new Dictionary<string,string>{{"laboratory","Custom laboratory."},{"agent_work","Custom work."},{"comment_actions","Custom comments."},{"initial_analysis","Custom analysis."}};
        await customized.RunAsync([u3],CancellationToken.None,null,[u3],Guid.NewGuid(),u3.Id);
        var customSystem=handler.Work.Single().GetProperty("messages")[0].GetProperty("content").GetString()!;
        check(customSystem.Contains("Custom laboratory.")&&customSystem.Contains("Custom work.")&&customSystem.Contains("Custom comments.")&&customSystem.Contains("Workspace root:")&&customSystem.Contains("memory_read"),"custom templates missing from actual request");
        check(handler.Analysis.Single().GetProperty("messages")[0].GetProperty("content").GetString()!.StartsWith("Custom analysis."),"custom analysis missing from actual request");
        handler.Mode=4;
        await NewAgent().RunAsync([u2],CancellationToken.None,null,null,chat,Guid.NewGuid());
        check(!handler.Work.Single().GetProperty("messages").EnumerateArray().Any(m=>m.TryGetProperty("tool_calls",out _)),"history disabled");
        handler.Mode=5;
        await NewAgent().RunAsync([u1,a1,u2],CancellationToken.None,null,[u1,a1,u2],Guid.NewGuid(),Guid.NewGuid());
        check(!handler.Work.Single().GetProperty("messages").EnumerateArray().Any(m=>m.TryGetProperty("tool_calls",out _)),"link validation");
        handler.Mode=6;
        await NewAgent().RunAsync([u1,a1,u2],CancellationToken.None,null,[u1,a1,u2],chat,Guid.NewGuid());
        check(handler.Work.Count==2&&handler.Work[1].GetProperty("messages").EnumerateArray()
            .Any(m=>m.GetProperty("role").GetString()=="tool"&&m.GetProperty("content").GetString()!.Contains("write_file")),"history search across tasks");
        var interrupted=new ChatMessage("user","Interrupted task");
        var supplement=new ChatMessage("user","Additional instruction");
        var partial=new AgentHistoryArchive(archive,interrupted.Id);
        partial.Record("dialogue-link",new{chatId=chat,messageId=interrupted.Id});
        partial.Record("dialogue-assistant",new{role="assistant",content=(string?)null,tool_calls=new[]{
            new{id="a",type="function",function=new{name="read_file",arguments="{\"path\":\"a\"}"}},
            new{id="b",type="function",function=new{name="read_file",arguments="{\"path\":\"b\"}"}}}});
        partial.Record("dialogue-tool",new{id="a",message=new{role="tool",tool_call_id="a",content="ERROR: missing"},success=false});
        partial.Record("dialogue-supplement",new{id=supplement.Id,content=supplement.content});
        var restored=AgentHistoryArchive.RestoreDialogue(archive,chat,[interrupted,supplement]);
        var restoredJson=JsonSerializer.SerializeToElement(restored.Messages);
        check(restoredJson.GetArrayLength()==4&&restoredJson[1].GetProperty("tool_calls").GetArrayLength()==1
            &&restoredJson[2].GetProperty("tool_call_id").GetString()=="a"
            &&restoredJson[3].GetProperty("content").GetString()==supplement.content
            &&restored.Outcomes.SequenceEqual(new[]{false}),"interrupted group or supplement restored incorrectly");
        string privateModelPath=Path.Combine(root,"private","secret.gguf");
        var foreignMessage=new ChatMessage("assistant","The previous participant completed its work.")
            {ModelKey=privateModelPath,ModelName="Secret-Model"};
        var foreignArchive=new AgentHistoryArchive(archive,foreignMessage.Id);
        foreignArchive.Record("dialogue-link",new{chatId=chat,messageId=foreignMessage.Id,modelKey=privateModelPath,
            participantId="local-gguf",modelSource=ModelSourceKind.LocalGguf,modelName="Secret-Model"});
        foreignArchive.Record("dialogue-assistant",new{role="assistant",content=(string?)null,tool_calls=new[]{
            new{id="foreign-write",type="function",function=new{name="write_file",arguments="{\"path\":\"result.txt\",\"content\":\"verified\"}"}},
            new{id="foreign-read",type="function",function=new{name="read_file",arguments="{\"path\":\"result.txt\"}"}}}});
        foreignArchive.Record("dialogue-tool",new{id="foreign-write",message=new{role="tool",tool_call_id="foreign-write",content="Created result.txt; state verified."},
            success=true,status="Succeeded",outcome="SuccessChanged",stateChanged=true,resultTruncatedBeforeModel=false});
        foreignArchive.Record("dialogue-tool",new{id="foreign-read",message=new{role="tool",tool_call_id="foreign-read",content="verified text"},
            success=true,status="Succeeded",outcome="SuccessUnchanged",stateChanged=false,resultTruncatedBeforeModel=false});
        string archiveBefore=File.ReadAllText(foreignArchive.DirectoryPath+"\\history.jsonl");
        var projected=AgentHistoryArchive.RestoreDialogue(archive,chat,[foreignMessage],"openai:gpt-6-test",true);
        string projectedText=JsonSerializer.Serialize(projected.Messages);
        var priorActions=AgentHistoryArchive.CompletedActions(projected);
        check(projected.Messages.All(item=>JsonSerializer.Serialize(item).Contains("prior_participant_actions",StringComparison.Ordinal)||
              !JsonSerializer.Serialize(item).Contains("tool_calls",StringComparison.Ordinal))&&
              projectedText.Contains("Secret-Model",StringComparison.Ordinal)&&projectedText.Contains("write_file",StringComparison.Ordinal)&&
              projectedText.Contains("Created result.txt; state verified.",StringComparison.Ordinal)&&projectedText.Contains("state_changed",StringComparison.Ordinal)&&
              !projectedText.Contains(privateModelPath,StringComparison.OrdinalIgnoreCase),"foreign tools must become path-safe attributed data");
        check(projected.Outcomes.Count==0&&priorActions.Count==1&&priorActions[0].Name=="write_file"&&
              !priorActions.Any(action=>action.Name=="read_file"),"foreign action attribution must preserve prior mutations without suppressing independent reads");
        check(File.ReadAllText(foreignArchive.DirectoryPath+"\\history.jsonl")==archiveBefore,"handoff projection must not rewrite source archives");
        var orderedTask=new ChatMessage("user","Run both checks in sequence.");
        var orderedA=new ChatMessage("assistant","Model-A result."){ModelKey="openai:model-a",ModelName="Model-A"};
        var orderedB=new ChatMessage("assistant","Model-B result."){ModelKey="openai:model-b",ModelName="Model-B"};
        void WriteOrderedAction(Guid linkId,string participant,string model,string tool,string callId,string arguments,string output)
        {
            var log=new AgentHistoryArchive(archive,linkId);
            log.Record("dialogue-link",new{chatId=chat,messageId=linkId,modelKey="openai:"+model,participantId=participant,modelSource=ModelSourceKind.OpenAiApi,modelName=model});
            log.Record("dialogue-assistant",new{role="assistant",content=(string?)null,tool_calls=new[]{new{id=callId,type="function",function=new{name=tool,arguments}}}});
            log.Record("dialogue-tool",new{id=callId,message=new{role="tool",tool_call_id=callId,content=output},success=true,status="Succeeded",stateChanged=false});
        }
        WriteOrderedAction(orderedTask.Id,"worker-a","model-a","read_file","order-a","{\"path\":\"a.txt\"}","first action result");
        WriteOrderedAction(orderedA.Id,"worker-b","model-b","read_file","order-b","{\"path\":\"b.txt\"}","second action result");
        var ordered=AgentHistoryArchive.RestoreDialogue(archive,chat,[orderedTask,orderedA,orderedB],"openai:model-c",true);
        string orderedText=JsonSerializer.Serialize(ordered.Messages);
        string orderedContent=string.Join("\n",JsonSerializer.SerializeToElement(ordered.Messages).EnumerateArray()
            .Select(message=>message.TryGetProperty("content",out var content)&&content.ValueKind==JsonValueKind.String?content.GetString():string.Empty));
        int taskAt=orderedText.IndexOf(orderedTask.content,StringComparison.Ordinal);
        int firstActionAt=orderedText.IndexOf("first action result",StringComparison.Ordinal);
        int answerAAt=orderedText.IndexOf("Model-A result.",StringComparison.Ordinal);
        int secondActionAt=orderedText.IndexOf("second action result",StringComparison.Ordinal);
        int answerBAt=orderedText.IndexOf("Model-B result.",StringComparison.Ordinal);
        check(taskAt>=0&&firstActionAt>taskAt&&answerAAt>firstActionAt&&secondActionAt>answerAAt&&answerBAt>secondActionAt,
            "multiple prior participants must retain their action/result/answer chronology");
        check(orderedContent.Contains("\"result_truncated\":null",StringComparison.Ordinal),
            "legacy action records without truncation metadata must remain unknown, not be projected as false");
        Console.WriteLine("PASS: persisted dialogue groups, analysis, errors, search, chat isolation, history off, exact HTTP snapshots.");
    }

    sealed class DialogueHandler:HttpMessageHandler
    {
        int mode,step;
        public int Mode {set{mode=value;step=0;Work.Clear();Analysis.Clear();Bodies.Clear();}}
        public List<JsonElement> Work=[],Analysis=[];
        public List<string> Bodies=[];
        public Action? Observe;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            static HttpResponseMessage Reply(object x)=>new(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(x),Encoding.UTF8,"application/json")};
            if(request.RequestUri!.AbsolutePath=="/apply-template")return Reply(new{prompt="test"});
            if(request.RequestUri.AbsolutePath=="/tokenize")return Reply(new{tokens=new[]{1}});
            string raw=await request.Content!.ReadAsStringAsync(token);Bodies.Add(raw);
            using var doc=JsonDocument.Parse(raw);
            var body=doc.RootElement.Clone();object message;string finish="stop";
            if(!body.TryGetProperty("tools",out _))
            {Analysis.Add(body);message=new{role="assistant",content="{\"project\":[],\"tools\":[],\"knowledge\":[],\"progress\":[],\"completion_criteria\":[]}"};}
            else
            {
                Work.Add(body);step++;Observe?.Invoke();
                if(mode==1&&step==1)
                {
                    finish="tool_calls";
                    message=new{role="assistant",content="Working",tool_calls=new[]{
                        new{id="write-1",type="function",function=new{name="write_file",arguments="{\"path\":\"app.py\",\"content\":\"print(1)\"}"}},
                        new{id="read-1",type="function",function=new{name="read_file",arguments="{\"path\":\"missing.py\"}"}}
                    }};
                }
                else if(mode==6&&step==1)
                {
                    finish="tool_calls";
                    message=new{role="assistant",content=(string?)null,tool_calls=new[]{
                        new{id="search-1",type="function",function=new{name="history_search",arguments="{\"query\":\"write_file\"}"}}
                    }};
                }
                else message=new{role="assistant",content="Done"};
            }
            return Reply(new{choices=new[]{new{message,finish_reason=finish}},usage=new{prompt_tokens=100,completion_tokens=20}});
        }
    }
}
