using Orfen;
using System.Text.Json;

internal static class WorkingContextChecks
{
    internal static async Task Run()
    {
        ResponseEstimates();
        var diagnostics=new ContextBlockDiagnostics();
        object[] diagnosticMessages=[new{role="system",content="rules"},new{role="user",content="state"}];
        var first=JsonSerializer.SerializeToElement(diagnostics.Capture(diagnosticMessages,[],8192,42,"test",2,1,"registry"));
        var second=JsonSerializer.SerializeToElement(diagnostics.Capture(
            [diagnosticMessages[0],new{role="user",content="updated"}],[],8192,43,"test",2,1,"registry"));
        if(first.GetProperty("working_tokens").GetInt64()!=42 ||
           first.GetProperty("registry_estimate").GetInt64()<=0 ||
           second.GetProperty("prefix").GetProperty("reason").GetString()!="previous-registry-tail-changed")
            throw new Exception("Context diagnostics failed.");
        var memory=new ReflectivePlan{Modules=new MemoryModuleOptions()};
        using var project=JsonDocument.Parse("""{"section":"Project","text":"Project facts"}""");
        if(memory.MemoryWrite(project.RootElement).StartsWith("ERROR:"))throw new Exception("Project write failed");
        var legacy=System.Text.Json.Nodes.JsonNode.Parse(memory.Plan)!.AsObject();
        legacy["operational"]=new System.Text.Json.Nodes.JsonObject{["Goal"]="legacy"};
        memory.RestoreDocument(legacy.ToJsonString(),memory.Version);
        using var removed=JsonDocument.Parse("""{"section":"Operational","field":"Goal","value":"x"}""");
        using var readAll=JsonDocument.Parse("{}");
        if(!memory.Plan.Contains("legacy")||memory.ModelPlan.Contains("legacy")||
           memory.MemoryRead(readAll.RootElement).Contains("legacy")||
           !memory.MemoryWrite(removed.RootElement).StartsWith("ERROR:")||
           LaboratoryToolArgumentValidator.Validate("memory_write",removed.RootElement,
             LaboratoryToolArgumentValidator.CreateSchemas(ReflectivePlan.MemoryTools(),true),memory.Modules)==null)
            throw new Exception("Legacy memory isolation failed.");
        object system=new{role="system",content="rules"};
        object task=new{role="user",content="task"};
        object call1=new{role="assistant",tool_calls=new[]{new{id="a"}}};
        object result1=new{role="tool",tool_call_id="a",content="old"};
        object call2=new{role="assistant",tool_calls=new[]{new{id="b"}}};
        object result2=new{role="tool",tool_call_id="b",content="new"};
        object extra=new{role="user",content="supplement"};
        var all=new[]{system,task,call1,result1,call2,result2,extra};
        Task<long> Count(IReadOnlyList<object> m,CancellationToken _) => Task.FromResult(m.Count*10L);
        Task<bool> Fits(IReadOnlyList<object> m,CancellationToken _) => Task.FromResult(m.Count<=5);
        var selected=await AgentWorkingSelection.SelectAsync(all,2,20,Count,Fits,CancellationToken.None);
        if(selected.Messages.Length!=3||selected.Tokens!=0||selected.ExcludedBlocks!=2||
           !ReferenceEquals(selected.Messages[2],extra)||all.Length!=7)
            throw new Exception("Hard boundary, atomicity or pinned content failed.");
        selected=await AgentWorkingSelection.SelectAsync(all,2,15,Count,Fits,CancellationToken.None);
        if(selected.Messages.Length!=3||selected.Tokens!=0||selected.ExcludedBlocks!=2)
            throw new Exception("Oversized block must be excluded.");
        // A larger API working limit may retain more blocks but the real model
        // window still applies through the full-context Fit callback.
        selected=await AgentWorkingSelection.SelectAsync(all,2,65536,Count,Fits,CancellationToken.None);
        if(selected.Messages.Length!=5||selected.ExcludedBlocks!=1)throw new Exception("Model window failed.");
        selected=await AgentWorkingSelection.SelectAsync(all,2,100,Count,(_,_)=>Task.FromResult(false),CancellationToken.None);
        if(selected.Messages.Length!=3||selected.Tokens!=0||selected.ExcludedBlocks!=2)
            throw new Exception("Mandatory content failed.");
        string root=Path.Combine(Path.GetTempPath(),"Orfen-check-"+Guid.NewGuid().ToString("N"));
        try
        {
            var archive=new AgentHistoryArchive(root,Guid.NewGuid());
            string full=new string('x',100000);
            archive.Record("tool-result",new{Name="read_file",arguments=JsonSerializer.SerializeToElement(new{path="sample.txt"}),
                result=new{Text=full}});
            string retrieved=archive.Execute("history_search",JsonSerializer.SerializeToElement(new{operation=1,offset=0,length=100000}));
            archive.Record("tool-result",new{Name="read_file",arguments=JsonSerializer.SerializeToElement(new{path="sample.txt"}),
                result=new{Text="SECRET_FILE_CONTENT",Outcome=0}});
            Task<long> RegistryCount(string text,CancellationToken _) => Task.FromResult((long)text.Length);
            string registry=await archive.BoundedOperationRegistryAsync(RegistryCount,CancellationToken.None);
            if(!registry.Contains("sample.txt")||registry.Contains("SECRET_FILE_CONTENT")||registry.Length>1024)
                throw new Exception("Invalid registry.");
            for(int i=0;i<80;i++)archive.Record("tool-result",new{Name="read_file",arguments=JsonSerializer.SerializeToElement(new{path=$"file{i}.txt"}),
                result=new{Text="SECRET_FILE_CONTENT",Outcome=0}});
            registry=await archive.BoundedOperationRegistryAsync(RegistryCount,CancellationToken.None);
            if(registry.Split('\n',StringSplitOptions.RemoveEmptyEntries).Length>51||registry.Length>1024||registry.Contains("SECRET_FILE_CONTENT"))
                throw new Exception("Registry limit failed.");
            if(!retrieved.Contains(full)||!File.ReadAllText(Path.Combine(archive.DirectoryPath,"history.jsonl")).Contains(full))
                throw new Exception("Full archive was lost.");
        }
        finally { if(Directory.Exists(root))Directory.Delete(root,true); }
        Console.WriteLine("PASS: soft boundary, atomic tool exchanges, hard window, pinned content and unchanged archive");
    }

    static void ResponseEstimates()
    {
        static System.Text.Json.Nodes.JsonArray Wire(params string[] content)
        {
            var a=new System.Text.Json.Nodes.JsonArray();
            foreach(string text in content)a.Add(new System.Text.Json.Nodes.JsonObject{["role"]="user",["content"]=text});
            return a;
        }
        var tools=new System.Text.Json.Nodes.JsonArray();
        long Estimate(System.Text.Json.Nodes.JsonArray a)=>OpenAiApiEngine.EstimateResponsesTokens(a,tools).Count;
        string header=AgentHistoryArchive.RegistryHeader;
        var previous=Wire("rules","task","block A",header+"old");
        var current=Wire("rules","task","block A","block B",header+"new");
        var anchor=OpenAiApiEngine.EstimateResponsesTokens(current,tools,previous,tools,1000);
        long expected=1000-(Estimate(previous)-Estimate(Wire("rules","task","block A")))+
            (Estimate(current)-Estimate(Wire("rules","task","block A")));
        if(anchor.Count!=expected||anchor.Source!="estimated_usage_anchor")throw new Exception("Registry anchor failed.");
        var evicted=Wire("rules","task","block B",header+"next");
        var second=OpenAiApiEngine.EstimateResponsesTokens(evicted,tools,current,tools,1500);
        if(second.Count!=1500-Estimate(current)+Estimate(evicted))throw new Exception("Eviction delta failed.");
        foreach(string text in new[]{new string('я',20000),string.Concat(Enumerable.Repeat("English source code; ",2000)),
            string.Concat(Enumerable.Repeat("Привет {\"code\": 123} test();\n",2000))})
        {
            int count=TextTokenEstimate.Count(text);
            var full=ToolResultDelivery.PrepareEstimated(text,Guid.Empty,count,count);
            var part=ToolResultDelivery.PrepareEstimated(text,Guid.Empty,500,count);
            if(full.Partial||!part.Partial||TextTokenEstimate.Count(part.Text)>628||count<=500)
                throw new Exception("Estimated delivery failed.");
        }
        if(TextTokenEstimate.Count(new string('я',1000))>=System.Text.Encoding.UTF8.GetByteCount(new string('я',1000)))
            throw new Exception("UTF-8 bytes used as tokens.");
    }
}
