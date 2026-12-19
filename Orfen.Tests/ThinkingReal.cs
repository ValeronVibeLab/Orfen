using System.Diagnostics;
using Orfen;

internal static class ThinkingReal
{
    internal static async Task Run()
    {
        if(!OrfenData.IsPortable)throw new Exception("Isolated portable test profile required");
        string model=Environment.GetEnvironmentVariable("ORFEN_TEST_MODEL")??throw new Exception("Model required");
        string runtime=Environment.GetEnvironmentVariable("ORFEN_REAL_RUNTIME")??throw new Exception("Runtime required");
        string root=Environment.GetEnvironmentVariable("ORFEN_STAGE2_OUTPUT")??throw new Exception("Output required");
        if(Process.GetProcessesByName("llama-server").Length!=0)throw new Exception("Another server is running");
        Directory.CreateDirectory(root);
        string workspace=Path.Combine(root,"workspace");Directory.CreateDirectory(workspace);
        File.WriteAllText(Path.Combine(workspace,"sample.txt"),"The project marker is BLUE-47.");
        ContextInspector.TestDirectory=Path.Combine(root,"inspector");ContextInspector.Enabled=true;
        var engine=new HybridModelEngine(runtime);
        var profile=new ModelProfile{AutomaticContext=false,ContextSize=16384,MaxTokens=768,Threads=8,PromptThreads=8,Temperature=0};
        using var lifetime=new CancellationTokenSource(TimeSpan.FromMinutes(12));
        try
        {
            await engine.StartAsync(model,profile);
            Console.WriteLine("SUPPORT "+engine.ThinkingSupport);
            if(!engine.SupportsThinking)throw new Exception("Reasoning support not confirmed");
            foreach(bool enabled in new[]{false,true})
            {
                profile.ThinkingEnabled=enabled;engine.UpdateGenerationSettings(profile);
                var agent=new LaboratoryAgent(engine,new LaboratoryWorkspace(workspace,Path.Combine(root,"operations")))
                {
                    ArchiveRoot=Path.Combine(root,enabled?"on":"off"),
                    CurrentModelName=Path.GetFileName(model),
                    Modules=new(){InitialAnalysis=false,PeriodicAnalysis=false,MemoryRead=false,MemoryWrite=MemoryWriteMode.Off,TaskObservation=false,ToolRecovery=false,EvidenceObservation=false},
                    ExecutionOptions=new(MaxIterations:3,MaxSeconds:300,PreparationTimeoutSeconds:30),
                    FullAccessEnabled=false,
                    ExecutionApprovalAsync=(_,_)=>Task.FromResult(false)
                };
                var chat=new List<ChatMessage>{new("user","Прочитай sample.txt инструментом read_file и сообщи маркер из файла. Других действий не выполняй.")};
                var watch=Stopwatch.StartNew();
                Console.WriteLine("START thinking="+enabled);Console.Out.Flush();
                string answer=await agent.RunAsync(chat,lifetime.Token,null,chat,Guid.NewGuid(),chat[0].Id);
                var metrics=agent.LastMetrics!;
                Console.WriteLine($"DONE thinking={enabled} models={metrics.Models.Count} tools={metrics.ToolOperationCount} marker={answer.Contains("BLUE-47")} ms={watch.ElapsedMilliseconds}");
                Console.Out.Flush();
            }
        }
        finally{await engine.StopAsync();ContextInspector.Enabled=false;ContextInspector.TestDirectory=null;}
    }
}
