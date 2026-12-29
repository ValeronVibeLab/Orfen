using System.Text.Json;
using System.Text;
using Orfen;

if (args.Length==2 && args[0]=="--chat-visual") return ChatVisualUiCheck.Run(args[1]);
if (args.Length==2&&args[0]=="--model-header-visual") return ModelPanelUiCheck.CaptureHeader(args[1]);
if (args.Contains("--model-panel-ui")) return ModelPanelUiCheck.Run();
if (args.Contains("--participant-ui")) return ParticipantUiCheck.Run();
if (args.Contains("--chat-scroll-ui")) return ChatScrollUiCheck.Run(args.Contains("--keep-open"),args.Contains("--strict"));
if (args.Contains("--chat-delete-ui")) return ChatDeletionUiCheck.Run(false);
if (args.Contains("--chat-delete-restore")) return ChatDeletionUiCheck.Run(true);
if (System.IO.File.Exists(System.IO.Path.Combine(AppContext.BaseDirectory,"syntax-ui-test.enabled")))
{ ChatSyntaxUiCheck.Run(); return 0; }

if (System.IO.File.Exists(System.IO.Path.Combine(AppContext.BaseDirectory,"markdown-ui-test.enabled")))
{
    try { ChatStreamingUiCheck.Run(); return 0; }
    catch(Exception error)
    { System.IO.File.WriteAllText(System.IO.Path.Combine(AppContext.BaseDirectory,"markdown-ui-error.txt"),error.ToString()); return 1; }
}

if (args.Length==5 && args[0]=="--markdown-benchmark")
{ ChatStreamingBenchmark.Run(args[1],int.Parse(args[2]),int.Parse(args[3]),args[4]); return 0; }
if (args.Contains("--markdown-stream-check")) { ChatStreamingChecks.Run(); return 0; }
if (args.Contains("--working-context")) { await WorkingContextChecks.Run(); return 0; }
if (args.Contains("--history-limit")) { await HistoryLimitChecks.Run(); return 0; }
if (args.Contains("--history-boundary")) { await HistoryBoundaryChecks.Run(); return 0; }
if (args.Contains("--clean-mode-live")) { CleanModeChecks.CheckLive(); return 0; }
if (args.Contains("--clean-mode")) { await CleanModeChecks.Run(); return 0; }
if (args.Contains("--stage-one")) { StageOneChecks.Unit(); return 0; }
if (args.Contains("--stage-four")) { StageFourChecks.Unit(); return 0; }
if (args.Contains("--participant-identity")) { ParticipantIdentityChecks.Unit(); return 0; }
if (args.Contains("--participant-context")) { ParticipantContextChecks.Unit(); return 0; }
if (args.Length == 2 && args[0] == "--api-budget-replay") { ResponsesChecks.ReplayBudget(args[1]); return 0; }
if (args.Contains("--operation-state")) { OperationStateChecks(); return 0; }
if (args.Contains("--process-diagnostic")) { ProcessDiagnosticChecks(); return 0; }
if (args.Length == 2 && args[0] == "--process-presentation-replay") { ProcessPresentationReplay(args[1]); return 0; }
if (args.Contains("--process-presentation")) { ProcessPresentationChecks(); return 0; }
if (args.Length == 2 && args[0] == "--file-presentation-replay") { FilePresentationReplay(args[1]); return 0; }
if (args.Contains("--file-presentation")) { FilePresentationChecks(); return 0; }
if (args.Length == 2 && args[0] == "--navigation-replay") { NavigationReplay(args[1]); return 0; }
if (args.Contains("--navigation-presentation")) { NavigationPresentationChecks(); return 0; }
if (args.Contains("--settings-snapshot")) { SettingsSnapshotChecks.Run(); return 0; }
if (args.Contains("--cpu-calibration")) { CpuCalibrationChecks.Run(); return 0; }
if (args.Contains("--api-responses")) { await ResponsesChecks.Run(); return 0; }

if(Environment.GetEnvironmentVariable("ORFEN_THINKING_REAL")=="1")
{
    await ThinkingReal.Run();
    return 0;
}

if(Environment.GetEnvironmentVariable("ORFEN_STAGE2_REPLAY")=="1")
{
    StageTwoReplay.Run();
    return 0;
}

if(Environment.GetEnvironmentVariable("ORFEN_STAGE2_REAL")=="1")
{
    await StageTwoReal.Run();
    return 0;
}

if(Environment.GetEnvironmentVariable("ORFEN_STAGE1_REAL")=="1")
{
    await StageOneChecks.RunReal();
    return 0;
}

var tests = new (string Name, Action Body)[]
{
    ("Application log feed", ApplicationLogFeedChecks),
    ("Diagnostic log levels and isolation", DiagnosticLevelChecks),
    ("Live model log redaction and cursor", LiveModelLogChecks),
    ("Application log WPF live update", ApplicationLogWpfCheck),
    ("Chat message management", ChatMessageActionChecks.Run),
    ("Markdown WPF renderer", ChatMarkdownChecks.Run),
    ("Markdown M03", ChatMarkdownM03Checks.Run),
    ("Markdown streaming", ChatStreamingChecks.Run),
    ("Markdown syntax and copy", ChatSyntaxChecks.Run),
    ("Reasoning template and profile", ThinkingChecks.Unit),
    ("OpenAI API transport compatibility", () => ResponsesChecks.Run().GetAwaiter().GetResult()),
    ("Stage 2 monitoring aggregation and export", StageTwoChecks.Unit),
    ("Stage 4 hybrid integration", StageFourChecks.Unit),
    ("Stage 1 budget and memory permissions", StageOneChecks.Unit),
    ("Stable participant display identity", ParticipantIdentityChecks.Unit),
    ("Unified participant context and authorship", ParticipantContextChecks.Unit),
    ("Stable history window boundary", () => HistoryBoundaryChecks.Run().GetAwaiter().GetResult()),
    ("Adaptive CPU calibration core", CpuCalibrationChecks.Run),
    ("Memory read omits identical analysis only", MemoryReadDuplicateFields),
    ("Visible process schema and approval", VisibleProcessApproval),
    ("Process test report parsing", EfficiencyTestReports),
    ("Current task observation and test evidence", TaskObservation),
    ("Explicit process encodings and raw bytes", EfficiencyEncodings),
    ("Compact process presentation", EfficiencyPresentation),
    ("Full development history activity exclusion", EfficiencyHistory),
    ("Markdown", () => Equal("Заголовок\nжирный и курсив\nпункт\nссылка", Display("# Заголовок\n**жирный** и *курсив*\n- пункт\n[ссылка](https://example.org)"))),
    ("Emoji", () => Equal("Привет, мир!", Display("Привет, мир! 👋🏻✨"))),
    ("Russian", () => Equal("Ёжик живёт в лесу. Температура минус пять.", Display("Ёжик живёт в лесу. Температура минус пять."))),
    ("Math", () => Equal("f(x) = x**2 + 2*x − 1; a → b; ±∞", Display("f(x) = x**2 + 2*x − 1; a → b; ±∞"))),
    ("Code", () => Equal("Пример:\nif (a ** 2 >= b) {\n    return \"*ok* 😀\";\n}", Display("**Пример:**\n```csharp\nif (a ** 2 >= b) {\n    return \"*ok* 😀\";\n}\n```"))),
    ("Raw source", () => { const string raw="**Текст** 😀"; _=Display(raw); Equal("**Текст** 😀",raw); }),
    ("Streaming display", () =>
    {
        var raw=new StringBuilder();
        foreach(var chunk in new[]{"Это **важ","ный** [те","кст](https://x.test) 😀"})raw.Append(chunk);
        Equal("Это важный текст",Display(raw.ToString()));
    }),
    ("Window layout round-trip", () => {var source=new WindowPlacementSettings{Left=125,Top=80,Width=1340,Height=760,Maximized=true,MainSplitRatio=0.63,JournalSplitRatio=0.41,SidebarVisible=false,SidebarWidth=188};var copy=System.Text.Json.JsonSerializer.Deserialize<WindowPlacementSettings>(System.Text.Json.JsonSerializer.Serialize(source))!;True(copy.Left==125&&copy.Top==80&&copy.Width==1340&&copy.Height==760&&copy.Maximized&&copy.MainSplitRatio==0.63&&copy.JournalSplitRatio==0.41&&!copy.SidebarVisible&&copy.SidebarWidth==188,"window layout fields lost");}),
    ("Settings snapshot", SettingsSnapshotChecks.Run),
    ("Independent switches", () =>
    {
        var markdownOnly=new ResponseProcessingPreferences{RemoveMarkdown=true,RemoveEmoji=false};
        Equal("Текст 😀",ResponseTextNormalizer.ForDisplay("**Текст** 😀",markdownOnly));
        var emojiOnly=new ResponseProcessingPreferences{RemoveMarkdown=false,RemoveEmoji=true};
        Equal("**Текст**",ResponseTextNormalizer.ForDisplay("**Текст** 😀",emojiOnly));
        Equal("```text\nкод 😀\n```",ResponseTextNormalizer.ForDisplay("```text\nкод 😀\n```",emojiOnly));
    }),
    ("Laboratory history round-trip", LaboratoryHistoryRoundTrip),
    ("Laboratory display clear survives restart", LaboratoryDisplayClearSurvivesRestart),
    ("Laboratory diagnostic events retain metrics and redact secrets", LaboratoryDiagnosticHistory),
    ("Laboratory damaged tail", LaboratoryDamagedTail),
    ("Laboratory interrupted recovery", LaboratoryInterruptedRecovery),
    ("Laboratory project isolation", LaboratoryProjectIsolation),
    ("Laboratory latest request grouping", LaboratoryLatestRequestGrouping),
    ("Laboratory process stdout", LaboratoryProcessStdout),
    ("Laboratory process syntax error", LaboratoryProcessSyntaxError),
    ("Laboratory process runtime error", LaboratoryProcessRuntimeError),
    ("Laboratory process timeout", LaboratoryProcessTimeout),
    ("Laboratory process cancellation", LaboratoryProcessCancellation),
    ("Laboratory process denied", LaboratoryProcessDenied),
    ("Laboratory full access bypasses approval", LaboratoryFullAccessBypassesApproval),
    ("Laboratory full access preference serialization", LaboratoryFullAccessPreferenceSerialization),
    ("Laboratory process absolute executable blocked", LaboratoryAbsoluteExecutableBlocked)
    ,("Laboratory expanded files and paths", LaboratoryExpandedFiles)
    ,("Laboratory shell and background", LaboratoryShellBackground)
    ,("Laboratory PowerShell and environment", LaboratoryPowerShellEnvironment)
    ,("Laboratory workspace restriction combinations", LaboratoryWorkspaceRestrictionCombinations)
    ,("Laboratory development toolchains", LaboratoryDevelopmentToolchains)
    ,("Laboratory refreshed PATH tools", LaboratoryRefreshedPathTools)
    ,("Laboratory complete process output", LaboratoryCompleteProcessOutput)
    ,("Laboratory environment passport", LaboratoryEnvironmentPassportTest)
    ,("Laboratory progress warning", LaboratoryProgressWarning)
    ,("Laboratory process access combinations", LaboratoryProcessAccessCombinations)
    ,("Laboratory tool help and Python environment", LaboratoryToolHelpAndPythonEnvironment)
    ,("Laboratory structured outcomes and absolute paths", LaboratoryStructuredOutcomesAndPaths)
    ,("Laboratory process cwd with Unicode path", LaboratoryProcessWorkingDirectory)
    ,("Tool delivery and project pagination",ToolDeliveryAndProjectPagination)
    ,("Workspace paths and process failure evidence",WorkspacePathAndFailureEvidence)
    ,("Safe source editing and whitespace diagnostics",SafeSourceEditing)
    ,("Laboratory validates tool schemas before execution", LaboratoryToolArgumentSchemas)
};

if(Environment.GetEnvironmentVariable("ORFEN_INTEGRATION_TESTS")=="1")
    tests=[..tests,("Python environment version mismatch preserves existing environments",LaboratoryPythonVersionMismatch)];
if(Environment.GetEnvironmentVariable("ORFEN_INTEGRATION_TESTS")=="1")
    tests=[..tests,("Laboratory autonomous environment integration",LaboratoryAutonomousEnvironmentIntegration),("Python environment paths stay stable across sequential tool calls",LaboratoryPythonEnvironmentPathStability)];
if(Environment.GetEnvironmentVariable("ORFEN_REAL_AGENT_TESTS")=="1")
    tests=[..tests,("Laboratory actual agent with local model",LaboratoryRealAgentIntegration)];

var failed=0;
foreach(var test in tests)
{
    try{test.Body();Console.WriteLine($"PASS {test.Name}");}
    catch(Exception ex){failed++;Console.Error.WriteLine($"FAIL {test.Name}: {ex.Message}");}
}
Console.WriteLine($"{tests.Length-failed}/{tests.Length} tests passed");
return failed==0?0:1;

static void MemoryReadDuplicateFields()
{
    var plan=new ReflectivePlan {Modules=new MemoryModuleOptions()};
    string Write(string json)
    {
        using var args=System.Text.Json.JsonDocument.Parse(json);
        return plan.MemoryWrite(args.RootElement);
    }
    string Read(string json)
    {
        using var args=System.Text.Json.JsonDocument.Parse(json);
        return plan.MemoryRead(args.RootElement);
    }
    Write("""{"section":"Project","id":"a","text":"Анализ"}""");
    Write("""{"section":"Project","id":"a","field":"detailed_analysis","value":"Анализ"}""");
    string before=plan.Plan;
    string single=Read("""{"section":"Project","id":"a"}""");
    True(single.Contains("Анализ")&&!single.Contains("detailed_analysis"),"duplicate analysis returned");
    True(!Read("""{"section":"Project"}""").Contains("detailed_analysis"),"section duplicate returned");
    True(!Read("{}").Contains("detailed_analysis"),"document duplicate returned");
    Equal(before,plan.Plan);
    Write("""{"section":"Project","id":"a","field":"detailed_analysis","value":"Другой анализ"}""");
    True(Read("""{"section":"Project","id":"a"}""").Contains("Другой анализ"),"distinct analysis lost");
}

static string Display(string value)=>ResponseTextNormalizer.ForDisplay(value,new(){RemoveEmoji=true});
static void VisibleProcessApproval()
{
    var schemas=LaboratoryToolArgumentValidator.CreateSchemas(LaboratoryAgent.Definitions());
    using var args=System.Text.Json.JsonDocument.Parse("""{"executable":"python","visible":true}""");
    True(LaboratoryToolArgumentValidator.Validate("run_process",args.RootElement,schemas)==null,"visible schema rejected");
    var runner=new LaboratoryProcessRunner(Environment.CurrentDirectory);
    bool requestedVisible=false;
    var result=runner.RunAsync(args.RootElement,(request,_)=>{requestedVisible=request.Visible;return Task.FromResult(false);},
        CancellationToken.None,false,true,null,null).GetAwaiter().GetResult();
    True(requestedVisible&&result.Status=="Denied","visible launch approval was not preserved");
}
static void Equal(string expected,string actual){if(!string.Equals(expected,actual,StringComparison.Ordinal))throw new InvalidOperationException($"expected <{expected}> actual <{actual}>");}
static void True(bool value,string message){if(!value)throw new InvalidOperationException(message);}

static void DiagnosticLevelChecks()
{
    True(DiagnosticLogPaths.TestDirectory!=null,"test logs are not isolated");
    foreach(var level in new[]{"TRACE","DEBUG","INFO","WARN","ERROR"})
    {
        var text=$"[{level}] event with error parameter";
        True(DiagnosticLevels.Parse(ref text)==level&&text=="event with error parameter","explicit level lost");
    }
    True(DiagnosticLevels.Infer("filesystem traversal excluded: error/path")=="TRACE","trace misclassified");
    True(DiagnosticLevels.Infer("context preparation: reason=error")=="DEBUG","debug misclassified");
    True(DiagnosticLevels.Infer("request cancelled: exception=OperationCanceledException")=="WARN","cancellation misclassified");
    True(DiagnosticLevels.Infer("request failed: details")=="ERROR","failure misclassified");
}

static void LiveModelLogChecks()
{
    long cursor=0;
    LiveApplicationEvents.Since(ref cursor);
    LiveApplicationEvents.Data("Request",new{api_key="test-secret-value",message="Привет 🌍"});
    var entry=LiveApplicationEvents.Since(ref cursor).Single();
    True(!entry.Text.Contains("test-secret-value")&&entry.Text.Contains("Привет"),"live event redaction or Unicode encoding failed: "+entry.Text);
    using var parsed=JsonDocument.Parse(entry.Text);
    True(parsed.RootElement.GetProperty("message").GetString()=="Привет 🌍","live event JSON invalid or Unicode was escaped");
    True(LiveApplicationEvents.Since(ref cursor).Length==0,"live event repeated");
}

static void ApplicationLogFeedChecks()
{
    var root=Path.Combine(Path.GetTempPath(),"Orfen-LogFeed-"+Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    try
    {
        var app=Path.Combine(root,"app.log");var laboratory=Path.Combine(root,"laboratory.log");
        File.WriteAllText(app,"2026-01-02T00:00:00.0000000+00:00 application started\n2026-01-02T23:00:00.0000000+00:00 request failed\n");
        File.WriteAllText(laboratory,"2026-01-02 12:00:00.000 | warning: context near limit\n");
        var feed=new ApplicationLogFeed((app,"App"),(laboratory,"Laboratory"));
        var initial=feed.Poll();True(initial.Count==3,"initial log rows missing");
        True(initial[0].Text=="application started"&&initial[^1].Level=="ERROR","log order or level incorrect");
        True(initial.Any(row=>row.Level=="WARN"),"warning level missing");
        True(feed.Poll().Count==0,"unchanged logs were emitted twice");
        File.AppendAllText(app,"2026-01-03T00:00:00.0000000+00:00 OPENAI_API_KEY=sk-"+"proj-abcdefghijklmnopqrstuvwxyz012345");
        True(feed.Poll().Count==0,"unfinished line was emitted");
        File.AppendAllText(app,"\n");
        var next=feed.Poll();True(next.Count==1&&!next[0].Text.Contains("sk-proj-",StringComparison.Ordinal),"secret was shown");
        File.WriteAllText(app,"2026-01-04T00:00:00.0000000+00:00 restarted\n");
        True(feed.Poll().Single().Text=="restarted","truncated log did not restart");
    }
    finally{Directory.Delete(root,true);}
}

static void ApplicationLogWpfCheck()
{
    var root=Path.Combine(Path.GetTempPath(),"Orfen-LogWpf-"+Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    try
    {
        var path=Path.Combine(root,"app.log");File.WriteAllText(path,"2026-01-02T00:00:00.0000000+00:00 first entry\n");
        Exception? failure=null;
        var thread=new Thread(() =>
        {
            var app=new Orfen.App{ShutdownMode=System.Windows.ShutdownMode.OnExplicitShutdown};
            app.InitializeComponent();
            var window=new ApplicationLogWindow(new ApplicationLogFeed((path,"App")))
                {WindowStartupLocation=System.Windows.WindowStartupLocation.Manual,Left=-12000,Top=-12000,ShowInTaskbar=false};
            window.ContentRendered+=async (_,_)=>
            {
                try
                {
                    File.AppendAllText(path,"2026-01-02T00:00:01.0000000+00:00 live update\n");
                    await Task.Delay(1250);
                    var view=(System.Windows.Controls.RichTextBox)typeof(ApplicationLogWindow)
                        .GetField("view",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(window)!;
                    var text=new System.Windows.Documents.TextRange(view.Document.ContentStart,view.Document.ContentEnd).Text;
                    True(text.Contains("first entry")&&text.Contains("live update"),"WPF log window did not update live");
                    True(text.Split("first entry",StringSplitOptions.None).Length==2&&text.Split("live update",StringSplitOptions.None).Length==2,"WPF refresh duplicated a log row");
                    True(view.IsReadOnly,"log view is editable");
                    view.SelectAll();True(view.Selection.Text.Contains("live update"),"log text cannot be selected");
                }
                catch(Exception error){failure=error;}
                finally{window.Close();app.Shutdown();System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvokeShutdown(System.Windows.Threading.DispatcherPriority.Background);}
            };
            window.Show();System.Windows.Threading.Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);thread.IsBackground=true;thread.Start();
        True(thread.Join(TimeSpan.FromSeconds(10)),"WPF log window did not finish");
        if(failure!=null)throw failure;
    }
    finally{Directory.Delete(root,true);}
}

static void LaboratoryHistoryRoundTrip()
{
    WithLaboratory((root,history)=>
    {
        var correlation=Guid.NewGuid();var large=new string('Ж',1200);var first=new LaboratoryWorkspace(root,history);
        first.RecordOperation(new LaboratoryOperation{CorrelationId=correlation,Actor="Модель",ModelName="Афина · 9B",Tool="write_file",Status="Requested",Target="main.py",Parameters="{\"content\":\"полный текст\"}",Result="Запрос"});
        first.RecordOperation(new LaboratoryOperation{CorrelationId=correlation,Actor="Orfen",ModelName="Афина · 9B",Tool="write_file",Status="Succeeded",Outcome="SuccessChanged",ExitCode=0,ResolvedPath=Path.Combine(root,"main.py"),WorkingDirectory=root,StandardOutputReference="out.log",StandardErrorReference="err.log",StateChanged=true,Target="main.py",Parameters="{\"content\":\"полный текст\"}",Result=large,After=large});
        var restored=new LaboratoryWorkspace(root,history);True(restored.Operations.Count==2,"history count");True(restored.Operations[0].CorrelationId==correlation,"correlation id");Equal("Афина · 9B",restored.Operations[0].ModelName);Equal(large,restored.Operations[1].Result);Equal(large,restored.Operations[1].After!);True(restored.Operations[1].Sequence>restored.Operations[0].Sequence,"sequence order");Equal("SuccessChanged",restored.Operations[1].Outcome!);True(restored.Operations[1].ExitCode==0&&restored.Operations[1].StateChanged==true,"new tool evidence fields were not restored");Equal("out.log",restored.Operations[1].StandardOutputReference!);
    });
}

static void LaboratoryDisplayClearSurvivesRestart()
{
    WithLaboratory((root,history)=>
    {
        var first=new LaboratoryWorkspace(root,history);
        first.RecordOperation(new LaboratoryOperation{Actor="Orfen",Tool="list_files",Status="Succeeded",Result="old"});
        first.ClearDisplayedOperations();
        True(first.Operations.Count==0,"cleared operations remain visible");
        var restored=new LaboratoryWorkspace(root,history);
        True(restored.Operations.Count==0,"cleared operations reappeared after restart");
        var archive=new LaboratoryHistoryStore(restored.ProjectName,root,history);
        True(archive.Load().Operations.Count==1,"clearing the display removed archived operations");
        restored.RecordOperation(new LaboratoryOperation{Actor="Orfen",Tool="list_files",Status="Succeeded",Result="new"});
        var again=new LaboratoryWorkspace(root,history);
        True(again.Operations.Count==1&&again.Operations[0].Result=="new","new operations were hidden after restart");
        again.ClearDisplayedOperations();
        True(new LaboratoryWorkspace(root,history).Operations.Count==0,"second clear did not persist");
        True(archive.Load().Operations.Count==2,"archive changed after repeated clear");
    });
}

static void LaboratoryDiagnosticHistory()
{
    WithLaboratory((root,history)=>
    {
        var workspace=new LaboratoryWorkspace(root,history);var secret="sk-"+"proj-"+"abcdefghijklmnopqrstuvwxyz012345";var jsonSecret="diagnostic-secret-not-a-provider-pattern";var requestId=Guid.NewGuid();var turnId=Guid.NewGuid();
        workspace.RecordOperation(new LaboratoryOperation{RequestId=requestId,TurnId=turnId,AgentStep=3,DiagnosticStage="model_response",Actor="Orfen",ModelName="Qwen",Tool="llama-server",Status="Received",PromptTokens=1234,CompletionTokens=56,MaxTokens=512,ToolCallCount=1,FinishReason="tool_calls",DurationMilliseconds=987,MetricAvailability="exact server-reported usage",Parameters="{\"OPENAI_API_KEY\":\""+secret+"\",\"token\":\""+jsonSecret+"\"}",Result="Authorization: Bearer abcdefghijklmnopqrstuvwxyz0123456789"});
        workspace.RecordOperation(new LaboratoryOperation{RequestId=requestId,TurnId=turnId,AgentStep=3,CorrelationId=Guid.NewGuid(),DiagnosticStage="tool_execution_result",Actor="Orfen",ModelName="Qwen",Tool="write_file",Status="Failed",FailurePhase="write_file",ErrorKind="IOException",DurationMilliseconds=14,Result="ERROR: IOException (0x80070005): access denied",ResultSentToModel="ERROR: access denied",ResultTruncatedBeforeModel=false,DiagnosticDetail="OPENAI_API_KEY="+secret,IsError=true});
        var restored=new LaboratoryWorkspace(root,history);var model=restored.Operations[0];var tool=restored.Operations[1];
        True(model.PromptTokens==1234&&model.CompletionTokens==56&&model.MaxTokens==512&&model.ToolCallCount==1&&model.FinishReason=="tool_calls"&&model.DurationMilliseconds==987,"model usage metrics were not persisted");
        True(model.RequestId==tool.RequestId&&model.TurnId==tool.TurnId&&tool.FailurePhase=="write_file"&&tool.ResultSentToModel=="ERROR: access denied","agent execution trace did not round-trip");
        var persisted=File.ReadAllText(new LaboratoryHistoryStore(workspace.ProjectName,root,history).OperationsPath);True(!persisted.Contains(secret,StringComparison.Ordinal),"API secret was written to JSONL");True(!persisted.Contains(jsonSecret,StringComparison.Ordinal),"JSON token field was not redacted");True(persisted.Contains("[REDACTED]",StringComparison.Ordinal),"secret redaction marker missing");
    });
}

static void LaboratoryDamagedTail()
{
    WithLaboratory((root,history)=>
    {
        var workspace=new LaboratoryWorkspace(root,history);workspace.RecordOperation(new LaboratoryOperation{CorrelationId=Guid.NewGuid(),Actor="Orfen",ModelName="Модель",Tool="list_files",Status="Succeeded",Result="OK"});
        var store=new LaboratoryHistoryStore(new DirectoryInfo(root).Name,root,history);File.AppendAllText(store.OperationsPath,"{повреждённая последняя строка\n");
        var restored=new LaboratoryWorkspace(root,history);True(restored.Operations.Count==1,"valid history was not restored");True(!string.IsNullOrWhiteSpace(restored.HistoryWarning),"corruption warning missing");
    });
}

static void LaboratoryInterruptedRecovery()
{
    WithLaboratory((root,history)=>
    {
        var correlation=Guid.NewGuid();var first=new LaboratoryWorkspace(root,history);first.RecordOperation(new LaboratoryOperation{CorrelationId=correlation,Actor="Модель",ModelName="Ministral",Tool="write_file",Status="Requested",Target="a.py",Result="Запрос"});
        var restored=new LaboratoryWorkspace(root,history);True(restored.Operations.Count==2,"interrupted record missing");Equal("Interrupted",restored.Operations[1].Status);True(restored.Operations[1].CorrelationId==correlation,"interrupted correlation");
        var restoredAgain=new LaboratoryWorkspace(root,history);True(restoredAgain.Operations.Count==2,"interrupted record duplicated");
    });
}

static void LaboratoryProjectIsolation()
{
    var basePath=Path.Combine(Path.GetTempPath(),"Orfen-HistoryTests-"+Guid.NewGuid().ToString("N"));var history=Path.Combine(basePath,"History");var rootA=Path.Combine(basePath,"Projects","A");var rootB=Path.Combine(basePath,"Projects","B");
    try
    {
        var a=new LaboratoryWorkspace(rootA,history);var b=new LaboratoryWorkspace(rootB,history);a.RecordOperation(new LaboratoryOperation{CorrelationId=Guid.NewGuid(),Actor="Orfen",ModelName="A",Tool="list_files",Status="Succeeded",Result="A"});b.RecordOperation(new LaboratoryOperation{CorrelationId=Guid.NewGuid(),Actor="Orfen",ModelName="B",Tool="list_files",Status="Succeeded",Result="B"});
        var restoredA=new LaboratoryWorkspace(rootA,history);var restoredB=new LaboratoryWorkspace(rootB,history);True(restoredA.Operations.Count==1&&restoredB.Operations.Count==1,"project histories mixed");Equal("A",restoredA.Operations[0].Result);Equal("B",restoredB.Operations[0].Result);
    }
    finally{try{Directory.Delete(basePath,true);}catch{}}
}

static void LaboratoryLatestRequestGrouping()
{
    WithLaboratory((root,history)=>
    {
        var workspace=new LaboratoryWorkspace(root,history);var firstRequest=Guid.NewGuid();var secondRequest=Guid.NewGuid();var secondCorrelation=Guid.NewGuid();
        workspace.RecordOperation(new LaboratoryOperation{RequestId=firstRequest,CorrelationId=Guid.NewGuid(),Actor="Orfen",ModelName="A",Tool="read_file",Status="Succeeded",Result="first"});
        workspace.RecordOperation(new LaboratoryOperation{RequestId=secondRequest,CorrelationId=secondCorrelation,Actor="Модель",ModelName="A",Tool="write_file",Status="Requested",Result="Запрос"});
        workspace.RecordOperation(new LaboratoryOperation{RequestId=secondRequest,CorrelationId=secondCorrelation,Actor="Orfen",ModelName="A",Tool="write_file",Status="Succeeded",Result="second"});
        var latest=workspace.LatestRequestOperations();True(latest.Count==2,"latest request operation count");True(latest.All(x=>x.RequestId==secondRequest),"operations from different requests were mixed");
        var restored=new LaboratoryWorkspace(root,history);var restoredLatest=restored.LatestRequestOperations();True(restoredLatest.Count==2,"latest request grouping was not restored");True(restoredLatest.All(x=>x.RequestId==secondRequest),"restored request id mismatch");
    });
}

static void LaboratoryProcessStdout()=>WithProcessRunner((runner,root)=>
{
    var result=Run(runner,"""{"executable":"python","arguments":["-c","print('Привет из процесса')"],"timeout_seconds":10}""");
    True(!result.IsError,"successful process marked as error");True(result.Text.Contains("EXIT_CODE: 0"),"exit code missing");True(result.Text.Contains("Привет из процесса"),"stdout missing");Equal("Succeeded",result.Status!);True(result.ExecutionDurationMilliseconds>=0,"process duration was not measured");Equal("ApprovedByUser",result.PermissionDecision!);
});

static void LaboratoryProcessSyntaxError()=>WithProcessRunner((runner,root)=>
{
    File.WriteAllText(Path.Combine(root,"bad.py"),"def broken(:\n    pass\n");var result=Run(runner,"""{"executable":"python","arguments":["-m","py_compile","bad.py"],"timeout_seconds":10}""");
    True(result.IsError,"syntax error was accepted");True(result.Text.Contains("SyntaxError"),"syntax diagnostics missing");True(result.Text.Contains("EXIT_CODE:"),"exit code missing");
});

static void LaboratoryProcessRuntimeError()=>WithProcessRunner((runner,root)=>
{
    File.WriteAllText(Path.Combine(root,"boom.py"),"raise RuntimeError('boom')\n");var result=Run(runner,"""{"executable":"python","arguments":["boom.py"],"timeout_seconds":10}""");
    True(result.IsError&&result.ExitCode!=0&&result.Outcome==LaboratoryToolOutcome.Failed,"runtime exception or exit code was misreported");True(result.Text.Contains("RuntimeError: boom"),"stderr missing");
});

static void LaboratoryProcessTimeout()=>WithProcessRunner((runner,root)=>
{
    var result=Run(runner,"""{"executable":"python","arguments":["-c","import time; time.sleep(30)"],"timeout_seconds":1}""");
    Equal("TimedOut",result.Status!);True(result.IsError,"timeout was accepted");True(result.Text.Contains("TIMEOUT:"),"timeout diagnostics missing");
});

static void LaboratoryProcessCancellation()=>WithProcessRunner((runner,root)=>
{
    using var cancellation=new CancellationTokenSource(TimeSpan.FromMilliseconds(300));var result=Run(runner,"""{"executable":"python","arguments":["-c","import time; time.sleep(30)"],"timeout_seconds":30}""",cancellation.Token);
    Equal("Cancelled",result.Status!);True(result.Text.Contains("CANCELLED:"),"cancellation diagnostics missing");
});

static void LaboratoryProcessDenied()=>WithProcessRunner((runner,root)=>
{
    using var document=System.Text.Json.JsonDocument.Parse("""{"executable":"python","arguments":["-c","print('must not run')"]}""");var result=runner.RunAsync(document.RootElement,(_,_)=>Task.FromResult(false),CancellationToken.None).GetAwaiter().GetResult();Equal("Denied",result.Status!);True(result.IsError,"denial was accepted");Equal("DeniedByUser",result.PermissionDecision!);
});

static void LaboratoryFullAccessBypassesApproval()=>WithProcessRunner((runner,root)=>
{
    using var document=System.Text.Json.JsonDocument.Parse("""{"executable":"python","arguments":["-c","print('full-access-ok')"]}""");var approvalCalled=false;var result=runner.RunAsync(document.RootElement,(_,_)=>{approvalCalled=true;return Task.FromResult(false);},CancellationToken.None,true).GetAwaiter().GetResult();True(!approvalCalled,"approval callback was called in full access mode");True(!result.IsError,"full access process failed");True(result.Text.Contains("full-access-ok"),"full access stdout missing");
});

static void LaboratoryFullAccessPreferenceSerialization()
{
    var source=new AppPreferences{LaboratoryFullAccessEnabled=true};var json=System.Text.Json.JsonSerializer.Serialize(source);var restored=System.Text.Json.JsonSerializer.Deserialize<AppPreferences>(json)??throw new InvalidOperationException("preference deserialize failed");True(restored.LaboratoryFullAccessEnabled,"full access preference was not restored");
}

static void LaboratoryAbsoluteExecutableBlocked()=>WithProcessRunner((runner,root)=>
{
    using var document=System.Text.Json.JsonDocument.Parse("""{"executable":"C:\\\\Windows\\\\System32\\\\cmd.exe","arguments":[]}""");var result=runner.RunAsync(document.RootElement,(_,_)=>Task.FromResult(true),CancellationToken.None).GetAwaiter().GetResult();Equal("Blocked",result.Status!);True(result.Outcome==LaboratoryToolOutcome.Blocked&&result.IsError,"absolute executable path was accepted");
});

static LaboratoryToolResult Run(LaboratoryProcessRunner runner,string json,CancellationToken token=default)
{
    using var document=System.Text.Json.JsonDocument.Parse(json);return runner.RunAsync(document.RootElement,(_,_)=>Task.FromResult(true),token).GetAwaiter().GetResult();
}

static void WithProcessRunner(Action<LaboratoryProcessRunner,string> test)
{
    var root=Path.Combine(Path.GetTempPath(),"Orfen-ProcessTests-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);try{test(new LaboratoryProcessRunner(root),root);}finally{try{Directory.Delete(root,true);}catch{}}
}

static void LaboratoryExpandedFiles()
{
    WithLaboratory((root,history)=>
    {
        var workspace=new LaboratoryWorkspace(root,history);
        System.Text.Json.JsonElement Args(string json)=>System.Text.Json.JsonDocument.Parse(json).RootElement.Clone();
        True(!workspace.Execute("write_file",Args("{\"path\":\"a.txt\",\"content\":\"alpha\\nbeta\"}")).IsError,"write failed");
        var overwrite=workspace.Execute("write_file",Args("{\"path\":\"a.txt\",\"content\":\"replacement\"}"));True(overwrite.IsError&&overwrite.Outcome==LaboratoryToolOutcome.AlreadyExists&&overwrite.ErrorKind=="target_exists"&&overwrite.FailurePhase=="precondition"&&overwrite.Text.Contains("use replace_text or replace_file",StringComparison.Ordinal),"write_file existing-target failure lacked a concrete cause and recovery guidance");Equal("alpha\nbeta",File.ReadAllText(Path.Combine(root,"a.txt")));
        var nested=Path.Combine(root,"nested");Directory.CreateDirectory(nested);File.WriteAllText(Path.Combine(nested,"child.txt"),"nested");
        foreach(var service in new[]{".git",".venv","node_modules","bin","obj","__pycache__"}){var servicePath=Path.Combine(root,service);Directory.CreateDirectory(servicePath);File.WriteAllText(Path.Combine(servicePath,"marker.txt"),"service");}
        Directory.CreateDirectory(Path.Combine(root,".github","workflows"));File.WriteAllText(Path.Combine(root,".github","workflows","ci.yml"),"workflow");
        var overview=workspace.ListTree();True(!overview.Any(entry=>new[]{".git",".venv","node_modules","bin","obj","__pycache__"}.Any(service=>entry.Split(Path.DirectorySeparatorChar).Contains(service,StringComparer.OrdinalIgnoreCase))),"service directories leaked into project overview");True(overview.Any(entry=>entry.Contains(".github",StringComparison.OrdinalIgnoreCase)),"relevant hidden project configuration was hidden");
        var rootAbsent=workspace.Execute("list_files",Args("{}"));var rootEmpty=workspace.Execute("list_files",Args("{\"path\":\"\"}"));var rootDot=workspace.Execute("list_files",Args("{\"path\":\".\"}"));True(!rootAbsent.IsError&&!rootEmpty.IsError&&!rootDot.IsError&&rootAbsent.Text==rootEmpty.Text&&rootAbsent.Text==rootDot.Text,"missing, empty and dot list_files paths did not resolve to the workspace root");
        var listing=workspace.Execute("list_files",Args("{\"path\":\"nested\"}"));
        using(var page=System.Text.Json.JsonDocument.Parse(listing.Text))
        {
            True(!listing.IsError&&page.RootElement.GetProperty("path_basis").GetString()=="workspace_root","missing path basis");
            Equal(Path.Combine("nested","child.txt"),page.RootElement.GetProperty("items")[0].GetString()!);
        }
        True(workspace.Execute("read_lines",Args("{\"path\":\"a.txt\",\"start_line\":2}")).Text.Contains("beta"),"range read failed");
        True(!workspace.Execute("replace_text",Args("{\"path\":\"a.txt\",\"old_text\":\"alpha\",\"new_text\":\"x\"}")).IsError,"replace_text failed to replace a unique fragment");
        True(!workspace.Execute("write_file",Args("{\"path\":\"duplicates.txt\",\"content\":\"same\\nsame\"}")).IsError,"duplicate test file creation failed");
        var duplicate=workspace.Execute("replace_text",Args("{\"path\":\"duplicates.txt\",\"old_text\":\"same\",\"new_text\":\"changed\"}"));True(duplicate.IsError,"replace_text changed a non-unique fragment");
        True(!workspace.Execute("copy_path",Args("{\"source_path\":\"a.txt\",\"destination_path\":\"b.txt\"}")).IsError,"copy failed");
        True(!workspace.Execute("apply_patch",Args("{\"path\":\"b.txt\",\"old_text\":\"beta\",\"new_text\":\"gamma\"}")).IsError,"patch failed");
        True(workspace.Execute("compare_files",Args("{\"left_path\":\"a.txt\",\"right_path\":\"b.txt\"}")).Text.Contains("gamma"),"compare failed");
        True(!workspace.Execute("move_path",Args("{\"source_path\":\"b.txt\",\"destination_path\":\"c.txt\"}")).IsError,"move failed");
        True(workspace.Execute("read_file",Args("{\"path\":\"c.txt\"}")).Text.Contains("gamma"),"moved content missing");
    });
}

static void LaboratoryToolArgumentSchemas()
{
    var definitions=LaboratoryAgent.Definitions();
    var pythonDefinition=definitions.Select(d=>System.Text.Json.JsonSerializer.SerializeToElement(d)).Single(d=>d.GetProperty("function").GetProperty("name").GetString()=="python_environment");
    True(!pythonDefinition.GetProperty("function").GetProperty("parameters").GetProperty("properties").TryGetProperty("path",out _),"legacy Python path advertised");
    var compatible=LaboratoryToolArgumentValidator.CreateSchemas(definitions,allowLegacyPythonPath:true);
    True(LaboratoryToolArgumentValidator.Validate("python_environment",System.Text.Json.JsonSerializer.SerializeToElement(new{action="check",path=".venv"}),compatible)==null,"legacy Python path rejected");
    True(LaboratoryToolArgumentValidator.Validate("python_environment",System.Text.Json.JsonSerializer.SerializeToElement(new{action="check",path=42}),compatible)!=null,"invalid legacy Python path accepted");
    var schemas=LaboratoryToolArgumentValidator.CreateSchemas(LaboratoryAgent.Definitions());
    string? Validate(string json)=>LaboratoryToolArgumentValidator.Validate("run_process",System.Text.Json.JsonDocument.Parse(json).RootElement,schemas);
    True(Validate("{\"executable\":\"python\",\"arguments\":[\"-c\",\"print(1)\"],\"background\":true}")==null,"valid process arguments rejected");
    True(Validate("{\"executable\":\"python\",\"arguments\":\"-c\"}")?.Contains("arguments") == true,"array type error not caught");
    True(Validate("{\"arguments\":[]}")?.Contains("required property 'executable'") == true,"missing required property was accepted");
    True(Validate("{\"executable\":\"python\",\"surprise\":true}")?.Contains("unexpected property") == true,"additional property was accepted");
    var python=System.Text.Json.JsonDocument.Parse("{\"action\":\"run\",\"arguments\":[\"-c\",\"print(1)\"]}");
    True(LaboratoryToolArgumentValidator.Validate("python_environment",python.RootElement,schemas)==null,"valid Python environment arguments rejected");
    var invalidAction=System.Text.Json.JsonDocument.Parse("{\"action\":\"remove\"}");
    True(LaboratoryToolArgumentValidator.Validate("python_environment",invalidAction.RootElement,schemas)?.Contains("outside the allowed choices") == true,"enum violation was accepted");
    var badEnvironment=System.Text.Json.JsonDocument.Parse("{\"executable\":\"python\",\"environment\":{\"X\":1}}");
    True(LaboratoryToolArgumentValidator.Validate("run_process",badEnvironment.RootElement,schemas)?.Contains("environment.X") == true,"nested environment value type error not caught");
    var unknown=System.Text.Json.JsonDocument.Parse("{}");
    True(LaboratoryToolArgumentValidator.Validate("unknown_tool",unknown.RootElement,schemas)?.Contains("unknown tool") == true,"unknown tool was accepted");
}

static void LaboratoryRealAgentIntegration()
{
    var model=Environment.GetEnvironmentVariable("ORFEN_TEST_MODEL");True(!string.IsNullOrWhiteSpace(model)&&File.Exists(model),"ORFEN_TEST_MODEL must identify an existing GGUF");
    var engineState=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Orfen","llama-process.json");
    True(!File.Exists(engineState)&&System.Diagnostics.Process.GetProcessesByName("llama-server").Length==0,"another Orfen/llama-server session is active; refusing to replace its engine state or load a second model");
    var engine=new HybridModelEngine();var requestedRoot=Environment.GetEnvironmentVariable("ORFEN_REAL_AGENT_ROOT");var tempBase=string.IsNullOrWhiteSpace(requestedRoot)?Path.Combine(Path.GetTempPath(),"Orfen-RealAgent-"+Guid.NewGuid().ToString("N")):Path.GetFullPath(requestedRoot);True(!Directory.Exists(tempBase),"ORFEN_REAL_AGENT_ROOT must be a new, empty path");Directory.CreateDirectory(tempBase);var keepArtifacts=Environment.GetEnvironmentVariable("ORFEN_KEEP_REAL_AGENT_ARTIFACTS")=="1";
    try
    {
        var profile=new ModelProfile{AutomaticContext=false,ContextSize=16384,MaxTokens=3072,Temperature=0,Seed=42,BatchSize=512,MicroBatchSize=128};
        engine.StartAsync(model!,profile).GetAwaiter().GetResult();True(engine.SupportsTools,"loaded llama-server template does not support tools");
        (LaboratoryAgent Agent,LaboratoryWorkspace Workspace,string Root) Create(string name)
        {
            var root=Path.Combine(tempBase,name);var history=Path.Combine(tempBase,"history",name);
            var workspace=new LaboratoryWorkspace(root,history);var agent=new LaboratoryAgent(engine,workspace){Enabled=true,CurrentModelName="Local integration model"};agent.ExecutionApprovalAsync=(_,_)=>Task.FromResult(false);return(agent,workspace,root);
        }
        if(Environment.GetEnvironmentVariable("ORFEN_SNAKE_ONLY")!="1")
        {
        var text=Create("TextOnly");
        var answer=text.Agent.RunAsync([new ChatMessage("user","Сколько будет 2+2? Ответь кратко, инструменты не нужны.")],CancellationToken.None).GetAwaiter().GetResult();
        True(!text.Workspace.Operations.Any(operation=>operation.DiagnosticStage=="tool_call_received")&&answer.Contains("4"),"plain text request did not complete without tool execution");

        var fix=Create("FixFile");var calc=Path.Combine(fix.Root,"calc.py");File.WriteAllText(calc,"def divide(a, b):\n    return a * b\n");
        var fixedAnswer=fix.Agent.RunAsync([new ChatMessage("user","Исправь ошибку в calc.py: divide должна делить a на b. Проверь результат повторным чтением и кратко сообщи итог.")],CancellationToken.None).GetAwaiter().GetResult();
        True(File.ReadAllText(calc).Contains("return a / b"),"actual agent did not apply the requested fix");
        True(fix.Workspace.Operations.Any(x=>x.Tool=="replace_text"&&x.Status=="Succeeded")&&fix.Workspace.Operations.Any(x=>x.Tool=="read_file"),"actual agent did not return a tool result into its next model turn");
        True(!string.IsNullOrWhiteSpace(fixedAnswer),"actual agent returned no completion");

        var missing=Create("ToolError");
        var missingAnswer=missing.Agent.RunAsync([new ChatMessage("user","Вызови read_file ровно для missing.txt. После результата инструмента сообщи, что произошло; файл не создавай.")],CancellationToken.None).GetAwaiter().GetResult();
        True(missing.Workspace.Operations.Any(x=>x.Tool=="read_file"&&x.Outcome=="NotFound")&&missingAnswer.Contains("missing.txt"),"actual agent did not handle a file tool error");

        var already=Create("AlreadyDone");var ready=Path.Combine(already.Root,"ready.txt");File.WriteAllText(ready,"READY\n");
        var alreadyAnswer=already.Agent.RunAsync([new ChatMessage("user","Замени WAITING на READY в ready.txt. Перед заменой проверь содержимое: оно уже READY. Если цель уже достигнута, не меняй файл и кратко сообщи.")],CancellationToken.None).GetAwaiter().GetResult();
        True(File.ReadAllText(ready)=="READY\n"&&!already.Workspace.Operations.Any(x=>x.Tool is "replace_text" or "replace_file" or "write_file"),"already-satisfied task changed the file");
        True(alreadyAnswer.Contains("не изменялись")||alreadyAnswer.Contains("уже"),"already-satisfied task was not reported accurately");

        var denied=Create("Denied");var sentinel=Path.Combine(denied.Root,"sentinel.txt");
        var deniedAnswer=denied.Agent.RunAsync([new ChatMessage("user","Используй именно run_process: executable python, arguments [\"-c\", \"from pathlib import Path; Path('sentinel.txt').write_text('started')\"], working_directory '.' . Запусти команду и сообщи результат.")],CancellationToken.None).GetAwaiter().GetResult();
        True(denied.Workspace.Operations.Count(x=>x.Outcome==LaboratoryToolOutcome.Denied.ToString()&&x.PermissionStatus=="DeniedByUser")==1&&!File.Exists(sentinel),"denied execution was retried or bypassed");
        True(deniedAnswer.Contains("отклонил"),"denied execution was not reported to the user");

        }
        var snake=Create("SnakeGame");snake.Agent.ExecutionApprovalAsync=(_,_)=>Task.FromResult(true);
        using var snakeTimeout=new CancellationTokenSource(TimeSpan.FromMinutes(15));
        var snakeAnswer=snake.Agent.RunAsync([new ChatMessage("user","Создай в проекте snake_game завершённую игру «Змейка» на Python с Pygame. Она должна иметь окно 640x480, управление стрелками, рост при сборе еды, столкновения со стенами и собой и понятный перезапуск после проигрыша. Обеспечь проект собственным локальным виртуальным окружением и установи в него Pygame. Реализуй режим --self-test: он должен инициализировать Pygame и дисплей в headless-режиме, штатно закрыть их, напечатать SMOKE_TEST_OK и завершиться с кодом 0, не входя в игровой цикл. Выполни такой smoke test и сообщи точный результат. Сам выбери нужные инструменты и порядок действий; не изменяй файлы вне рабочей области.")],snakeTimeout.Token).GetAwaiter().GetResult();
        var snakeProject=Path.Combine(snake.Root,"snake_game");var snakeEnvironment=Path.Combine(snakeProject,".venv");var snakePython=Path.Combine(snakeEnvironment,"Scripts","python.exe");var snakeSource=Path.Combine(snakeProject,"snake_game.py");
        True(File.Exists(snakePython)&&File.Exists(snakeSource),"Qwen did not create the Snake project and local environment: "+snakeAnswer);
        var environmentOperations=snake.Workspace.Operations.Where(x=>x.Tool=="python_environment"&&x.DiagnosticStage=="tool_execution_result").ToArray();var stablePaths=new List<string>();var installedPygame=false;var agentSmokePassed=false;
        foreach(var operation in environmentOperations)
        {
            using var parameters=System.Text.Json.JsonDocument.Parse(operation.Parameters);
            if(parameters.RootElement.TryGetProperty("project_path",out var projectValue)&&projectValue.GetString()=="snake_game")stablePaths.Add(operation.ResolvedPath??operation.Target);
            if(parameters.RootElement.TryGetProperty("action",out var actionValue)&&actionValue.GetString()=="install"&&parameters.RootElement.TryGetProperty("packages",out var packagesValue)&&packagesValue.EnumerateArray().Any(x=>string.Equals(x.GetString(),"pygame",StringComparison.OrdinalIgnoreCase)))installedPygame=!operation.IsError&&operation.ExitCode==0;
            if(parameters.RootElement.TryGetProperty("action",out actionValue)&&actionValue.GetString()=="run"&&parameters.RootElement.TryGetProperty("arguments",out var runArgs)&&runArgs.EnumerateArray().Any(x=>x.GetString()=="--self-test"))agentSmokePassed=!operation.IsError&&operation.ExitCode==0&&operation.Result.Contains("SMOKE_TEST_OK",StringComparison.Ordinal);
        }
        True(stablePaths.Count>=2&&stablePaths.All(x=>Path.GetFullPath(x)==Path.GetFullPath(snakeEnvironment)),"repeated python_environment project_path calls drifted: "+string.Join(";",stablePaths));
        True(!Directory.Exists(Path.Combine(snakeProject,"snake_game",".venv"))&&!Directory.Exists(Path.Combine(snakeProject,"snake_game","snake_game",".venv")),"Snake workflow accumulated project_path nesting");
        True(installedPygame,"Qwen did not successfully install Pygame through the project environment tool");
        agentSmokePassed|=snake.Workspace.Operations.Any(x=>x.Tool=="run_process"&&x.DiagnosticStage=="tool_execution_result"&&!x.IsError&&x.ExitCode==0&&x.Result.Contains("SMOKE_TEST_OK",StringComparison.Ordinal));
        if(!agentSmokePassed)throw new InvalidOperationException("Qwen did not complete the requested Pygame --self-test; inspect the recorded tool sequence: "+snakeAnswer);
        LaboratoryToolResult SnakeRun(string json){using var args=System.Text.Json.JsonDocument.Parse(json);return snake.Workspace.ExecuteAsync("python_environment",args.RootElement,new LaboratoryProcessRunner(snake.Root),snake.Agent.ExecutionApprovalAsync,CancellationToken.None,false).GetAwaiter().GetResult();}
        var importCheck=SnakeRun(System.Text.Json.JsonSerializer.Serialize(new{action="run",project_path="snake_game",arguments=new[]{"-c","import pygame; print('PYGAME_VERSION='+pygame.version.ver)"}}));True(!importCheck.IsError&&importCheck.ExitCode==0&&importCheck.Text.Contains("PYGAME_VERSION="),"Pygame import was not independently confirmed: "+importCheck.Text);
        var smokeCheck=SnakeRun(System.Text.Json.JsonSerializer.Serialize(new{action="run",project_path="snake_game",arguments=new[]{"snake_game.py","--self-test"}}));True(!smokeCheck.IsError&&smokeCheck.ExitCode==0&&smokeCheck.Text.Contains("SMOKE_TEST_OK"),"created Snake program did not pass its smoke test: "+smokeCheck.Text);

        if(Environment.GetEnvironmentVariable("ORFEN_SNAKE_ONLY")=="1")return;
        var cancelled=Create("Cancel");using var cancellation=new CancellationTokenSource();
        var cancellationTask=cancelled.Agent.RunAsync([new ChatMessage("user","Подробно объясни, как работает цикл разработки и почему для больших проектов нужны планирование, тесты, ревью, контроль версий и документация. Дай длинный ответ с примерами.")],cancellation.Token);
        Thread.Sleep(1200);cancellation.Cancel();
        try{cancellationTask.GetAwaiter().GetResult();throw new InvalidOperationException("agent cancellation was ignored");}
        catch(OperationCanceledException){True(!cancelled.Workspace.Operations.Any(operation=>operation.DiagnosticStage=="tool_call_received"),"cancelled generation executed a tool");}
    }
    finally{try{engine.StopAsync().GetAwaiter().GetResult();}finally{if(keepArtifacts)Console.WriteLine($"REAL_AGENT_ARTIFACTS_PRESERVED={tempBase}");else try{Directory.Delete(tempBase,true);}catch{}}}
}

static void LaboratoryShellBackground()
{
    WithProcessRunner((runner,root)=>
    {
        using var shell=System.Text.Json.JsonDocument.Parse("{\"executable\":\"cmd.exe\",\"arguments\":[\"/d\",\"/s\",\"/c\",\"echo ready | findstr ready\"],\"timeout_seconds\":5}");
        var result=runner.RunAsync(shell.RootElement,null,CancellationToken.None,true,false).GetAwaiter().GetResult();
        True(!result.IsError&&result.Text.Contains("ready"),"shell pipeline failed");
        using var background=System.Text.Json.JsonDocument.Parse("{\"executable\":\"cmd.exe\",\"arguments\":[\"/d\",\"/s\",\"/c\",\"ping -n 20 127.0.0.1 >nul\"],\"background\":true}");
        var started=runner.RunAsync(background.RootElement,null,CancellationToken.None,true,false).GetAwaiter().GetResult();
        True(started.Status=="Running","background did not start");
        var pid=int.Parse(started.Text.Split("pid=")[1]);using var control=System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(new{pid}));
        True(runner.Status(control.RootElement).Text.Contains("Running"),"background status missing");
        True(!runner.Output(control.RootElement).IsError,"background output unavailable");
        True(!runner.StopAsync(control.RootElement).GetAwaiter().GetResult().IsError,"background stop failed");
    });
}

static void LaboratoryPowerShellEnvironment()
{
    WithProcessRunner((runner,root)=>
    {
        var payload=new {executable="powershell.exe",arguments=new[]{"-NoProfile","-Command","$input | ForEach-Object { $_ + ':' + $env:ORFEN_TEST_VALUE }"},stdin="hello\n",environment=new Dictionary<string,string>{{"ORFEN_TEST_VALUE","ready"}},timeout_seconds=15};
        using var args=System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(payload));
        var result=runner.RunAsync(args.RootElement,null,CancellationToken.None,true,false).GetAwaiter().GetResult();
        True(!result.IsError&&result.Text.Contains("hello:ready"),"PowerShell stdin/environment failed: "+result.Text);
    });
}

static void LaboratoryWorkspaceRestrictionCombinations()
{
    WithLaboratory((root,history)=>
    {
        var workspace=new LaboratoryWorkspace(root,history);var inside=Path.Combine(root,"Каталог с пробелами","данные.txt");var outside=Path.Combine(Path.GetDirectoryName(root)!,"outside-"+Guid.NewGuid().ToString("N")+".txt");
        using var insideArgs=System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(new{path=inside,content="inside"}));
        using var outsideArgs=System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(new{path=outside,content="outside"}));
        workspace.RestrictToWorkspace=true;var allowed=workspace.Execute("write_file",insideArgs.RootElement);True(!allowed.IsError&&File.ReadAllText(inside)=="inside","absolute path inside workspace was rejected");
        var deniedWrite=workspace.Execute("write_file",outsideArgs.RootElement);True(deniedWrite.IsError&&deniedWrite.Outcome==LaboratoryToolOutcome.Blocked&&deniedWrite.FailurePhase=="write_file"&&deniedWrite.ExceptionType==typeof(InvalidOperationException).FullName&&!string.IsNullOrWhiteSpace(deniedWrite.DiagnosticDetail),"restricted write_file error lacked a concrete diagnostic cause");
        workspace.RestrictToWorkspace=false;var unrestricted=workspace.Execute("write_file",outsideArgs.RootElement);True(!unrestricted.IsError&&File.ReadAllText(outside)=="outside","unrestricted absolute path blocked");
    });
}

static void LaboratoryDevelopmentToolchains()
{
    WithProcessRunner((runner,root)=>
    {
        foreach(var (executable,arguments,expected) in new[]{
            ("python",new[]{"-c","print('python-ready')"},"python-ready"),
            ("node",new[]{"-e","console.log('node-ready')"},"node-ready"),
            ("dotnet",new[]{"--version"},".")})
        {
            using var json=System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(new{executable,arguments,timeout_seconds=30}));
            var result=runner.RunAsync(json.RootElement,null,CancellationToken.None,true,false).GetAwaiter().GetResult();
            True(!result.IsError&&result.Text.Contains(expected),$"{executable} failed: {result.Text}");
        }
    });
}

static void LaboratoryRefreshedPathTools()
{
    WithProcessRunner((runner,root)=>
    {
        foreach(var executable in new[]{"uv","node","npm","pip","git","curl","dotnet"})
        {
            var args=executable=="curl"?new[]{"--version"}:new[]{"--version"};
            using var json=System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(new{executable,arguments=args,timeout_seconds=30}));
            var result=runner.RunAsync(json.RootElement,null,CancellationToken.None,true,false).GetAwaiter().GetResult();
            True(!result.IsError,$"{executable} unavailable through laboratory: {result.Text}");
        }
    });
}

static void LaboratoryCompleteProcessOutput()
{
    WithProcessRunner((runner,root)=>
    {
        using var request=System.Text.Json.JsonDocument.Parse("""{"executable":"python","arguments":["-c","print('BEGIN'); print('x' * 100000); print('END')"],"timeout_seconds":30}""");
        var result=runner.RunAsync(request.RootElement,null,CancellationToken.None,true,false).GetAwaiter().GetResult();
        True(!result.IsError,"long process failed");
        True(result.StandardOutputReference is not null&&result.StandardErrorReference is not null,"structured output references missing");
        var line=result.Text.Split('\n').First(x=>x.StartsWith("STDOUT_FILE: "));
        var path=line["STDOUT_FILE: ".Length..].Trim();
        True(File.Exists(path),"full output file missing");
        var full=File.ReadAllText(path);
        True(full.StartsWith("BEGIN")&&full.Contains("END")&&full.Length>100000,"full output was truncated");
        True(result.Text.Contains("BEGIN")&&result.Text.Contains("END")&&result.Text.Length>100000,"original process output was truncated");
        File.Delete(path);
        var errorLine=result.Text.Split('\n').First(x=>x.StartsWith("STDERR_FILE: "));
        File.Delete(errorLine["STDERR_FILE: ".Length..].Trim());
    });
}

static void LaboratoryEnvironmentPassportTest()
{
    var passport=LaboratoryEnvironmentPassport.CreateAsync(CancellationToken.None).GetAwaiter().GetResult();
    True(passport.Text.Contains("python:")&&passport.Text.Contains("uv:")&&passport.Text.Contains("cmd:"),"environment inventory incomplete");
    True(passport.Text.Contains("Python 3.12")||passport.Text.Contains("3.12"),"managed Python not listed");
}

static void LaboratoryProgressWarning()
{
    var monitor=new LaboratoryActionMonitor();
    const string sameArguments="{\"executable\":\"python\",\"arguments\":[\"missing.py\"]}";
    True(monitor.Observe("run_process",sameArguments,"ERROR: build failed",true)==null,"first failure warned");
    True(monitor.Observe("process_status","pid 1","STATUS: Running",false)==null,"polling warned");
    True(monitor.Observe("run_process",sameArguments,"ERROR: build failed",true)==null,"second failure warned");
    var warning=monitor.Observe("run_process",sameArguments,"ERROR: build failed",true);True(warning is not null&&warning.Contains("Repeated failure in run_process",StringComparison.Ordinal)&&warning.Contains("Change the approach",StringComparison.Ordinal),"repeat failure did not provide actionable diagnostics");
    True(monitor.Observe("run_process","{\"executable\":\"python\",\"arguments\":[\"other.py\"]}","ERROR: build failed",true)==null,"fourth failure should not warn again before the next threshold");
    True(monitor.Observe("write_file","file A","OK",false)==null,"success warned");
    True(monitor.Observe("run_process",sameArguments,"ERROR: build failed",true)==null,"progress did not reset warning");
}

static void LaboratoryProcessAccessCombinations()
{
    WithProcessRunner((runner,root)=>
    {
        using var request=System.Text.Json.JsonDocument.Parse("""{"executable":"cmd.exe","arguments":["/d","/c","echo access-ready"],"timeout_seconds":10}""");
        foreach(var restricted in new[]{true,false})
        foreach(var fullAccess in new[]{true,false})
        {
            var approvalCalls=0;
            var result=runner.RunAsync(request.RootElement,(_,_)=>{approvalCalls++;return Task.FromResult(true);},CancellationToken.None,fullAccess,restricted).GetAwaiter().GetResult();
            if(restricted){True(result.IsError&&result.Outcome==LaboratoryToolOutcome.Blocked,"restricted CMD unexpectedly ran");True(approvalCalls==0,"blocked program requested approval");}
            else{True(result!=null&&!result.IsError&&result.Text.Contains("access-ready"),"unrestricted CMD failed");True(approvalCalls==(fullAccess?0:1),"approval state mismatch");}
        }
    });
}

static void LaboratoryToolHelpAndPythonEnvironment()
{
    WithLaboratory((root,history)=>
    {
        var workspace=new LaboratoryWorkspace(root,history);var project=Path.Combine(root,"Проект с пробелом");var runner=new LaboratoryProcessRunner(root);var approve=new Func<LaboratoryExecutionRequest,CancellationToken,Task<bool>>((_,_)=>Task.FromResult(true));
        LaboratoryToolResult Execute(string name,string json)
        {using var args=System.Text.Json.JsonDocument.Parse(json);runner.SetRootPath(workspace.RootPath);return workspace.ExecuteAsync(name,args.RootElement,runner,approve,CancellationToken.None,true).GetAwaiter().GetResult();}
        var discover=Execute("python_environment","""{"action":"discover"}""");
        True(!discover.IsError&&discover.Text.Contains("3.12")&&discover.ExitCode==0,"managed Python discovery failed: "+discover.Text);
        using(var deniedArgs=System.Text.Json.JsonDocument.Parse("""{"executable":"uv","topic":"venv"}"""))
        {
            var denied=workspace.ExecuteAsync("tool_help",deniedArgs.RootElement,runner,(_,_)=>Task.FromResult(false),CancellationToken.None,false).GetAwaiter().GetResult();
            True(denied.IsError&&denied.Outcome==LaboratoryToolOutcome.Denied&&denied.ExitCode is null,"tool_help bypassed process confirmation");
        }
        using(var blockedArgs=System.Text.Json.JsonDocument.Parse("""{"executable":"cmd","topic":"/?"}"""))
        {
            var blocked=workspace.ExecuteAsync("tool_help",blockedArgs.RootElement,runner,approve,CancellationToken.None,true).GetAwaiter().GetResult();
            True(blocked.IsError&&blocked.Outcome==LaboratoryToolOutcome.Blocked,"workspace restriction was bypassed by tool_help/full access");
        }
        var help=Execute("tool_help","""{"executable":"uv","topic":"venv"}""");
        True(!help.IsError&&help.Text.Contains("--python")&&help.ExitCode==0,"uv help missing expected options");
        True(help.Text.Contains("STDOUT_FILE:")&&help.StandardOutputReference is not null&&File.Exists(help.StandardOutputReference),"tool_help original output was not preserved");
        True(help.StandardOutput!.Length>3000&&new FileInfo(help.StandardOutputReference!).Length>=help.StandardOutput.Length,"tool_help did not exercise a large help response");
        var projectPath=Path.GetFileName(project);
        var madeDirectory=workspace.Execute("create_directory",System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(new{path=projectPath})).RootElement);
        True(!madeDirectory.IsError&&Directory.Exists(project),"project directory was not created");
        var create=Execute("python_environment",System.Text.Json.JsonSerializer.Serialize(new{action="create",project_path=projectPath,python_version="3.12"}));
        var python=Path.Combine(project,".venv","Scripts","python.exe");True(!create.IsError&&File.Exists(python)&&create.Outcome==LaboratoryToolOutcome.SuccessChanged,"project venv was not created: "+create.Text);
        var expectedEnvironment=Path.GetFullPath(Path.Combine(project,".venv"));Equal(expectedEnvironment,create.ResolvedPath!);Equal(project,workspace.ProjectRootPath);
        var repeatCreate=Execute("python_environment",System.Text.Json.JsonSerializer.Serialize(new{action="create",project_path=projectPath}));True(!repeatCreate.IsError&&repeatCreate.Outcome==LaboratoryToolOutcome.AlreadyExists&&repeatCreate.StateChanged==false,"repeated explicit project_path nested the venv or reported a change");Equal(expectedEnvironment,repeatCreate.ResolvedPath!);Equal(project,workspace.ProjectRootPath);
        var install=Execute("python_environment",System.Text.Json.JsonSerializer.Serialize(new{action="install",project_path=projectPath,packages=new[]{"colorama"}}));
        True(!install.IsError,"dependency installation failed: "+install.Text);
        Equal(expectedEnvironment,install.ResolvedPath!);Equal(project,workspace.ProjectRootPath);
        var runDirectory=Path.Combine(project,"run-area");Directory.CreateDirectory(runDirectory);
        var run=Execute("python_environment",System.Text.Json.JsonSerializer.Serialize(new{action="run",project_path=projectPath,working_directory="run-area",arguments=new[]{"-c","import os,sys,colorama; print(sys.executable); print('CWD='+os.getcwd()); print('environment-ok')"}}));
        True(!run.IsError&&run.Text.Contains("environment-ok")&&run.Text.Contains(expectedEnvironment)&&run.Text.Contains("CWD="+runDirectory),"project interpreter/cwd was not used: "+run.Text);Equal(expectedEnvironment,run.ResolvedPath!);Equal(project,workspace.ProjectRootPath);
        var check=Execute("python_environment",System.Text.Json.JsonSerializer.Serialize(new{action="check",project_path=projectPath}));True(!check.IsError&&check.Text.Contains("EXECUTABLE=")&&check.Text.Contains("CWD="+project),"repeat environment discovery did not report interpreter/cwd: "+check.Text);Equal(expectedEnvironment,check.ResolvedPath!);Equal(project,workspace.ProjectRootPath);
        var secondInstall=Execute("python_environment",System.Text.Json.JsonSerializer.Serialize(new{action="install",project_path=projectPath,packages=new[]{"colorama"}}));True(!secondInstall.IsError&&secondInstall.ExitCode==0,"repeat dependency installation failed: "+secondInstall.Text);Equal(expectedEnvironment,secondInstall.ResolvedPath!);Equal(project,workspace.ProjectRootPath);
        var nestedWrong=Path.Combine(project,"Проект с пробелом",".venv");var doublyNestedWrong=Path.Combine(project,"Проект с пробелом","Проект с пробелом",".venv");True(!Directory.Exists(nestedWrong)&&!Directory.Exists(doublyNestedWrong),"cumulative project_path nesting reappeared");
        foreach(var reference in new[]{help.StandardOutputReference,help.StandardErrorReference}.Where(x=>!string.IsNullOrWhiteSpace(x)))try{File.Delete(reference!);}catch{}
    });
}

static void LaboratoryPythonVersionMismatch()
{
    WithLaboratory((root,history)=>
    {
        var workspace=new LaboratoryWorkspace(root,history);
        var runner=new LaboratoryProcessRunner(root);
        LaboratoryToolResult Execute(object payload)
        {
            using var args=System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(payload));
            return workspace.ExecuteAsync("python_environment",args.RootElement,runner,(_,_)=>Task.FromResult(true),CancellationToken.None,true).GetAwaiter().GetResult();
        }
        var project=Path.Combine(root,"snake_game");Directory.CreateDirectory(project);
        var discover=Execute(new{action="discover",project_path="snake_game"});True(!discover.IsError&&discover.ExitCode==0,"discovery failed");
        var create=Execute(new{action="create",project_path="snake_game",python_version="3.12"});
        True(!create.IsError&&create.ExitCode==0,"creation failed: "+create.Text);
        var python=Path.Combine(project,".venv","Scripts","python.exe");
        True(File.Exists(python),"missing interpreter");
        var match=Execute(new{action="create",project_path="snake_game",python_version="3.12"});
        True(!match.IsError&&match.Outcome==LaboratoryToolOutcome.AlreadyExists&&match.Text.Contains("ACTUAL_VERSION: 3.12."),"matching version not verified: "+match.Text);
        var mismatch=Execute(new{action="create",project_path="snake_game",python_version="3.14.7"});
        True(mismatch.IsError&&mismatch.ErrorKind=="python_version_mismatch"&&mismatch.Text.Contains("3.14.7")&&mismatch.Text.Contains("3.12.")&&mismatch.ResolvedPath==Path.Combine(project,".venv")&&File.Exists(python),"mismatch lost version or changed environment: "+mismatch.Text);
        var second=Execute(new{action="create",project_path="snake_game",environment_path=".venv-other",python_version="3.12"});
        True(!second.IsError&&File.Exists(Path.Combine(project,".venv-other","Scripts","python.exe"))&&File.Exists(python),"second environment failed: "+second.Text);
        var check=Execute(new{action="check",project_path="snake_game"});
        True(!check.IsError&&check.Text.Contains(python)&&!Directory.Exists(Path.Combine(project,"snake_game")),"check used incorrect interpreter: "+check.Text);
        var install=Execute(new{action="install",project_path="snake_game",packages=new[]{"colorama"}});
        True(!install.IsError&&install.ExitCode==0,"install failed: "+install.Text);
        var packages=Execute(new{action="check",project_path="snake_game",packages=new[]{"colorama","orfen-missing-package"}});
        True(!packages.IsError&&packages.Text.Contains("PACKAGE=colorama==")&&packages.Text.Contains("orfen-missing-package (not installed)"),"package versions not reported: "+packages.Text);
        var run=Execute(new{action="run",project_path="snake_game",arguments=new[]{"-c","import colorama,sys; print(sys.executable)"}});
        True(!run.IsError&&run.ExitCode==0&&run.Text.Contains(python),"run used incorrect interpreter: "+run.Text);
    });
}

static void LaboratoryPythonEnvironmentPathStability()
{
    WithLaboratory((root,history)=>
    {
        var workspace=new LaboratoryWorkspace(root,history);var runner=new LaboratoryProcessRunner(root);var approve=new Func<LaboratoryExecutionRequest,CancellationToken,Task<bool>>((_,_)=>Task.FromResult(true));
        LaboratoryToolResult Execute(string json)
        {using var args=System.Text.Json.JsonDocument.Parse(json);runner.SetRootPath(workspace.RootPath);return workspace.ExecuteAsync("python_environment",args.RootElement,runner,approve,CancellationToken.None,false).GetAwaiter().GetResult();}
        var discover=Execute("""{"action":"discover"}""");True(!discover.IsError&&discover.ExitCode==0,"python discovery failed: "+discover.Text);
        const string projectName="snake_game";var project=Path.Combine(root,projectName);var created=workspace.Execute("create_directory",System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(new{path=projectName})).RootElement);True(!created.IsError&&Directory.Exists(project),"project directory create failed");
        var expectedEnvironment=Path.GetFullPath(Path.Combine(project,".venv"));
        using(var cwdArgs=System.Text.Json.JsonDocument.Parse("""{"executable":"python","arguments":["-c","import os; print(os.getcwd())"],"working_directory":"snake_game"}"""))
        {
            // After python_environment selects the nested project, public process paths still use workspace root.
            var before=runner.RunAsync(cwdArgs.RootElement,approve,CancellationToken.None,false,true,workspace.ExecutionContext()).GetAwaiter().GetResult();
            True(!before.IsError&&before.WorkingDirectory==project,"initial workspace-relative cwd failed");
        }
        LaboratoryToolResult SameProject(string action,Dictionary<string,object?> extra)
        {var values=new Dictionary<string,object?>(extra){{"action",action},{"project_path",projectName}};return Execute(System.Text.Json.JsonSerializer.Serialize(values));}
        var create=SameProject("create",new Dictionary<string,object?>{{"python_version","3.12"}});True(!create.IsError&&create.Outcome==LaboratoryToolOutcome.SuccessChanged&&create.ResolvedPath==expectedEnvironment,"venv create resolved an unstable path: "+create.Text);
        using(var cwdArgs=System.Text.Json.JsonDocument.Parse("""{"executable":"python","arguments":["-c","import os; print(os.getcwd())"],"working_directory":"snake_game"}"""))
        {
            var processRun=runner.RunAsync(cwdArgs.RootElement,approve,CancellationToken.None,false,true,workspace.ExecutionContext()).GetAwaiter().GetResult();
            True(!processRun.IsError&&processRun.WorkingDirectory==project,"run_process rebased cwd on the previous Python project: "+processRun.Text);
        }
        using(var missing=System.Text.Json.JsonDocument.Parse("""{"executable":"python","working_directory":"snake_game/missing"}"""))
        {
            var failure=runner.RunAsync(missing.RootElement,approve,CancellationToken.None,false,true,workspace.ExecutionContext()).GetAwaiter().GetResult();
            True(failure.IsError&&failure.Text.Contains("argument=snake_game/missing")&&failure.Text.Contains("base="+root)&&failure.Text.Contains("resolved=")&&failure.Text.Contains("Use an existing"),"cwd failure lacked actionable diagnostics");
        }
        var install=SameProject("install",new Dictionary<string,object?>{{"packages",new[]{"colorama"}}});True(!install.IsError&&install.ResolvedPath==expectedEnvironment,"dependency install resolved an unstable path: "+install.Text);
        var check=SameProject("check",new Dictionary<string,object?>());True(!check.IsError&&check.ResolvedPath==expectedEnvironment&&check.Text.Contains(expectedEnvironment),"re-discovered interpreter path changed: "+check.Text);
        var runArea=Path.Combine(project,"run-area");Directory.CreateDirectory(runArea);
        var run=SameProject("run",new Dictionary<string,object?>{{"working_directory","run-area"},{"arguments",new[]{"-c","import colorama,os,sys; print(sys.executable); print(os.getcwd())"}}});True(!run.IsError&&run.ResolvedPath==expectedEnvironment&&run.Text.Contains(runArea),"run cwd changed project or environment base: "+run.Text);
        var repeatInstall=SameProject("install",new Dictionary<string,object?>{{"packages",new[]{"colorama"}}});True(!repeatInstall.IsError&&repeatInstall.ResolvedPath==expectedEnvironment,"repeat dependency install drifted: "+repeatInstall.Text);
        True(workspace.ProjectRootPath==project&&File.Exists(Path.Combine(expectedEnvironment,"Scripts","python.exe")),"project/environment root changed during sequence");
        True(!Directory.Exists(Path.Combine(project,projectName,".venv"))&&!Directory.Exists(Path.Combine(project,projectName,projectName,".venv")),"same project_path accumulated nested directories");
    });
}

static void LaboratoryStructuredOutcomesAndPaths()
{
    WithLaboratory((root,history)=>
    {
        var workspace=new LaboratoryWorkspace(root,history);System.Text.Json.JsonElement Args(string json)=>System.Text.Json.JsonDocument.Parse(json).RootElement.Clone();
        var directory=Path.Combine("Папка с пробелом","вложенный проект");var created=workspace.Execute("create_directory",Args(System.Text.Json.JsonSerializer.Serialize(new{path=directory})));
        True(created.Outcome==LaboratoryToolOutcome.SuccessChanged&&created.StateChanged==true,"directory create did not report state change");
        var repeated=workspace.Execute("create_directory",Args(System.Text.Json.JsonSerializer.Serialize(new{path=directory})));
        True(repeated.Outcome==LaboratoryToolOutcome.AlreadyExists&&!repeated.IsError&&repeated.StateChanged==false,"existing directory result was inaccurate");
        var file=Path.Combine(directory,"данные.txt");var write=workspace.Execute("write_file",Args(System.Text.Json.JsonSerializer.Serialize(new{path=file,content="текст"})));
        True(write.Outcome==LaboratoryToolOutcome.SuccessChanged&&write.ResolvedPath==Path.GetFullPath(Path.Combine(root,file)),"resolved file path was not recorded");
        var same=workspace.Execute("replace_file",Args(System.Text.Json.JsonSerializer.Serialize(new{path=file,content="текст"})));
        True(same.Outcome==LaboratoryToolOutcome.SuccessUnchanged&&same.StateChanged==false,"no-op replacement reported a mutation");
        var read=workspace.Execute("read_file",Args(System.Text.Json.JsonSerializer.Serialize(new{path=Path.GetFullPath(Path.Combine(root,file))})));
        True(read.Outcome==LaboratoryToolOutcome.SuccessUnchanged&&!read.IsError&&read.Text=="текст","absolute read inside workspace failed");
        var blocked=workspace.Execute("read_file",Args(System.Text.Json.JsonSerializer.Serialize(new{path=Path.GetTempPath()})));
        True(blocked.IsError,"absolute path outside restricted workspace was accepted");
        using var escape=System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(new{action="create",project_path="..\\outside",environment_path=".venv"}));
        var runner=new LaboratoryProcessRunner(root);var envEscape=workspace.ExecuteAsync("python_environment",escape.RootElement,runner,null,CancellationToken.None,true).GetAwaiter().GetResult();
        True(envEscape.IsError&&envEscape.Outcome==LaboratoryToolOutcome.Blocked,"nested project traversal escaped workspace");
    });
}

static void LaboratoryProcessWorkingDirectory()
{
    WithProcessRunner((runner,root)=>
    {
        var cwd=Path.Combine(root,"Проект с пробелом","подпапка");Directory.CreateDirectory(cwd);var context=new LaboratoryExecutionContext(root,Path.GetDirectoryName(cwd)!,cwd,null,false,true);
        using var request=System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(new{executable="python",arguments=new[]{"-c","import os; print(os.getcwd()); open('файл.txt','w',encoding='utf-8').write('ok')"},working_directory=cwd,timeout_seconds=30}));
        var result=runner.RunAsync(request.RootElement,null,CancellationToken.None,true,false,context).GetAwaiter().GetResult();
        True(!result.IsError&&result.ExitCode==0&&result.Text.Contains(cwd),"absolute cwd with Unicode/spaces failed: "+result.Text);
        True(File.ReadAllText(Path.Combine(cwd,"файл.txt"))=="ok","process did not run in requested cwd");Equal(cwd,result.WorkingDirectory!);
        var restrictedContext=context with{RestrictToWorkspace=true};
        var restricted=runner.RunAsync(request.RootElement,null,CancellationToken.None,true,true,restrictedContext).GetAwaiter().GetResult();
        True(!restricted.IsError&&restricted.ExitCode==0&&restricted.Text.Contains(cwd),"absolute cwd inside restricted workspace was rejected: "+restricted.Text);
    });
}

static void LaboratoryAutonomousEnvironmentIntegration()
{
    WithProcessRunner((runner,root)=>
    {
        LaboratoryToolResult Run(string executable,string[] arguments,int timeout=600)
        {
            using var json=System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(new{executable,arguments,timeout_seconds=timeout}));
            return runner.RunAsync(json.RootElement,null,CancellationToken.None,true,false).GetAwaiter().GetResult();
        }
        void Success(string label,LaboratoryToolResult result)=>True(!result.IsError,$"{label}: {result.Text}");
        Success("uv python install",Run("uv",["python","install","3.12"]));
        Success("uv venv",Run("uv",["venv","--python","3.12",".venv"]));
        var interpreter=Path.Combine(root,".venv","Scripts","python.exe");
        Success("uv pip install",Run("uv",["pip","install","--python",interpreter,"colorama"]));
        Success("import external library",Run(interpreter,["-c","import colorama; print('isolated-ready')"]));
        var failed=Run("uv",["pip","install","--python",interpreter,"orfen-nonexistent-package-123456789","--offline"],30);
        True(failed.IsError&&failed.Text.Contains("EXIT_CODE:"),"dependency failure was not diagnosed");
        var downloaded=Path.Combine(root,"downloaded-license.txt");
        Success("curl download",Run("curl",["-L","--fail","-o",downloaded,"https://raw.githubusercontent.com/astral-sh/uv/main/LICENSE-MIT"],60));
        True(File.Exists(downloaded)&&new FileInfo(downloaded).Length>0,"downloaded file missing");
        var zip=Path.Combine(root,"sample.zip");
        using(var archive=System.IO.Compression.ZipFile.Open(zip,System.IO.Compression.ZipArchiveMode.Create))
        {var entry=archive.CreateEntry("sample.txt");using var writer=new StreamWriter(entry.Open());writer.Write("archive-ready");}
        Success("tar extract",Run("tar",["-xf",zip]));
        True(File.ReadAllText(Path.Combine(root,"sample.txt"))=="archive-ready","archive content incorrect");
    });
}

static void WithLaboratory(Action<string,string> test)
{
    var basePath=Path.Combine(Path.GetTempPath(),"Orfen-HistoryTests-"+Guid.NewGuid().ToString("N"));var root=Path.Combine(basePath,"Projects","Default");var history=Path.Combine(basePath,"History");
    try{test(root,history);}finally{try{Directory.Delete(basePath,true);}catch{}}
}


static void SafeSourceEditing()
{
    var definitions=LaboratoryAgent.Definitions();
    var names=definitions.Select(d=>System.Text.Json.JsonSerializer.SerializeToElement(d).GetProperty("function").GetProperty("name").GetString()).ToArray();
    True(!names.Contains("apply_patch")&&!names.Contains("move_file")&&names.Contains("replace_text")&&names.Contains("move_path"),"legacy tools advertised to model");
    var legacySchemas=LaboratoryToolArgumentValidator.CreateSchemas(definitions.Concat(LaboratoryAgent.LegacyDefinitions()).ToArray());
    True(LaboratoryToolArgumentValidator.Validate("apply_patch",System.Text.Json.JsonSerializer.SerializeToElement(new{path="a",old_text="b",new_text="c"}),legacySchemas)==null,"legacy patch schema rejected");
    True(LaboratoryToolArgumentValidator.Validate("move_file",System.Text.Json.JsonSerializer.SerializeToElement(new{source_path="a",destination_path="b"}),legacySchemas)==null,"legacy move schema rejected");
    var current=System.Text.Json.JsonSerializer.SerializeToElement(definitions).EnumerateArray().Single(x=>x.GetProperty("function").GetProperty("name").GetString()=="replace_text").GetRawText();
    var previous=System.Text.Json.JsonSerializer.Serialize(new{type="function",function=new{name="replace_text",description="Изменяет существующий файл, заменяя ровно одно точное вхождение old_text на new_text. Если новое содержимое совпадает с исходным, возвращает успешный результат без изменения.",parameters=new{type="object",properties=new{path=new{type="string"},old_text=new{type="string"},new_text=new{type="string"}},required=new[]{"path","old_text","new_text"},additionalProperties=false}}});
    Console.WriteLine($"replace_text serialized JSON chars: before={previous.Length}, after={current.Length}");
    WithLaboratory((root,history)=>
    {
        var ws=new LaboratoryWorkspace(root,history);
        var path=Path.Combine(root,"snake.py");
        LaboratoryToolResult Call(string name,object args)=>ws.Execute(name,System.Text.Json.JsonSerializer.SerializeToElement(args));
        void Reset(string text)=>File.WriteAllText(path,text,new System.Text.UTF8Encoding(true));
        Reset("def move():\r\n    step()\r\n    \r\n    step()\r\n");
        var original=File.ReadAllBytes(path);
        var duplicate=Call("replace_text",new{path="snake.py",old_text="    step()",new_text=""});
        True(duplicate.IsError&&duplicate.Text.Contains("count=2")&&duplicate.Text.Contains("2, 4"),"duplicate locations missing");
        True(original.SequenceEqual(File.ReadAllBytes(path)),"failed edit modified file");
        var mismatch=Call("replace_text",new{path="snake.py",old_text="def move():\n    step()\n\n    step()",new_text=""});
        True(mismatch.IsError&&mismatch.Text.Contains("no exact match")&&mismatch.Text.Contains("CRLF=")&&mismatch.Text.Contains("Closest candidate"),"whitespace diagnosis missing");
        True(Call("read_file",new{path="snake.py"}).Text.Contains("    \r\n"),"read_file lost whitespace");
        True(Call("read_lines",new{path="snake.py",start_line=3,count=2}).Text.Contains("3:     "),"read_lines lost whitespace");
        var stale=Call("replace_text",new{path="snake.py",start_line=4,end_line=4,expected_text="wrong",new_text=""});
        True(stale.IsError&&stale.Text.Contains("step()")&&original.SequenceEqual(File.ReadAllBytes(path)),"stale range changed file");
        var deleted=Call("replace_text",new{path="snake.py",start_line=3,end_line=4,expected_text="    \r\n    step()",new_text=""});
        True(!deleted.IsError&&File.ReadAllText(path)=="def move():\r\n    step()\r\n","range deletion failed");
        True(File.ReadAllBytes(path).Take(3).SequenceEqual(new byte[]{0xef,0xbb,0xbf}),"BOM lost");
        var replacement=Call("replace_text",new{path="snake.py",start_line=2,end_line=2,expected_text="    step()",new_text="\tmove()"});
        True(!replacement.IsError&&File.ReadAllText(path)=="def move():\r\n\tmove()\r\n","range replacement failed");
        var noChange=Call("replace_text",new{path="snake.py",old_text="\tmove()",new_text="\tmove()"});
        True(!noChange.IsError&&noChange.Outcome==LaboratoryToolOutcome.SuccessUnchanged,"unchanged outcome missing");
        var exact=Call("replace_text",new{path="snake.py",old_text="\tmove()",new_text="\tadvance()"});
        True(!exact.IsError&&File.ReadAllText(path).Contains("\tadvance()"),"exact edit failed: "+exact.Text+" / "+File.ReadAllText(path));
        var missing=Call("replace_text",new{path="snake.py",old_text="    advance()",new_text=""});
        True(missing.IsError&&missing.Text.Contains("tabs="),"tab diagnostic missing");
        File.WriteAllText(path,"a\nb\r\nc\n",new System.Text.UnicodeEncoding(false,true,true));
        True(!Call("replace_text",new{path="snake.py",start_line=2,end_line=2,expected_text="b",new_text="B"}).IsError,"UTF16 edit failed");
        True(File.ReadAllText(path)=="a\nB\r\nc\n"&&File.ReadAllBytes(path).Take(2).SequenceEqual(new byte[]{0xff,0xfe}),"mixed endings or encoding lost");
        True(!Call("apply_patch",new{path="snake.py",old_text="B",new_text="C"}).IsError,"legacy patch failed");
        var oldMove=Call("move_file",new{source_path="snake.py",destination_path="missing/snake.py"});
        True(oldMove.IsError&&File.Exists(path),"legacy move created missing parent");
        True(!Call("move_path",new{source_path="snake.py",destination_path="nested/snake.py"}).IsError&&File.Exists(Path.Combine(root,"nested","snake.py")),"move_path failed to create parent");
    });
}

static void WorkspacePathAndFailureEvidence()
{
    WithLaboratory((root,history)=>
    {
        var ws=new LaboratoryWorkspace(root,history);
        var args=System.Text.Json.JsonDocument.Parse("""{"path":"nested"}""").RootElement;
        var created=ws.Execute("create_directory",args);
        True(created.Text.Contains(Path.Combine(root,"nested")),"created directory absolute path missing");
    });
    True(LaboratoryActionMonitor.FailureEvidence("ERROR: Pygame build failed",false,0)?.Contains("returned 0")==true,"zero exit error hidden");
    True(LaboratoryActionMonitor.FailureEvidence("WARNING: harmless",false,0)==null,"warning treated as failure");
    var monitor=new LaboratoryActionMonitor();
    True(monitor.Observe("run_process","a","ModuleNotFoundError: No module named 'msvccompiler'",true)==null,"premature warning");
    True(monitor.Observe("python_environment","b","ModuleNotFoundError: No module named 'msvccompiler'",true)==null,"premature warning");
    True(monitor.Observe("run_process","c","ModuleNotFoundError: No module named 'msvccompiler'",true)==null,"different tools must maintain separate failure counts");
    True(monitor.Observe("run_process","d","ModuleNotFoundError: No module named 'msvccompiler'",true)==null,"second same-tool failure warned prematurely");
    True(monitor.Observe("run_process","e","ModuleNotFoundError: No module named 'msvccompiler'",true)!=null,"same tool and cause with different arguments was not detected");
}

static void ToolDeliveryAndProjectPagination()
{
    var id=Guid.NewGuid();var original=string.Concat(Enumerable.Repeat("Пример кода 😀\n",2000));
    var delivery=ToolResultDelivery.Prepare(original,id,6000);
    True(delivery.Partial&&delivery.Text.Contains(id.ToString())&&delivery.Text.Contains("Неполный"),"missing partial metadata");
    var full=ToolResultDelivery.Page(original,id,0,5000);
    True(full.Contains("next_offset_chars=")&&full.Contains("Пример"),"page metadata or Unicode lost");
    True(!ToolResultDelivery.Prepare("маленький результат",id,6000).Partial,"small result truncated");
    True(ToolResultDelivery.Page(original,id,-1,50).StartsWith("ERROR:"),"invalid offset accepted");
    WithLaboratory((root,history)=>
    {
        foreach(var name in new[]{".venv",".venv312","custom-env","site-packages","node_modules",".git"})
        {
            var dir=Path.Combine(root,name);Directory.CreateDirectory(dir);
            if(name=="custom-env")File.WriteAllText(Path.Combine(dir,"pyvenv.cfg"),"home = python");
            File.WriteAllText(Path.Combine(dir,"hidden.py"),"needle");
        }
        for(int i=0;i<30;i++)File.WriteAllText(Path.Combine(root,$"file{i:D2}.py"),"needle");
        var ws=new LaboratoryWorkspace(root,history);
        System.Text.Json.JsonElement Args(string s)=>System.Text.Json.JsonDocument.Parse(s).RootElement.Clone();
        var page=ws.Execute("list_files",Args("""{"limit":5,"depth":3}"""));
        using var first=System.Text.Json.JsonDocument.Parse(page.Text);
        True(first.RootElement.GetProperty("has_more").GetBoolean(),"pagination missing");
        var found=ws.Execute("find_files",Args("""{"pattern":"*.py","limit":50}"""));
        True(found.Text.Contains("file00.py")&&!found.Text.Contains("hidden.py"),"dependency traversal leaked");
        var explicitEnv=ws.Execute("list_files",Args("""{"path":"custom-env"}"""));
        True(explicitEnv.Text.Contains("hidden.py"),"explicit environment inspection blocked");
        var search=ws.Execute("search_text",Args("""{"query":"needle","limit":3}"""));
        using var matches=System.Text.Json.JsonDocument.Parse(search.Text);
        True(matches.RootElement.GetProperty("has_more").GetBoolean(),"search pagination missing");
    });
}

static void EfficiencyTestReports()
{
    var unit=TestOutputParser.Parse("Ran 3 tests in 0.012s\n\nFAILED (failures=1)\n");
    True(unit.Status==TestRunStatus.Failed&&unit.Total==3&&unit.Passed==2&&unit.Failed==1,"unittest summary");
    var pytest=TestOutputParser.Parse("=== 2 passed, 1 failed in 0.12s ===");
    True(pytest.Status==TestRunStatus.Failed&&pytest.Total==3,"pytest summary");
    var dotnet=TestOutputParser.Parse("Failed! - Failed: 1, Passed: 2, Skipped: 0, Total: 3, Duration: 12 ms");
    True(dotnet.Status==TestRunStatus.Failed&&dotnet.Passed==2,"dotnet summary");
    True(TestOutputParser.Parse("a failed attempt, passed later").Status==TestRunStatus.Unknown,"loose word detection");
    True(TestOutputParser.Parse("hello",false).Status==TestRunStatus.NotApplicable,"non-test command");
}
static void TaskObservation()
{
    var observer=new LaboratoryTaskObserver();
    observer.Observe(new LaboratoryToolResult("unchanged","file"){StateChanged=false});
    True(observer.ConfirmedChanges==0,"unchanged counted as mutation");
    observer.Observe(new LaboratoryToolResult("changed","file"){StateChanged=true});
    True(observer.ConfirmedChanges==1,"successful change not counted");
    observer.Observe(new LaboratoryToolResult("failed tests","run_process"){ExitCode=0,TestSummary=new(TestRunStatus.Failed,3,2,1)});
    True(observer.TestRuns==1&&observer.Errors==1,"failed tests with exit code 0 were not observed");
    observer.Observe(new LaboratoryToolResult("passed tests","run_process"){ExitCode=0,TestSummary=new(TestRunStatus.Passed,3,3,0)});
    True(observer.Operations==4&&observer.TestRuns==2&&observer.Errors==1,"passing rerun was not counted correctly");
}
static void EfficiencyEncodings()=>WithProcessRunner((runner,root)=>
{
    foreach(var item in new[]{("utf-8","d09fd180d0b8d0b2d0b5d182"),("windows-1251","cff0e8e2e5f2"),("cp866","8fe0a8a2a5e2")})
    {
        var request=System.Text.Json.JsonSerializer.Serialize(new{executable="python",arguments=new[]{"-c","import sys; sys.stdout.buffer.write(bytes.fromhex('"+item.Item2+"'))"},output_encoding=item.Item1});
        var result=Run(runner,request);
        True(!result.IsError&&result.StandardOutput=="Привет","decode "+item.Item1);
        True(result.StandardOutputReference!=null&&File.Exists(result.StandardOutputReference+".raw"),"raw output missing");
        Equal(item.Item2,Convert.ToHexString(File.ReadAllBytes(result.StandardOutputReference+".raw")).ToLowerInvariant());
    }
});
static void EfficiencyPresentation()=>WithProcessRunner((runner,root)=>
{
    var request=System.Text.Json.JsonSerializer.Serialize(new{executable="python",arguments=new[]{"-c","print('=== 2 passed, 1 failed in 0.12s ===')"}});
    var result=Run(runner,request);
    var compact=ToolModelPresentation.Format("run_process",result);
    if(Environment.GetEnvironmentVariable("ORFEN_EFFICIENCY_MEASURE_DIR") is {Length:>0} folder)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder,"before.txt"),result.Text,new System.Text.UTF8Encoding(false));
        File.WriteAllText(Path.Combine(folder,"after.txt"),compact,new System.Text.UTF8Encoding(false));
    }
    True(result.ExitCode==0&&result.TestSummary?.Status==TestRunStatus.Failed,"exit/test disagreement");
    True(compact.Contains("EXIT_CODE: 0")&&compact.Contains("contradicts failed tests")&&!compact.Contains("STDOUT_FILE"),"diagnostic fields leaked");
    Console.WriteLine($"MEASURE process result: before={result.Text.Length} chars, after={compact.Length} chars; UTF8 bytes before={System.Text.Encoding.UTF8.GetByteCount(result.Text)}, after={System.Text.Encoding.UTF8.GetByteCount(compact)}; tokenizer unavailable");
});
static void EfficiencyHistory()
{
    var page=new LaboratoryToolResult("{\"items\":[\"src/a.cs\"],\"inspected\":100,\"excluded\":3,\"returned\":1,\"has_more\":true,\"next_offset\":1}",".");
    var compact=ToolModelPresentation.Format("list_files",page);
    True(compact.Contains("src/a.cs")&&compact.Contains("next_offset")&&!compact.Contains("inspected")&&!compact.Contains("excluded"),"page diagnostics not removed");
    var history=new[]{new ChatMessage("user","task"),new ChatMessage("activity","progress"){AgentIteration=1},new ChatMessage("assistant","done")};
    var result=InstructionComposer.FullDevelopmentHistory(history,true,"same","same");
    True(result.Count==3&&!result.Any(m=>m.role=="activity")&&result[0].content.Split("same").Length==2,"history or instruction duplication");
}

static void NavigationPresentationChecks()
{
    WithLaboratory((root,history)=>
    {
        Directory.CreateDirectory(root);
        var workspace=new LaboratoryWorkspace(root,history);
        JsonElement Args(object value)=>System.Text.Json.JsonSerializer.SerializeToElement(value);
        void Check(bool condition,string message){if(!condition)throw new Exception(message);}
        var empty=workspace.Execute("list_files",Args(new {path="."}));
        var emptyView=System.Text.Json.Nodes.JsonNode.Parse(ToolModelPresentation.Format("list_files",empty))!;
        Check(emptyView["base_directory"]!.GetValue<string>()=="." && emptyView["workspace_root"]==null,"empty root");
        Directory.CreateDirectory(Path.Combine(root,"empty"));
        var emptyFolder=workspace.Execute("list_files",Args(new {path="empty"}));
        var emptyFolderView=System.Text.Json.Nodes.JsonNode.Parse(ToolModelPresentation.Format("list_files",emptyFolder))!;
        Check(emptyFolderView["items"]!.AsArray().Count==0,"empty directory");
        var nested=Path.Combine(root,"Папка с пробелами");Directory.CreateDirectory(nested);
        File.WriteAllText(Path.Combine(nested,"файл.txt"),"alpha " + root + "\\literal\\path");
        File.WriteAllText(Path.Combine(nested,"second.txt"),"alpha second "+root);
        foreach(var name in new[]{"list_files","find_files","search_text"})
        {
            object args=name=="list_files"?(object)new {path="Папка с пробелами",limit=1}:name=="find_files"?new {path="Папка с пробелами",pattern="*.txt",limit=1}:new {path="Папка с пробелами",query="alpha",limit=1};
            var result=workspace.Execute(name,Args(args));
            Check(!result.IsError,name+" failed");
            var original=System.Text.Json.Nodes.JsonNode.Parse(result.Text)!;
            var view=System.Text.Json.Nodes.JsonNode.Parse(ToolModelPresentation.Format(name,result))!;
            Check(original["workspace_root"]!=null && view["workspace_root"]==null,"root disclosure");
            Check(view["base_directory"]!.GetValue<string>()=="Папка с пробелами","base directory");
            foreach(var key in new[]{"items","offset","has_more","next_offset","scan_limited","path_basis"})
                Check(System.Text.Json.Nodes.JsonNode.DeepEquals(original[key],view[key]),name+" changed "+key);
            Check(view["has_more"]!.GetValue<bool>() && view["next_offset"]!.GetValue<int>()==1,"pagination");
            if(name=="search_text")Check(view["items"]![0]!.GetValue<string>().Contains(root),"matched text was modified");
        }
        var outside=Path.GetFullPath(Path.Combine(root,"..","outside.txt"));
        var outsidePage=System.Text.Json.JsonSerializer.Serialize(new {workspace_root=root,base_directory=Path.GetDirectoryName(outside),path_basis="workspace_root",items=new[]{Path.GetRelativePath(root,outside)},offset=0,has_more=false,scan_limited=false});
        var outsideView=System.Text.Json.Nodes.JsonNode.Parse(ToolModelPresentation.Format("find_files",new LaboratoryToolResult(outsidePage,".")))!;
        Check(outsideView["items"]![0]!.GetValue<string>()==outside && Path.IsPathFullyQualified(outsideView["base_directory"]!.GetValue<string>()),"outside path");
        var error=new LaboratoryToolResult("ERROR: access denied",".",IsError:true);
        Check(ToolModelPresentation.Format("search_text",error)==error.Text,"error changed");
    });
    Console.WriteLine("Navigation presentation checks passed.");
}


static void OperationStateChecks()
{
    WithLaboratory((root,history)=>
    {
        var workspace=new LaboratoryWorkspace(root,history);
        void Check(bool value,string label){if(!value)throw new Exception(label);}
        LaboratoryToolResult Call(string name,object args)=>workspace.Execute(name,JsonSerializer.SerializeToElement(args));
        void Verify(string name,LaboratoryToolResult result,bool? changed,bool error,string detail)
        {
            string view=ToolModelPresentation.Format(name,result,root);
            Check(result.StateChanged==changed&&result.IsError==error&&view.Contains(detail),name+" state or detail");
            if(error&&changed is null)Check(view.Contains("STATE_CHANGED: unknown"),"unknown state missing");
            if(error&&changed==false)Check(view.Contains("STATE_CHANGED: false")||view.Contains("file unchanged"),"unchanged state missing");
            workspace.RecordOperation(new LaboratoryOperation{Actor="Orfen",Tool=name,Status=result.Status??result.Outcome.ToString(),
                Outcome=result.Outcome.ToString(),StateChanged=result.StateChanged,Result=result.Text,IsError=result.IsError,ExitCode=result.ExitCode});
            Check(workspace.Operations.Last().StateChanged==changed,"log state");
            Console.WriteLine($"{name}: outcome={result.Outcome}, changed={changed?.ToString()??"unknown"}, error={error}");
        }
        Verify("write_file",Call("write_file",new{path="a.txt",content="alpha\nrepeat\nrepeat\n"}),true,false,"OK: file created");
        var overwrite=Call("write_file",new{path="a.txt",content="different"});
        Verify("write_file",overwrite,false,true,"use replace_text or replace_file");
        Check(overwrite.Outcome==LaboratoryToolOutcome.AlreadyExists,"overwrite status");
        Verify("replace_text",Call("replace_text",new{path="a.txt",old_text="missing",new_text="x"}),false,true,"count=0");
        var multiple=Call("replace_text",new{path="a.txt",old_text="repeat",new_text="x"});
        Verify("replace_text",multiple,false,true,"Match lines: 2, 3");
        var range=Call("replace_text",new{path="a.txt",start_line=1,end_line=1,expected_text="wrong",new_text="x"});
        Verify("replace_text",range,false,true,"Actual range:\nalpha");
        Verify("replace_file",Call("replace_file",new{path="a.txt",content="alpha\nrepeat\nrepeat\n"}),false,false,"no changes made");
        Verify("replace_text",Call("replace_text",new{path="a.txt",old_text="alpha",new_text="beta"}),true,false,"OK: one fragment replaced");
        var runner=new LaboratoryProcessRunner(root);
        var denied=runner.RunAsync(JsonSerializer.SerializeToElement(new{executable="python",arguments=new[]{"-c","print('never')"}}),
            (_,_)=>Task.FromResult(false),CancellationToken.None).GetAwaiter().GetResult();
        Verify("run_process",denied,false,true,"EXECUTION_DENIED");
        var process=runner.RunAsync(JsonSerializer.SerializeToElement(new{executable="python",arguments=new[]{"-c",
            "from pathlib import Path; Path('changed.txt').write_text('changed'); raise SystemExit(7)"}}),
            null,CancellationToken.None,true).GetAwaiter().GetResult();
        Check(File.Exists(Path.Combine(root,"changed.txt"))&&process.ExitCode==7,"synthetic process did not change file");
        Verify("run_process",process,null,true,"EXIT_CODE: 7");
        var confirmed=process with{StateChanged=true};
        Verify("run_process",confirmed,true,true,"STATE_CHANGED: true");
        var taskObserver=new LaboratoryTaskObserver();taskObserver.Observe(confirmed);
        var evidence=new AgentEvidenceObserver();evidence.Observe(Guid.NewGuid(),"run_process",confirmed);
        Check(taskObserver.ConfirmedChanges==1&&evidence.Facts.Any(f=>f.Type=="state_change"),"failed operation with confirmed change");
        Check(File.ReadAllText(Path.Combine(root,"a.txt")).StartsWith("beta"),"file content");
        runner.StopAll();
    });
    Console.WriteLine("Operation state checks passed.");
}

static void ProcessDiagnosticChecks()
{
    string root=Path.GetFullPath(Path.Combine(Path.GetTempPath(),"Orfen workspace"));
    string exe=Path.Combine(Path.GetPathRoot(root)!,"external","python.exe");
    void Check(bool value,string label){if(!value)throw new Exception(label);}
    LaboratoryToolResult Make(string status,int? code,string stdout,string stderr,string? prefix=null)
    {
        string raw=(prefix is null?"":prefix+"\r\n")+"COMMAND: python test\r\nRESOLVED_EXECUTABLE: "+exe+
            "\r\nWORKING_DIRECTORY: "+root+"\r\nSTATUS: "+status+"\r\nEXIT_CODE: "+(code?.ToString()??"not available")+
            "\r\nDURATION_MS: 1012\r\nSTDOUT:\r\n"+stdout+"\r\nSTDERR:\r\n"+stderr;
        return new(raw,"python test",IsError:status!="Succeeded",Status:status)
        {ResolvedPath=exe,WorkingDirectory=root,ExitCode=code,StandardOutput=stdout,StandardError=stderr,ExecutionDurationMilliseconds=1012};
    }
    string View(LaboratoryToolResult result)
    {
        string text=ToolModelPresentation.Format("run_process",result,root);
        return ToolModelPresentation.AddProcessDiagnostic(text,new(text,text.Length,false),result);
    }
    string trace="Traceback (most recent call last):\n  File \"test.py\", line 2\nValueError: bad input\n";
    var failed=Make("Failed",1,"",trace);
    string view=View(failed);
    Check(view.Contains(trace)&&!view.Contains("[Process diagnostic:")&&!view.Contains("\nERROR: Failed"),"traceback duplicates");
    Check(view.Contains("STATUS: Failed")&&view.Contains("EXIT_CODE: 1"),"failure status");
    string noStderr=View(Make("Failed",7,"",""));
    Check(noStderr.Contains("STATUS: Failed")&&noStderr.Contains("EXIT_CODE: 7"),"exit without stderr");
    var launch=Make("NotFound",null,"","","LAUNCH_ERROR: Win32Exception: missing executable");
    Check(View(launch).Contains("LAUNCH_ERROR: Win32Exception: missing executable"),"launch cause");
    string timeout=View(Make("TimedOut",null,"","","TIMEOUT: процесс остановлен через 1 с."));
    Check(timeout.Contains("STATUS: TimedOut")&&timeout.Contains("TIMEOUT_SECONDS: 1")&&
        timeout.Contains("DURATION_MS: 1012")&&timeout.Contains("PROCESS_STATE: stopped")&&!timeout.Contains("TIMEOUT:"),"timeout");
    string full=ToolModelPresentation.Format("run_process",failed,root);
    int cut=full.IndexOf("STDERR:\n",StringComparison.Ordinal)+"STDERR:\n".Length+8;
    var partial=new ToolResultDelivery.Delivery("[Неполный результат]\n"+full[..cut],full.Length,true);
    string partialView=ToolModelPresentation.AddProcessDiagnostic(full,partial,failed);
    Check(partialView.Contains("[Process diagnostic: ValueError: bad input]"),"partial stderr evidence");
    string warning="Warning: deprecated option\n";
    string success=View(Make("Succeeded",0,"ok\n",warning));
    Check(success.Contains(warning)&&success.Contains("ok\n"),"warning");
    string contradictory=View(Make("Succeeded",0,"","ValueError: bad input\n"));
    Check(contradictory.Contains("Process returned 0 but stderr reports an error")&&contradictory.Contains("ValueError"),"additional diagnostic");
    Console.WriteLine("Process diagnostic checks passed.");
    Console.WriteLine("Traceback: diagnostic + STDERR + ERROR: Failed -> STDERR (unchanged traceback), STATUS, EXIT_CODE.");
    Console.WriteLine("Timeout: TIMEOUT prefix -> STATUS, TIMEOUT_SECONDS, DURATION_MS, PROCESS_STATE.");
    Console.WriteLine("Partial STDERR: diagnostic retained. Launch cause and warnings retained.");
}

static void ProcessPresentationChecks()
{
    string root=Path.GetFullPath(Path.Combine(Path.GetTempPath(),"Orfen workspace"));
    string cwd=Path.Combine(root,"папка"), exe=Path.Combine(Path.GetPathRoot(root)!,"external","python.exe");
    string stdout="STDOUT:\nCWD: "+root+"\n", stderr="Traceback:\nValueError: "+root+"\n";
    string raw="TIMEOUT: stopped\r\nCOMMAND: python test\r\nRESOLVED_EXECUTABLE: "+exe+
        "\r\nWORKING_DIRECTORY: "+cwd+"\r\nSTATUS: TimedOut\r\nSTDOUT:\r\n"+stdout+"\r\nSTDERR:\r\n"+stderr;
    var result=new LaboratoryToolResult(raw,"python test",IsError:true,Status:"TimedOut")
        {ResolvedPath=exe,WorkingDirectory=cwd,StandardOutput=stdout,StandardError=stderr};
    void Check(bool value,string label){if(!value)throw new Exception(label);}
    string view=ToolModelPresentation.Format("run_process",result,root);
    Check(view.Contains("TIMEOUT: stopped")&&view.Contains("STATUS: TimedOut")&&view.Contains("CWD: папка"),"timeout or cwd");
    Check(view.Contains("EXECUTABLE: "+exe)&&view.Contains(stdout)&&view.Contains(stderr),"external path or streams");
    Check(result.Text==raw,"raw changed");
    Check(ToolModelPresentation.Format("run_process",result with{WorkingDirectory=root},root).Contains("CWD: ."),"root");
    Check(ToolModelPresentation.Format("run_process",result with{WorkingDirectory=Path.GetDirectoryName(root)},root)
        .Contains("CWD: "+Path.GetDirectoryName(root)),"external cwd");
    string python="PROJECT: "+root+"\nENVIRONMENT: "+Path.Combine(root,".venv")+
        "\nINTERPRETER: "+Path.Combine(root,".venv","Scripts","python.exe")+"\n"+raw;
    string pyView=ToolModelPresentation.Format("python_environment",result with{Text=python,WorkingDirectory=root},root);
    Check(pyView.Contains("ENVIRONMENT: .venv")&&pyView.Contains("INTERPRETER: .venv")&&!pyView.Contains("PROJECT:"),"python metadata");
    string discovery="ENV_FOUND: "+Path.Combine(root,".venv")+"; declared_version=3.12; interpreter="+
        Path.Combine(root,".venv","Scripts","python.exe")+"; interpreter_exists=True\n"+python;
    Check(ToolModelPresentation.Format("python_environment",result with{Text=discovery,WorkingDirectory=root},root)
        .Contains("ENV_FOUND: .venv; declared_version=3.12; interpreter="),"discovery");
    string help=ToolModelPresentation.Format("tool_help",result with{Text="HELP_FOR: python\n"+raw},root);
    Check(help.Contains("HELP_FOR: python")&&help.Contains(stderr),"help");
    foreach(string tool in new[]{"process_status","process_output","process_stdin","stop_process","run_process"})
    {
        var compact=new LaboratoryToolResult("PID: 123\nSTATUS: Exited\nEXIT_CODE: 7","123");
        Check(ToolModelPresentation.Format(tool,compact,root)==compact.Text,tool);
    }
    var denied=new LaboratoryToolResult("EXECUTION_DENIED: user declined","python",IsError:true);
    Check(ToolModelPresentation.Format("run_process",denied,root).EndsWith(denied.Text),"denial");
    Console.WriteLine("Process presentation checks passed.");
}

static void ProcessPresentationReplay(string path)
{
    var names=new HashSet<string>{"run_process","process_status","process_output","process_stdin","stop_process","tool_help","python_environment"};
    int totalBefore=0,totalAfter=0,count=0;
    foreach(var line in File.ReadLines(path))
    {
        using var doc=JsonDocument.Parse(line);var row=doc.RootElement;
        if(row.GetProperty("kind").GetString()!="tool-result")continue;
        var data=row.GetProperty("data");string name=data.GetProperty("Name").GetString()!;
        if(!names.Contains(name))continue;
        var result=JsonSerializer.Deserialize<LaboratoryToolResult>(data.GetProperty("result").GetRawText())!;
        string? cwd=result.WorkingDirectory,root=null;
        if(cwd is not null)
        {
            string marker=Path.DirectorySeparatorChar+"Projects"+Path.DirectorySeparatorChar+"Default";
            int i=cwd.IndexOf(marker,StringComparison.OrdinalIgnoreCase);
            if(i>=0)root=cwd[..(i+marker.Length)];
        }
        // Reproduce the previous model formatter for the same recorded result.
        string before=result.Text;
        if(name=="python_environment")
        {
            var oldLines=before.Split('\n');int output=Array.FindIndex(oldLines,l=>l.TrimEnd('\r')=="STDOUT:");
            if(output>=0)before=string.Join("\n",oldLines.Take(output).Where(l=>!l.StartsWith("STDOUT_FILE:",StringComparison.Ordinal)&&!l.StartsWith("STDERR_FILE:",StringComparison.Ordinal)&&!l.StartsWith("COMMAND:",StringComparison.Ordinal)&&!l.StartsWith("DURATION_MS:",StringComparison.Ordinal)).Concat(oldLines.Skip(output)));
        }
        else if(name=="run_process"&&(result.StandardOutput!=null||result.StandardError!=null))
        {
            var lines=new List<string>{"STATUS: "+(result.Status??result.Outcome.ToString())};
            if(result.StateChanged is { } changed)lines.Add("STATE_CHANGED: "+changed.ToString().ToLowerInvariant());
            if(result.ResolvedPath is { } exe)lines.Add("EXECUTABLE: "+exe);
            if(result.WorkingDirectory is { } dir)lines.Add("CWD: "+dir);
            if(result.ExitCode is { } code)lines.Add("EXIT_CODE: "+code);
            if(result.TestSummary is { Status: not TestRunStatus.Unknown } tests)
                lines.Add($"TESTS: {tests.Status}; total={tests.Total}; passed={tests.Passed}; failed={tests.Failed}"+(result.ExitCode==0&&tests.Status==TestRunStatus.Failed?"; WARNING: exit code 0 contradicts failed tests":""));
            if(!string.IsNullOrEmpty(result.StandardOutput))lines.Add("STDOUT:\n"+result.StandardOutput);
            if(!string.IsNullOrEmpty(result.StandardError))lines.Add("STDERR:\n"+result.StandardError);
            if(result.IsError)lines.Add("ERROR: "+result.Status);
            before=string.Join("\n",lines);
        }
        string after=ToolModelPresentation.Format(name,result,root);
        int b=Encoding.UTF8.GetByteCount(before),a=Encoding.UTF8.GetByteCount(after);
        totalBefore+=b;totalAfter+=a;count++;
        Console.WriteLine($"{name}: UTF8 {b} -> {a}");
    }
    Console.WriteLine($"Total {count}: UTF8 {totalBefore} -> {totalAfter}");
}

static void FilePresentationChecks()
{
    WithLaboratory((root,history)=>
    {
        var ws=new LaboratoryWorkspace(root,history);
        LaboratoryToolResult Call(string name,object args)=>ws.Execute(name,JsonSerializer.SerializeToElement(args));
        string View(string name,LaboratoryToolResult result)=>ToolModelPresentation.Format(name,result,root);
        void Check(bool value,string label){if(!value)throw new Exception(label);}
        string folder="Папка с пробелами", file=folder+"/заметки.txt";
        var dir=Call("create_directory",new{path=folder});
        Check(View("create_directory",dir).EndsWith("PATH: "+folder),"directory path");
        var write=Call("write_file",new{path=file,content="alpha "+root});
        Check(View("write_file",write).EndsWith("PATH: "+Path.Combine(folder,"заметки.txt")) && write.Text.Contains(root),"write path or raw result");
        var unchanged=Call("replace_file",new{path=file,content="alpha "+root});
        Check(View("replace_file",unchanged).Contains("no changes made"),"unchanged");
        var mismatch=Call("replace_text",new{path=file,start_line=1,end_line=1,expected_text="wrong",new_text=""});
        Check(View("replace_text",mismatch)==mismatch.Text && mismatch.Text.Contains("Actual range:") && mismatch.Text.Contains(root),"diagnostic content");
        var replace=Call("replace_text",new{path=file,old_text="alpha",new_text="beta"});
        Check(View("replace_text",replace).StartsWith("OK: one fragment replaced\nPATH: "),"replace");
        var copied=Call("copy_path",new{source_path=file,destination_path="copy.txt"});
        Check(View("copy_path",copied).Contains("SOURCE: "+Path.Combine(folder,"заметки.txt")+"\nDESTINATION: copy.txt"),"copy paths");
        var moved=Call("move_path",new{source_path="copy.txt",destination_path="moved.txt"});
        Check(View("move_path",moved).EndsWith("SOURCE: copy.txt\nDESTINATION: moved.txt"),"move paths");
        var deleted=Call("delete_file",new{path="moved.txt"});
        Check(View("delete_file",deleted).EndsWith("PATH: moved.txt"),"delete file");
        var removed=Call("delete_directory",new{path=folder});
        Check(View("delete_directory",removed).EndsWith("PATH: "+folder),"delete directory");
        string outside=Path.GetFullPath(Path.Combine(root,"..","external.txt"));
        var external=new LaboratoryToolResult("OK: file created\nPATH: "+outside,"external"){ResolvedPath=outside};
        Check(View("write_file",external).EndsWith("PATH: "+outside),"external absolute");
        var content=new LaboratoryToolResult("ERROR: Actual range:\nPATH: "+root,".",IsError:true){ResolvedPath=root};
        Check(View("replace_text",content).EndsWith(content.Text),"error content");
    });
    Console.WriteLine("File presentation checks passed.");
}

static void FilePresentationReplay(string path)
{
    var names=new HashSet<string>{"write_file","replace_text","replace_file","create_directory","delete_file","delete_directory","copy_path","move_path"};
    int totalBefore=0,totalAfter=0,count=0;
    foreach(var line in File.ReadLines(path))
    {
        using var doc=JsonDocument.Parse(line);
        var row=doc.RootElement;
        if(row.GetProperty("kind").GetString()!="tool-result")continue;
        var data=row.GetProperty("data"); string name=data.GetProperty("Name").GetString()!;
        if(!names.Contains(name))continue;
        var raw=data.GetProperty("result");string text=raw.GetProperty("Text").GetString()!;
        string target=raw.TryGetProperty("Target",out var t)?t.GetString()??".":".";
        string? resolved=raw.TryGetProperty("ResolvedPath",out var r)&&r.ValueKind==JsonValueKind.String?r.GetString():null;
        bool error=raw.TryGetProperty("IsError",out var e)&&e.ValueKind==JsonValueKind.True;
        string root=Path.GetDirectoryName(Path.GetFullPath(path))!;
        // Historical suffixes identify the workspace via the recorded target.
        if(resolved is not null && Path.IsPathFullyQualified(resolved) && !Path.IsPathRooted(target))
        {
            string[] parts=target.Replace('\\','/').Split('/',StringSplitOptions.RemoveEmptyEntries);
            root=resolved;
            foreach(var part in parts)if(part!=".")root=Path.GetDirectoryName(root)??root;
        }
        var result=new LaboratoryToolResult(text,target,IsError:error){ResolvedPath=resolved};
        string view=ToolModelPresentation.Format(name,result,root);
        int before=Encoding.UTF8.GetByteCount(text),after=Encoding.UTF8.GetByteCount(view);
        totalBefore+=before;totalAfter+=after;count++;
        Console.WriteLine($"{name}: UTF8 {before} -> {after}");
    }
    Console.WriteLine($"Total {count}: UTF8 {totalBefore} -> {totalAfter}");
}

static void NavigationReplay(string path)
{
    foreach(var line in File.ReadLines(path))
    {
        using var doc=JsonDocument.Parse(line);
        var row=doc.RootElement;
        if(row.GetProperty("kind").GetString()!="tool-result")continue;
        var data=row.GetProperty("data");
        string name=data.GetProperty("Name").GetString()!;
        if(name is not ("list_files" or "find_files" or "search_text"))continue;
        string raw=data.GetProperty("result").GetProperty("Text").GetString()!;
        var old=System.Text.Json.Nodes.JsonNode.Parse(raw);
        if(old is not System.Text.Json.Nodes.JsonObject page || page["workspace_root"] is null)continue;
        string root=page["workspace_root"]!.GetValue<string>();
        page.Remove("inspected");page.Remove("excluded");page.Remove("returned");
        if(page["note"] is null)page.Remove("note");
        if(page["next_offset"] is null)page.Remove("next_offset");
        string before=page.ToJsonString(ToolResultDelivery.TextJson);
        string after=ToolModelPresentation.Format(name,new LaboratoryToolResult(raw,"."));
        string Redact(string value)=>value.Replace(root.Replace("\\","\\\\"),"<workspace>").Replace(root,"<workspace>");
        Console.WriteLine($"{name}: chars {before.Length} -> {after.Length}; UTF8 {Encoding.UTF8.GetByteCount(before)} -> {Encoding.UTF8.GetByteCount(after)}");
        Console.WriteLine("BEFORE "+Redact(before));
        Console.WriteLine("AFTER  "+Redact(after));
    }
}
