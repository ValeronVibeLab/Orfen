using System.Net;
using System.Text;
using System.Text.Json;
using Orfen;

if(Environment.GetEnvironmentVariable("ORFEN_CONTEXT_REAL_TEST")=="1")
{
    await ContextPolicyRealCheck.Run();
    return;
}

if(Environment.GetEnvironmentVariable("ORFEN_DIALOGUE_RESUME_ROOT") is { } resumeRoot)
{
    await DialogueRealCheck.Resume(resumeRoot);
    return;
}

if(Environment.GetEnvironmentVariable("ORFEN_DIALOGUE_REAL_TEST")=="1")
{
    await DialogueRealCheck.Run();
    return;
}

static void Check(bool condition,string message){if(!condition)throw new Exception(message);}
if(args.Length==1&&args[0] is "--verify-model-profile-saved" or "--verify-model-profile-default")
{
    var path=Environment.GetEnvironmentVariable("ORFEN_FACTORY_TEST_MODEL_PATH")??throw new Exception("Isolated model path missing.");
    var profile=ModelProfileStore.Load().Get(path);
    bool factory=args[0]=="--verify-model-profile-default";
    Check(factory?profile.AutomaticContext&&profile.ContextSize==32768&&profile.Temperature==0.7&&profile.MemoryPolicy==new ContextMemoryPolicy()&&profile.ThinkingEnabled==false:
        !profile.AutomaticContext&&profile.ContextSize==8192&&profile.Temperature==0.25&&profile.MemoryPolicy.MaximumGiB==24&&profile.ThinkingEnabled==true,
        "Model profile did not survive fresh-process verification.");
    Console.WriteLine(factory?"PASS factory profile after process restart":"PASS saved model settings after process restart");
    return;
}
var factoryPreferences=new AppPreferences();
Check(factoryPreferences.ModelSource==ModelSourceKind.Both&&factoryPreferences.ModelOrder.SequenceEqual(new[]{ModelSourceKind.OpenAiApi,ModelSourceKind.LocalGguf}),"Factory model routing did not match the active instance.");
var factoryJson=JsonSerializer.Serialize(factoryPreferences);
Check(string.IsNullOrEmpty(factoryPreferences.OpenAiModelId)&&factoryPreferences.LastModelPath==null&&
    factoryPreferences.LocalModelHistory.Count==0&&factoryPreferences.DevelopmentWorkspacePath==null&&
    !factoryJson.Contains("C:\\Users",StringComparison.OrdinalIgnoreCase)&&!factoryJson.Contains("sk-",StringComparison.OrdinalIgnoreCase)&&
    !factoryJson.Contains("OPENAI_API_KEY",StringComparison.OrdinalIgnoreCase),"Factory settings contain a personal path or credential.");
Check(factoryPreferences.ApiWorkingContextLimit==65536&&factoryPreferences.GgufWorkingContextLimit==32768&&
    factoryPreferences.HistoryEnabled&&!factoryPreferences.LocalFullHistory&&factoryPreferences.HistoryTokenLimit==8192,
    "Factory context and history settings did not match the active instance.");
Check(!factoryPreferences.CleanMode&&factoryPreferences.StartupContextInspector&&factoryPreferences.Language=="ru"&&
    factoryPreferences.AgentExecution==new AgentExecutionOptions(0,0,30)&&
    factoryPreferences.AgentModules.MemoryRead&&factoryPreferences.AgentModules.MemoryWrite==MemoryWriteMode.Automatic&&
    factoryPreferences.AgentModules.CommentActions&&!factoryPreferences.AgentModules.InitialAnalysis&&
    !factoryPreferences.AgentModules.PeriodicAnalysis&&factoryPreferences.AgentModules.AnalysisInterval==10&&
    factoryPreferences.AgentModules.TaskObservation&&!factoryPreferences.AgentModules.ToolRecovery&&factoryPreferences.AgentModules.EvidenceObservation&&
    factoryPreferences.ResponseProcessing.RemoveMarkdown&&!factoryPreferences.ResponseProcessing.RemoveEmoji,
    "Factory general and agent settings did not match the active instance.");
Check(!factoryPreferences.LaboratoryToolsEnabled&&!factoryPreferences.LaboratoryFullAccessEnabled&&factoryPreferences.LaboratoryRestrictToWorkspace,
    "Factory laboratory access settings did not match the active instance.");
Check(EditableInstructions.Factory("laboratory")=="Use tools to modify files and verify their actual results, errors, and exit codes."&&
    EditableInstructions.Factory("agent_work")=="Execute the user's task step by step. Perform the next action using a tool or provide a final answer based on verified results."&&
    EditableInstructions.Factory("initial_analysis")=="Review the previous memory revision and the results of the current work cycle."&&
    EditableInstructions.Factory("periodic_analysis")=="Review the previous memory revision and the results of the current work cycle."&&
    EditableInstructions.Factory("tool_recovery")=="The previous tool call was interrupted. Reconstruct the complete, valid tool call or provide a complete final answer."&&
    EditableInstructions.Factory("handoff")==ContextInstructionSources.Handoff&&
    ContextInstructionSources.Handoff.Contains("original user request defines the task requirements",StringComparison.Ordinal)&&
    ContextInstructionSources.Handoff.Contains("independent check",StringComparison.Ordinal),"Factory instruction templates did not match the active instance.");
var customHandoff=new Dictionary<string,string>{{"handoff","Owner template."}};
var emptyHandoff=new Dictionary<string,string>{{"handoff",""}};
Check(EditableInstructions.Resolve(customHandoff,"handoff",ContextInstructionSources.Handoff)=="Owner template."&&
      EditableInstructions.Resolve(emptyHandoff,"handoff",ContextInstructionSources.Handoff)==""&&
      EditableInstructions.Resolve(new Dictionary<string,string>(),"handoff",ContextInstructionSources.Handoff)==ContextInstructionSources.Handoff,
    "Handoff factory, custom text, or explicit empty override semantics changed.");
Check(EditableInstructions.Factory("comment_actions")=="Briefly comment on your actions in the language of the user's task.",
    "Factory action-comment instruction changed unexpectedly.");
Check(EditableInstructions.Factory("hybrid")==ChatAttribution.DefaultHybridText,"Factory hybrid instruction changed unexpectedly.");
var legacyProfileWithoutThinking=JsonSerializer.Deserialize<ModelProfile>("{\"ProfileVersion\":2}")!;
Check(legacyProfileWithoutThinking.ThinkingEnabled==null,"Existing profile without ThinkingEnabled must retain template-default behavior.");
var legacyProfilePath=Path.Combine(Path.GetTempPath(),"orfen-legacy-thinking.gguf");
var legacyStore=new ModelProfileStore();
legacyStore.Profiles[Path.GetFullPath(legacyProfilePath).Trim().ToUpperInvariant()]=legacyProfileWithoutThinking;
Check(legacyStore.Get(legacyProfilePath).ThinkingEnabled==null,"A stored legacy profile without ThinkingEnabled must not inherit the new factory override.");
var modelDefaults=ModelProfile.FactoryDefaults();
Check(modelDefaults.AutomaticContext&&modelDefaults.ContextSize==32768&&modelDefaults.Temperature==0.7&&modelDefaults.TopP==0.95&&
    modelDefaults.TopK==40&&modelDefaults.MinP==0.05&&modelDefaults.RepeatPenalty==1&&modelDefaults.FrequencyPenalty==0&&
    modelDefaults.PresencePenalty==0&&modelDefaults.Seed==-1&&modelDefaults.MaxTokens==0&&modelDefaults.Threads==0&&
    modelDefaults.PromptThreads==0&&modelDefaults.BatchSize==2048&&modelDefaults.MicroBatchSize==512&&modelDefaults.LoadMode=="auto"&&
    modelDefaults.ThinkingEnabled==false&&modelDefaults.StopSequences.Count==0,
    "Model factory settings no longer match the selected local model profile.");
Check(new ModelProfile().ThinkingEnabled==null&&new ModelProfileStore().Get(Path.Combine(Path.GetTempPath(),"orfen-default-thinking.gguf")).ThinkingEnabled==false,
    "A new local model must use Thinking OFF without changing the constructor/deserialization default for existing profiles.");
var resetTestModel=Path.Combine(Path.GetTempPath(),"orfen-factory-reset-test.gguf");
var profileStore=ModelProfileStore.Load();
profileStore.Set(resetTestModel,new ModelProfile{AutomaticContext=false,ContextSize=8192,Temperature=0.25,ThinkingEnabled=true,MemoryPolicy=new(){MaximumGiB=24,ReserveGiB=8,SafetyPercent=12,AdditionalGiB=2}});
var persistedProfile=ModelProfileStore.Load().Get(resetTestModel);
Check(!persistedProfile.AutomaticContext&&persistedProfile.ContextSize==8192&&persistedProfile.Temperature==0.25&&persistedProfile.ThinkingEnabled==true&&persistedProfile.MemoryPolicy.MaximumGiB==24,
    "Model settings did not survive reloading the isolated profile.");
var previousTestModelPath=Environment.GetEnvironmentVariable("ORFEN_FACTORY_TEST_MODEL_PATH");
Environment.SetEnvironmentVariable("ORFEN_FACTORY_TEST_MODEL_PATH",resetTestModel);
void VerifyModelProfileRestart(string phase)
{
    var restart=new System.Diagnostics.ProcessStartInfo("dotnet"){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};
    restart.ArgumentList.Add(System.Reflection.Assembly.GetExecutingAssembly().Location);restart.ArgumentList.Add(phase);
    using var process=System.Diagnostics.Process.Start(restart)??throw new Exception("Could not start isolated profile restart check.");
    var output=process.StandardOutput.ReadToEnd();var error=process.StandardError.ReadToEnd();process.WaitForExit();
    Check(process.ExitCode==0,"Isolated profile restart failed: "+error);Console.Write(output);
}
try{VerifyModelProfileRestart("--verify-model-profile-saved");}
finally{Environment.SetEnvironmentVariable("ORFEN_FACTORY_TEST_MODEL_PATH",previousTestModelPath);}
profileStore.Reset(resetTestModel);
var resetProfile=ModelProfileStore.Load().Get(resetTestModel);
Check(resetProfile.AutomaticContext&&resetProfile.ContextSize==modelDefaults.ContextSize&&resetProfile.MemoryPolicy==modelDefaults.MemoryPolicy&&
    resetProfile.Temperature==modelDefaults.Temperature&&resetProfile.BatchSize==modelDefaults.BatchSize&&resetProfile.LoadMode==modelDefaults.LoadMode&&resetProfile.ThinkingEnabled==false,
    "Reset did not persist the complete factory model profile.");
previousTestModelPath=Environment.GetEnvironmentVariable("ORFEN_FACTORY_TEST_MODEL_PATH");
Environment.SetEnvironmentVariable("ORFEN_FACTORY_TEST_MODEL_PATH",resetTestModel);
try{VerifyModelProfileRestart("--verify-model-profile-default");}
finally{Environment.SetEnvironmentVariable("ORFEN_FACTORY_TEST_MODEL_PATH",previousTestModelPath);}
Console.WriteLine("PASS active-instance factory settings and instruction templates");
var root=Path.Combine(Path.GetTempPath(),"Orfen-Baseline-Tests-"+Guid.NewGuid().ToString("N"));
var ws=Path.Combine(root,"workspace");Directory.CreateDirectory(ws);
await GgufPlanningChecks.Run(root);
EnvironmentTraversalChecks.Run(root);
ContextInspector.TestDirectory=Path.Combine(root,"dialogue-inspector");ContextInspector.Enabled=true;
var unavailable=ContextComponents.Read(new());
Check(!unavailable["hybrid"].Available&&!unavailable["task_state"].Available&&!unavailable["last_request"].Available,"missing component status");
var view=ContextComponents.Read(new(GlobalInstructions:"global",ChatInstructions:"chat",CurrentModel:"local",OtherModel:"remote",WorkspaceRoot:ws,RestrictToWorkspace:true,FullAccess:false,MemoryRead:true,MemoryWrite:true,AutomaticMemory:true,Plan:new ReflectivePlan{Modules=new MemoryModuleOptions()}));
Check(view["hybrid"].Text==ChatAttribution.HybridInstructions("local","remote"),"hybrid context component");
Check(view["agent_work"].Text==new ReflectivePlan{Modules=new MemoryModuleOptions()}.WorkPrompt(true,true,true),"work context component");
Check(view["initial_analysis"].Text==view["periodic_analysis"].Text&&view["tool_recovery"].Text==LaboratoryToolRecovery.Instruction,"analysis and recovery components");
var customized=new Dictionary<string,string>{{"hybrid",""},{"laboratory","Custom laboratory."},{"agent_work","Custom work."},{"initial_analysis","Initial."},{"periodic_analysis","Periodic."},{"comment_actions",""}};
var encodedPreferences=JsonSerializer.Serialize(new AppPreferences{InstructionTemplates=customized});
var restoredPreferences=JsonSerializer.Deserialize<AppPreferences>(encodedPreferences)!;
Check(restoredPreferences.InstructionTemplates["hybrid"]==""&&!restoredPreferences.InstructionTemplates.ContainsKey("handoff"),"template states not preserved");
var customHybrid=ChatAttribution.HybridInstructions("local","remote",customized);
Check(customHybrid.Contains("local")&&customHybrid.Contains("remote")&&customHybrid.Contains("[External participant")&&!customHybrid.Contains(EditableInstructions.Hybrid),"hybrid technical parts");
var customLab=ContextInstructionSources.Laboratory(ws,true,false,customized);
Check(customLab.Contains(ws)&&customLab.Contains("Custom laboratory.")&&customLab.Contains("Ограничение рабочей папкой ВКЛЮЧЕНО"),"laboratory technical parts");
var customPlan=new ReflectivePlan{Modules=new MemoryModuleOptions(),InstructionTemplates=customized};
Check(customPlan.WorkPrompt().StartsWith("Custom work.")&&customPlan.WorkPrompt().Contains("memory_read"),"work technical parts");
var adaptedHandoff=InstructionComposer.AdaptForTemplate(new object[]{
    new{role="system",content=ContextInstructionSources.Handoff+"\n"+ModelParticipantPromptContext.Create(new[]{
        new ModelExecutionTarget("openai-api",ModelSourceKind.OpenAiApi,"openai:gpt-6-test","openai:gpt-6-test","openai:gpt-6-test")},0).ToPromptText()},
    new{role="user",content="{\"kind\":\"prior_participant_actions\"}"}
},false);
var adaptedText=JsonSerializer.Serialize(adaptedHandoff);
Check(adaptedHandoff.Count==1&&adaptedText.Contains("original user request defines the task requirements",StringComparison.Ordinal)&&
      adaptedText.Contains("Orfen participant metadata",StringComparison.Ordinal)&&adaptedText.Contains("prior_participant_actions",StringComparison.Ordinal)&&
      !adaptedText.Contains("tool_calls",StringComparison.Ordinal),
    "A template without system-role support must preserve handoff metadata and data classification.");
Check(customPlan.AnalysisPrompt().StartsWith("Initial. ")&&customPlan.AnalysisPrompt("periodic_analysis").StartsWith("Periodic. ")&&customPlan.AnalysisPrompt().Contains("JSON"),"analysis phases and technical parts");
var expectedAnalysis="Review the previous memory revision and the results of the current work cycle. Верни полный JSON документ с включёнными разделами: project, tools, progress, completion_criteria. Каждый раздел, кроме next_action, представляет собой массив записей с устойчивыми id и непустыми description. Сохраняй действующие записи и исправляй их по подтверждённым результатам. Не включай отключённые разделы. Для progress используй status Pending, InProgress, Completed, Failed или Blocked, result и номер operation при наличии. Для completion_criteria используй status Pending, Verified или Blocked и reason для блокировки. Сохраняй стабильные id. Не утверждай неподтверждённое. Верни только JSON.";
Check(new ReflectivePlan{Modules=new MemoryModuleOptions()}.AnalysisPrompt()==expectedAnalysis&&new ReflectivePlan{Modules=new MemoryModuleOptions()}.AnalysisPrompt("periodic_analysis")==expectedAnalysis,"factory analysis changed");
foreach(bool restricted in new[]{false,true})foreach(bool full in new[]{false,true})
{
    var access=restricted?"Ограничение рабочей папкой ВКЛЮЧЕНО: файловые операции и cwd должны оставаться внутри workspace; разрешены команды python, py, dotnet, node и uv, а также относительный путь к .exe внутри workspace. Абсолютные пути файлов и cwd допустимы только внутри workspace; абсолютный путь к executable и внешние программы, включая cmd.exe и powershell.exe, блокируются. Reparse points всегда запрещены.":"Ограничение рабочей папкой ВЫКЛЮЧЕНО: файловые операции, cwd и программы могут указывать на доступные Windows пути за пределами workspace. Reparse points по-прежнему запрещены.";
    var before=$"# Лаборатория Orfen\nWorkspace root: {ws}. Относительные пути файлов считаются от workspace root. Use tools to modify files and verify their actual results, errors, and exit codes. {access} {(full?"Полный доступ включён: подтверждение запуска не требуется.":"Полный доступ выключен: запуск процессов требует подтверждения.")}";
    Check(ContextInstructionSources.Laboratory(ws,restricted,full)==before,"laboratory instruction changed during extraction");
    var beforeMessages=new object[]{new{role="system",content=before+"\n\nuser instructions\n\n"+new ReflectivePlan{Modules=new MemoryModuleOptions()}.WorkPrompt(true,true,true)+"\nBriefly comment on your actions in the language of the user's task."},new{role="user",content="test"}};
    var afterMessages=new object[]{new{role="system",content=ContextInstructionSources.Laboratory(ws,restricted,full)+"\n\nuser instructions\n\n"+new ReflectivePlan{Modules=new MemoryModuleOptions()}.WorkPrompt(true,true,true)+"\n"+ContextInstructionSources.CommentActions},new{role="user",content="test"}};
    Check(JsonSerializer.Serialize(beforeMessages)==JsonSerializer.Serialize(afterMessages),"request messages changed during extraction");
    await ContextWireEquivalenceChecks.Run((string)((dynamic)beforeMessages[0]).content,(string)((dynamic)afterMessages[0]).content,Check);
}
await DialogueHistoryChecks.Run(root,Check);
var lastRequest=ContextInspector.ReadLatestRequest();
Check(lastRequest.Available&&lastRequest.Text!.Contains("messages"),"last request snapshot");
ContextInspector.TestDirectory=Path.Combine(root,"inspector");ContextInspector.Enabled=true;
var definitions=LaboratoryAgent.Definitions().Concat(LaboratoryAgent.LegacyDefinitions())
    .Concat(new[]{AgentHistoryArchive.Definition(),TaskMemorySession.Definition()}).Concat(ReflectivePlan.MemoryTools()).ToArray();
var schemas=LaboratoryToolArgumentValidator.CreateSchemas(definitions,true);
Check(schemas.Count==29,"Registered tool count including two legacy aliases");
foreach(var name in new LaboratoryAgent(new HybridModelEngine(),new LaboratoryWorkspace(ws,Path.Combine(root,"ops"))).AvailableToolNames)
    Check(schemas.ContainsKey(name),"Missing schema "+name);
static JsonElement J(string s){using var d=JsonDocument.Parse(s);return d.RootElement.Clone();}
foreach(var (name,arguments,valid) in new (string,string,bool)[]{
    ("replace_text","""{"path":"a","new_text":"b"}""",false),
    ("replace_text","""{"path":"a","old_text":"x","new_text":"b"}""",true),
    ("replace_text","""{"path":"a","start_line":1,"end_line":2,"expected_text":"x","new_text":""}""",true),
    ("replace_text","""{"path":"a","old_text":"x","start_line":1,"new_text":"b"}""",false),
    ("replace_text","""{"path":"a","start_line":3,"end_line":2,"expected_text":"x","new_text":""}""",false),
    ("read_lines","""{}""",false),("read_lines","""{"result_id":"x","path":"a"}""",false),
    ("python_environment","""{"action":"install"}""",false),("python_environment","""{"action":"run","arguments":[]}""",false),
    ("python_environment","""{"action":"bad"}""",false),("run_process","""{"executable":2}""",false),
    ("list_files","""{"depth":0}""",false),("file_info","""{"path":"a","extra":1}""",false)
})Check((LaboratoryToolArgumentValidator.Validate(name,J(arguments),schemas)==null)==valid,"Validation "+name+" "+arguments);
foreach(var definition in definitions)
{
    var f=JsonSerializer.SerializeToElement(definition).GetProperty("function");
    string name=f.GetProperty("name").GetString()!;
    var schema=f.GetProperty("parameters");
    var sample=new Dictionary<string,object>();
    if(schema.TryGetProperty("required",out var required))
        foreach(var item in required.EnumerateArray())
        {
            string key=item.GetString()!;
            var prop=schema.GetProperty("properties").GetProperty(key);
            string? type=prop.GetProperty("type").GetString();
            sample[key]=prop.TryGetProperty("enum",out var choices)?choices[0].GetString()!:
                type=="integer"?1:type=="array"?new[]{"x"}:type=="boolean"?true:"x";
        }
    if(name=="replace_text"||name=="apply_patch")sample["old_text"]="x";
    if(name=="read_lines")sample["path"]="x";
    if(name=="history_search")sample["recent"]=true;
    if(name=="memory_write")sample["text"]="x";
    Check(LaboratoryToolArgumentValidator.Validate(name,JsonSerializer.SerializeToElement(sample),schemas)==null,"Valid sample rejected: "+name);
    sample["unknown_property"]=true;
    Check(LaboratoryToolArgumentValidator.Validate(name,JsonSerializer.SerializeToElement(sample),schemas)!=null,"Unknown property accepted: "+name);
}
Check(new LaboratoryAgent(new HybridModelEngine(),new LaboratoryWorkspace(ws,Path.Combine(root,"ops2"))).AvailableToolNames.Count==27,"Exposed tool count");
Console.WriteLine("PASS: 27 exposed tools, 2 legacy aliases; valid samples and invalid properties checked.");
using var handler=new BaselineScript();
using var http=new HttpClient(handler){BaseAddress=new Uri("http://localhost")};
var engine=new HybridModelEngine();engine.UseDiagnosticClient(http);
var agent=new LaboratoryAgent(engine,new LaboratoryWorkspace(ws,Path.Combine(root,"operations"))){ArchiveRoot=Path.Combine(root,"archive"),Modules=new(){MemoryWrite=MemoryWriteMode.Automatic,InitialAnalysis=true}};
var answer=await agent.RunAsync([new ChatMessage("user","Inspect workspace"),new ChatMessage("assistant","Earlier answer"),new ChatMessage("user","Clarification")],CancellationToken.None);
Check(answer=="Done"&&handler.Analysis==1&&handler.Work.Count==8,"Unexpected loop count");
var last=J(handler.Work[^1]).GetProperty("messages").EnumerateArray().ToArray();
Check(last.Any(m=>m.TryGetProperty("content",out var c)&&c.ValueKind==JsonValueKind.String&&c.GetString()!.Contains("Earlier answer")),"Assistant history lost");
Check(last.Count(m=>m.GetProperty("role").GetString()=="tool")==7,"Tool history lost");
Check(handler.Work.All(b=>!b.Contains("Диагностика Orfen: несколько одинаковых")),"Diagnostic feedback leaked");
Check(handler.Work[1].Contains("invalid arguments"),"Validation error not delivered");
var files=Directory.GetFiles(ContextInspector.DirectoryPath,"request.json",SearchOption.AllDirectories);
Check(files.Length==handler.Bodies.Count,"Inspector count");
foreach(var file in files)
{
    var body=J(File.ReadAllText(file)).GetProperty("data").GetProperty("utf8_body").GetString();
    Check(body!=null&&handler.Bodies.Contains(body),"Inspector body differs");
}
using var cancelled=new CancellationTokenSource();cancelled.Cancel();
try{await agent.RunAsync([new ChatMessage("user","cancel")],cancelled.Token);throw new Exception("Cancellation ignored");}
catch(OperationCanceledException){}
Console.WriteLine($"PASS: initial analysis, {handler.Work.Count} work requests, full history, rejection, repeat observation, cancellation, {files.Length} exact snapshots. {root}");

var defaults=new AgentModuleSettings();
Check(!defaults.InitialAnalysis&&!defaults.PeriodicAnalysis&&defaults.AnalysisInterval==10&&defaults.TaskObservation&&!defaults.ToolRecovery&&defaults.EvidenceObservation,"Module defaults");
Check(!defaults.ReviewDue(100),"Disabled review");
defaults.PeriodicAnalysis=true;
defaults.AnalysisInterval=5;
Check(!defaults.ReviewDue(4)&&defaults.ReviewDue(5),"Review interval");
Check(!LaboratoryToolRecovery.ShouldRetry(true,"length",0,true,true,false,1000),"Recovery repeated");
Check(!LaboratoryToolRecovery.ShouldRetry(true,"stop",0,true,false,false,1000),"Normal answer retried");
Check(!LaboratoryToolRecovery.ShouldRetry(true,"length",0,true,false,true,1000),"Cancellation retried");
Check(LaboratoryToolRecovery.ShouldRetry(true,"length",0,true,false,false,1000),"Recovery missing");
var observed=new AgentEvidenceObserver();var operation=Guid.NewGuid();
observed.Observe(operation,"run_process",new LaboratoryToolResult("failed",".",IsError:true){ExitCode=0,TestSummary=new(TestRunStatus.Failed)});
Check(observed.Facts.All(f=>f.OperationId==operation&&f.Source=="run_process"),"Fact provenance");
Check(observed.Facts.Any(f=>f.Contradictions.Length>0),"Exit zero contradiction");
foreach(bool fail in new[]{false,true})
{
    using var reviewHandler=new BaselineScript{FailReview=fail};
    using var reviewHttp=new HttpClient(reviewHandler){BaseAddress=new Uri("http://localhost")};
    var reviewEngine=new HybridModelEngine();reviewEngine.UseDiagnosticClient(reviewHttp);
    var reviewAgent=new LaboratoryAgent(reviewEngine,new LaboratoryWorkspace(ws,Path.Combine(root,"review-ops")))
        {Modules=new(){MemoryWrite=MemoryWriteMode.Automatic,InitialAnalysis=true,PeriodicAnalysis=true,AnalysisInterval=5},ArchiveRoot=Path.Combine(root,"review-archive")};
    Check(await reviewAgent.RunAsync([new ChatMessage("user","Inspect workspace")],CancellationToken.None)=="Done","Review stopped task");
    Check(reviewHandler.Analysis==2,"Review not scheduled after five groups");
    var post=J(reviewHandler.Work[5]).GetProperty("messages").EnumerateArray().ToArray();
    Check(post.Count(m=>m.GetProperty("role").GetString()=="tool")==5,"Review lost full history");
    Check(post.Count(m=>m.TryGetProperty("content",out var c)&&c.ValueKind==JsonValueKind.String&&c.GetString()!.StartsWith("Рабочая память:"))==1,"Duplicate plan");
}
Console.WriteLine("PASS: module defaults, recovery guards, evidence provenance, periodic success/failure, full history.");
using(var recoveryHandler=new BaselineScript{TruncateFirst=true})
using(var recoveryHttp=new HttpClient(recoveryHandler){BaseAddress=new Uri("http://localhost")})
{
    var recoveryEngine=new HybridModelEngine();recoveryEngine.UseDiagnosticClient(recoveryHttp);
    var recoveryAgent=new LaboratoryAgent(recoveryEngine,new LaboratoryWorkspace(ws,Path.Combine(root,"recovery-ops")))
        {Modules=new(){MemoryWrite=MemoryWriteMode.Automatic,InitialAnalysis=true,ToolRecovery=true},ArchiveRoot=Path.Combine(root,"recovery-archive")};
    Check(await recoveryAgent.RunAsync([new ChatMessage("user","Inspect workspace")],CancellationToken.None)=="Done","Recovery did not continue");
    bool HasRecovery(string body)=>J(body).GetProperty("messages").EnumerateArray().Any(m=>m.TryGetProperty("content",out var c)&&c.ValueKind==JsonValueKind.String&&c.GetString()!.Contains("The previous tool call was interrupted."));
    Check(HasRecovery(recoveryHandler.Work[1]),"Recovery instruction missing");
    Check(!HasRecovery(recoveryHandler.Work[2]),"Recovery instruction leaked");
}
Console.WriteLine("PASS: truncated tool arguments retried once without retaining the temporary instruction.");

sealed class BaselineScript:HttpMessageHandler
{
    public int Analysis;
    public bool FailReview;
    public bool TruncateFirst;
    public List<string> Work=[];public List<string> Bodies=[];
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
    {
        static HttpResponseMessage Reply(object x)=>new(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(x),Encoding.UTF8,"application/json")};
        if(request.RequestUri!.AbsolutePath=="/apply-template")return Reply(new{prompt="test"});
        if(request.RequestUri.AbsolutePath=="/tokenize")return Reply(new{tokens=new[]{1}});
        string body=await request.Content!.ReadAsStringAsync(token);Bodies.Add(body);
        using var doc=JsonDocument.Parse(body);
        object message;string finish="stop";
        if(!doc.RootElement.TryGetProperty("tools",out _))
        {Analysis++;message=new{role="assistant",content=FailReview&&Analysis>1?"invalid":"{\"project\":[],\"tools\":[],\"knowledge\":[],\"progress\":[],\"completion_criteria\":[]}"};}
        else
        {
            Work.Add(body);int n=Work.Count;
            if(TruncateFirst&&n==1)
            {
                finish="length";
                message=new{role="assistant",content=(string?)null,tool_calls=new[]{new{id="partial",type="function",function=new{name="write_file",arguments="{\"path\":"}}}};
            }
            else if(n>=8)message=new{role="assistant",content="Done"};
            else
            {
                string name=n==1?"replace_text":"list_files";
                string args=n==1?"{\"path\":\"a.py\",\"new_text\":\"x\"}":"{}";
                message=new{role="assistant",content=(string?)null,tool_calls=new[]{new{id="call-"+n,type="function",function=new{name,arguments=args}}}};
            }
        }
        return Reply(new{choices=new[]{new{message,finish_reason=finish}},usage=new{prompt_tokens=100,completion_tokens=20}});
    }
}
