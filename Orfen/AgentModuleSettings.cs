namespace Orfen;

public enum MemoryWriteMode { Off, OnRequest, Automatic }

public sealed class AgentModuleSettings
{
    public bool MemoryRead {get;set;}=true;
    public MemoryWriteMode MemoryWrite {get;set;}=MemoryWriteMode.OnRequest;
    public static bool IsExplicitMemoryRequest(string? text)
    {
        if(string.IsNullOrWhiteSpace(text))return false;
        text=text.TrimStart();
        const string command="/remember";
        return text.StartsWith(command,StringComparison.OrdinalIgnoreCase)&&
            (text.Length==command.Length||char.IsWhiteSpace(text[command.Length]));
    }
    public bool CanWrite(bool authorized)=>MemoryWrite==MemoryWriteMode.Automatic||(MemoryWrite==MemoryWriteMode.OnRequest&&authorized);
    public bool CommentActions {get;set;}=true;
    public bool InitialAnalysis {get;set;}=true;
    public bool PeriodicAnalysis {get;set;}
    public int AnalysisInterval {get;set;}=10;
    public bool TaskObservation {get;set;}=true;
    public bool ToolRecovery {get;set;}
    public bool EvidenceObservation {get;set;}=true;
    public int EffectiveInterval=>Math.Clamp(AnalysisInterval,1,1000);
    public bool ReviewDue(int completedGroups)=>PeriodicAnalysis&&completedGroups>=EffectiveInterval;
}

public sealed record ObservedFact(string Type,string Value,string Source,Guid OperationId,
    string Confirmation,string[] Contradictions);

// Observers never supply data to the model.
public sealed class AgentEvidenceObserver
{
    readonly List<ObservedFact> facts=[];
    public IReadOnlyList<ObservedFact> Facts=>facts;
    public void Observe(Guid id,string tool,LaboratoryToolResult result)
    {
        void Add(string type,string value,string confirmation,string[]? contradictions=null)
            =>facts.Add(new(type,value,tool,id,confirmation,contradictions??[]));
        Add("operation",tool,result.IsError?"Failed":"Observed");
        if(result.StateChanged==true&&!result.IsError)
            Add("state_change",result.ResolvedPath??result.Target,"Confirmed");
        if(result.ExitCode is int code)
            Add("exit_code",code.ToString(),"Observed",
                code==0&&result.TestSummary?.Status==TestRunStatus.Failed?["Tests failed despite exit code 0"]:[]);
        if(result.TestSummary is {} tests)Add("tests",tests.Status.ToString(),"Observed");
        if(result.IsError)Add("error",result.ErrorKind??result.Text,"Observed");
    }
}

public sealed class LaboratoryTaskObserver
{
    public int Operations {get;private set;}
    public int ConfirmedChanges {get;private set;}
    public int TestRuns {get;private set;}
    public int Errors {get;private set;}
    public void Observe(LaboratoryToolResult result)
    {
        Operations++;
        if(!result.IsError&&result.StateChanged==true)ConfirmedChanges++;
        if(result.TestSummary is {Status: not TestRunStatus.Unknown and not TestRunStatus.NotApplicable})TestRuns++;
        if(result.IsError||result.TestSummary?.Status==TestRunStatus.Failed)Errors++;
    }
    public object Candidate(string text)=>new{kind="completion_claim",confirmation="Unverified",text,
        operations=Operations,confirmed_changes=ConfirmedChanges,test_runs=TestRuns,errors=Errors};
}

public static class LaboratoryToolRecovery
{
    public static bool ShouldRetry(bool enabled,string? reason,int calls,bool incompleteMarker,bool used,bool cancelled,int budget)
        =>enabled&&!used&&!cancelled&&budget>=256&&calls==0&&
          string.Equals(reason,"length",StringComparison.OrdinalIgnoreCase)&&incompleteMarker;
    public static bool HasMarker(string text)=>text.Contains("\"tool_calls\"",StringComparison.Ordinal)||
        text.Contains("<tool_call>",StringComparison.Ordinal);
    public const string Instruction="Предыдущий вызов инструмента оборвался. Сформируй заново полный корректный вызов инструмента или дай завершённый ответ.";
}
