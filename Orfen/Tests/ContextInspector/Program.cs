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
var root=Path.Combine(Path.GetTempPath(),"Orfen-Baseline-Tests-"+Guid.NewGuid().ToString("N"));
var ws=Path.Combine(root,"workspace");Directory.CreateDirectory(ws);
await GgufPlanningChecks.Run(root);
EnvironmentTraversalChecks.Run(root);
ContextInspector.TestDirectory=Path.Combine(root,"dialogue-inspector");ContextInspector.Enabled=true;
await DialogueHistoryChecks.Run(root,Check);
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
    bool HasRecovery(string body)=>J(body).GetProperty("messages").EnumerateArray().Any(m=>m.TryGetProperty("content",out var c)&&c.ValueKind==JsonValueKind.String&&c.GetString()!.Contains("Предыдущий вызов инструмента оборвался"));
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
