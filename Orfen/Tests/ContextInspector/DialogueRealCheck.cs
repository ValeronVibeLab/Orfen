using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Orfen;

static class DialogueRealCheck
{
    public static async Task Resume(string root)
    {
        int port=int.Parse(Environment.GetEnvironmentVariable("ORFEN_DIALOGUE_RESUME_PORT")??throw new Exception("Port required"));
        var messages=JsonSerializer.Deserialize<List<ChatMessage>>(File.ReadAllText(Path.Combine(root,"chat.json")))!;
        using var link=JsonDocument.Parse(File.ReadLines(Path.Combine(root,"archive",messages[0].Id.ToString("N"),"history.jsonl")).First());
        Guid chat=link.RootElement.GetProperty("data").GetProperty("chatId").GetGuid();
        using var http=new HttpClient{BaseAddress=new Uri($"http://127.0.0.1:{port}"),Timeout=Timeout.InfiniteTimeSpan};
        var engine=new HybridModelEngine();engine.UseDiagnosticClient(http,32768);
        ContextInspector.TestDirectory=Path.Combine(root,"resume-inspector");ContextInspector.Enabled=true;
        var agent=new LaboratoryAgent(engine,new LaboratoryWorkspace(Path.Combine(root,"workspace"),Path.Combine(root,"resume-operations")))
            {ArchiveRoot=Path.Combine(root,"archive"),Modules=new(){MemoryWrite=MemoryWriteMode.Automatic,InitialAnalysis=true}};
        var user=new ChatMessage("user","Где находится файл и какой PID был у окна? Используй сохранённую историю.");
        messages.Add(user);
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(10));
        Console.WriteLine(await agent.RunAsync(messages,timeout.Token,null,messages,chat,user.Id));
        string requestRoot=Path.Combine(ContextInspector.DirectoryPath);
        bool restored=Directory.GetFiles(requestRoot,"request.json",SearchOption.AllDirectories)
            .Select(File.ReadAllText).Any(s=>s.Contains("run_process")&&s.Contains("tool_call_id"));
        if(!restored)throw new Exception("Restored tool group missing from HTTP capture");
        Console.WriteLine("PASS: independent process restored persisted tool history into a real HTTP request.");
    }

    public static async Task Run()
    {
        string model=Environment.GetEnvironmentVariable("ORFEN_TEST_MODEL")??throw new Exception("Model required");
        string runtime=Environment.GetEnvironmentVariable("ORFEN_REAL_RUNTIME")??throw new Exception("Runtime required");
        if(!File.Exists(model)||!File.Exists(Path.Combine(runtime,"llama-server.exe")))throw new Exception("Missing model or runtime");
        if(Process.GetProcessesByName("llama-server").Length!=0)throw new Exception("Another model server is running");
        string flag=Path.Combine(AppContext.BaseDirectory,"portable-profile.enabled");
        if(File.Exists(flag))throw new Exception("Test output already has a portable profile flag");
        File.WriteAllText(flag,"test");
        string root=Path.Combine(Path.GetTempPath(),"Orfen-DialogueReal-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Console.WriteLine("Artifacts: "+root);
        var engine=new HybridModelEngine(runtime);
        Process? window=null;
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(25));
        try
        {
            ContextInspector.TestDirectory=Path.Combine(root,"inspector");ContextInspector.Enabled=true;
            string archive=Path.Combine(root,"archive");
            string workspace=Path.Combine(root,"workspace");Directory.CreateDirectory(workspace);
            engine.StatusChanged+=(_,s)=>Console.WriteLine(s);
            await engine.StartAsync(model,new ModelProfile{ContextSize=32768,Temperature=0.7});
            LaboratoryAgent Agent()
            {
                var agent=new LaboratoryAgent(engine,new LaboratoryWorkspace(workspace,Path.Combine(root,"operations")))
                    {ArchiveRoot=archive,Modules=new(){MemoryWrite=MemoryWriteMode.Automatic,InitialAnalysis=true}};
                agent.ExecutionApprovalAsync=(_,_)=>Task.FromResult(true);
                return agent;
            }
            var agent=Agent();
            Guid chat=Guid.NewGuid();var messages=new List<ChatMessage>();
            async Task<string> Ask(string question,Guid chatId,List<ChatMessage> list)
            {
                var user=new ChatMessage("user",question);list.Add(user);
                string answer=await agent.RunAsync(list,timeout.Token,null,list,chatId,user.Id);
                list.Add(new ChatMessage("assistant",answer));
                Console.WriteLine("Answer: "+answer);
                return answer;
            }
            await Ask("Создай в рабочей папке hello_window.py с простым окном Tkinter и заголовком Orfen Test. Затем запусти его через run_process с visible=true. Сообщи путь и PID.",chat,messages);
            if(!File.Exists(Path.Combine(workspace,"hello_window.py")))throw new Exception("Program file not created");
            string first=Path.Combine(archive,messages[0].Id.ToString("N"),"history.jsonl");
            var history=File.ReadLines(first).Select(l=>JsonDocument.Parse(l)).ToList();
            try
            {
                var launch=history.Select(d=>d.RootElement).Where(e=>e.GetProperty("kind").GetString()=="dialogue-tool")
                    .Select(e=>e.GetProperty("data").GetProperty("message").GetProperty("content").GetString()??"")
                    .FirstOrDefault(s=>s.Contains("PID:")&&s.Contains("Running"));
                if(launch==null)throw new Exception("No running visible process recorded");
                var match=Regex.Match(launch,@"PID:\s*(\d+)");
                if(!match.Success)throw new Exception("PID missing");
                window=Process.GetProcessById(int.Parse(match.Groups[1].Value));
            }
            finally{foreach(var d in history)d.Dispose();}
            await Ask("Где находится созданный файл? Используй историю, если нужно.",chat,messages);
            await Ask("Какой PID был у запущенного процесса? Укажи состояние на момент запуска.",chat,messages);
            window.Refresh();
            if(!window.HasExited&&!window.CloseMainWindow())throw new Exception("Window did not accept close");
            if(!window.WaitForExit(10000))throw new Exception("Window did not close");
            await Ask("Проверь текущее состояние этого процесса через process_status. Окно уже закрыто.",chat,messages);
            string statusArchive=Path.Combine(archive,messages[^2].Id.ToString("N"),"history.jsonl");
            string statusLog=File.ReadAllText(statusArchive);
            if(!statusLog.Contains("process_status")||!statusLog.Contains("Exited"))
                throw new Exception("Current process status was not verified as Exited");
            string saved=Path.Combine(root,"chat.json");File.WriteAllText(saved,JsonSerializer.Serialize(messages));
            var reloaded=JsonSerializer.Deserialize<List<ChatMessage>>(File.ReadAllText(saved))!;
            agent=Agent();
            await Ask("Продолжи после перезапуска. Где файл и какой PID был у окна?",chat,reloaded);
            var other=new List<ChatMessage>();await Ask("Какие программы мы запускали в этом чате?",Guid.NewGuid(),other);
            Console.WriteLine("Completed real model sequence; inspect HTTP snapshots and answers in "+root);
        }
        finally
        {
            if(window!=null){try{if(!window.HasExited)window.Kill();}catch{}window.Dispose();}
            await engine.StopAsync();
            File.Delete(flag);
        }
    }
}
