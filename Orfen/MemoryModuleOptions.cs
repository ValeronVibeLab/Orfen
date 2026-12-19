namespace Orfen;

public sealed class MemoryModuleOptions
{
    public bool WorkingMemory=>true;
    public bool HistorySearch=>true;
    public bool RepetitionControl=>false;
    public bool StateTracking=>false;
    public bool TaskProgress=>false;
    public bool CompletionCriteria=>false;
    public bool VerifyEvidence=>false;
    public bool AutomaticCompletion=>false;
    public IReadOnlyDictionary<string,bool> Sections {get;}=new Dictionary<string,bool>(StringComparer.OrdinalIgnoreCase)
    {
        ["Project"]=true,["Tools"]=true
    };
}
