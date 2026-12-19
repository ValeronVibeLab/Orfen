using System.Diagnostics;
using System.Text.Json;
using Orfen;

static class StageTwoReal
{
    public static async Task Run()
    {
        string model=Environment.GetEnvironmentVariable("ORFEN_TEST_MODEL")??throw new Exception("Model required");
        string runtime=Environment.GetEnvironmentVariable("ORFEN_REAL_RUNTIME")??throw new Exception("Runtime required");
        string output=Environment.GetEnvironmentVariable("ORFEN_STAGE2_OUTPUT")??throw new Exception("Output required");
        if(Process.GetProcessesByName("llama-server").Length!=0)throw new Exception("Another server is running");
        Directory.CreateDirectory(output);
        ContextInspector.TestDirectory=Path.Combine(output,"inspector");
        var engine=new HybridModelEngine(runtime);
        using var lifetime=new CancellationTokenSource(TimeSpan.FromMinutes(90));
        var profile=new ModelProfile{AutomaticContext=false,ContextSize=32768,MaxTokens=8192,Temperature=0.7};
        var scenarios=new (string Name,string Prompt,bool Detailed,bool Continue)[]{
            ("simple","Ответь одним словом: готово.",true,false),
            ("list","Покажи список файлов проекта.",true,false),
            ("one","Прочитай snake_game.py и кратко опиши его.",true,false),
            ("multiple","Прочитай snake_game.py и test_snake_game.py и опиши различия.",true,false),
            ("project","Посмотри что за программа в папке проекта и расскажи простыми словами о ней мне потом",true,false),
            ("followup","Какие клавиши управления у этой игры?",true,true),
            ("remember","/remember Сохрани в памяти, что проект представляет собой игру. Проверь исходный файл.",true,false),
            ("dialogue","Изучи проект, затем проверь тестовый файл и объясни, что тестируется. Ничего не меняй.",true,false),
            ("key-on-2","Посмотри что за программа в папке проекта и расскажи простыми словами о ней мне потом",true,false),
            ("key-off-1","Посмотри что за программа в папке проекта и расскажи простыми словами о ней мне потом",false,false),
            ("key-on-3","Посмотри что за программа в папке проекта и расскажи простыми словами о ней мне потом",true,false),
            ("key-off-2","Посмотри что за программа в папке проекта и расскажи простыми словами о ней мне потом",false,false),
            ("key-off-3","Посмотри что за программа в папке проекта и расскажи простыми словами о ней мне потом",false,false)
        };
        var chat=new List<ChatMessage>();Guid chatId=Guid.NewGuid();
        try
        {
            await engine.StartAsync(model,profile);
            var agent=new LaboratoryAgent(engine,new LaboratoryWorkspace((Environment.GetEnvironmentVariable("ORFEN_TEST_WORKSPACE")??throw new Exception("Workspace required")),Path.Combine(output,"operations")))
            {ArchiveRoot=Path.Combine(output,"archive"),CurrentModelName=Path.GetFileNameWithoutExtension(model),
                Modules=new(){MemoryRead=true,MemoryWrite=MemoryWriteMode.OnRequest,InitialAnalysis=true,PeriodicAnalysis=false}};
            agent.ExecutionApprovalAsync=(_,_)=>Task.FromResult(false);
            var order=Environment.GetEnvironmentVariable("ORFEN_STAGE2_SCENARIOS")?.Split(',',StringSplitOptions.RemoveEmptyEntries);
            var filter=order?.ToHashSet();
            if(order!=null)scenarios=scenarios.OrderBy(s=>Array.IndexOf(order,s.Name)).ToArray();
            foreach(var scenario in scenarios)
            {
                if(filter is not null && !filter.Contains(scenario.Name))continue;
                if(!scenario.Continue){chat=[];chatId=Guid.NewGuid();}
                ContextInspector.Enabled=scenario.Detailed;
                var user=new ChatMessage("user",scenario.Prompt);chat.Add(user);
                Console.WriteLine("START "+scenario.Name);Console.Out.Flush();
                var clock=Stopwatch.StartNew();
                try
                {
                    string answer=await agent.RunAsync(chat,lifetime.Token,null,chat,chatId,user.Id);
                    chat.Add(new ChatMessage("assistant",answer));
                    var m=agent.LastMetrics!;
                    MonitoringExport.Save(m,Path.Combine(output,scenario.Name+".md"),false);
                    Console.WriteLine($"DONE {scenario.Name} ms={clock.ElapsedMilliseconds} models={m.Models.Count} tools={m.ToolOperationCount} input={m.InputSum} peak={m.PeakInput}");
                }
                catch(Exception e)
                {
                    Console.WriteLine("FAILED "+scenario.Name+" "+e.GetType().Name);
                    if(lifetime.IsCancellationRequested)break;
                }
                Console.Out.Flush();
            }
        }
        finally{await engine.StopAsync();}
    }
}
