using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Orfen;

public sealed class AppPreferences
{
    public string ModelSource { get; set; } = ModelSourceKind.Both;
    public List<string> ModelOrder { get; set; } = new(){ModelSourceKind.OpenAiApi,ModelSourceKind.LocalGguf};
    public string OpenAiModelId { get; set; } = "";
    public Dictionary<string,int> OpenAiMaxTokens { get; set; } = new();
    public Dictionary<string,string> OpenAiReasoningEfforts { get; set; } = new();
    public bool StartupContextInspector {get;set;}=true;
    public string? LastModelPath { get; set; }
    public List<LocalModelHistoryEntry> LocalModelHistory { get; set; } = new();
    public bool CleanMode { get; set; } = false;
    public bool HistoryEnabled { get; set; } = true;
    public bool LocalFullHistory { get; set; } = false;
    public int HistoryTokenLimit { get; set; } = 8192;
    public int ApiWorkingContextLimit {get;set;}=32768;
    public int GgufWorkingContextLimit {get;set;}=32768;
    public bool LaboratoryToolsEnabled { get; set; } = false;
    public bool LaboratoryFullAccessEnabled { get; set; } = false;
    public bool LaboratoryRestrictToWorkspace { get; set; } = true;
    public AgentExecutionOptions AgentExecution {get;set;}=new();
    public AgentModuleSettings AgentModules {get;set;}=new();
    public Dictionary<string,string> InstructionTemplates {get;set;}=new();
    public string? DevelopmentWorkspacePath { get; set; }
    public string Language { get; set; } = "ru";
    public ResponseProcessingPreferences ResponseProcessing { get; set; } = new();
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalSettings { get; set; }

    static string PathName => Path.Combine(OrfenData.ProfileRoot,"app-settings.json");
    static readonly JsonSerializerOptions JsonOptions=new(){WriteIndented=true};

    public static AppPreferences Load()
    {
        try
        {
            var settings=JsonSerializer.Deserialize<AppPreferences>(File.ReadAllText(PathName),JsonOptions)??new();
            settings.ResponseProcessing??=new();
            settings.InstructionTemplates??=new();
            settings.Language=string.Equals(settings.Language,"en",StringComparison.OrdinalIgnoreCase)?"en":"ru";
            settings.ModelSource=ModelSourceKind.NormalizeMode(settings.ModelSource);
            settings.ModelOrder=ModelExecutionOrder.Normalize(settings.ModelOrder,ModelExecutionOrder.CurrentModels);
            settings.LocalModelHistory??=new();
            return settings;
        }
        catch{return new();}
    }

    public void Save()
    {
        var folder=Path.GetDirectoryName(PathName)!;Directory.CreateDirectory(folder);var temporary=PathName+".tmp";
        File.WriteAllText(temporary,JsonSerializer.Serialize(this,JsonOptions));File.Move(temporary,PathName,true);
    }
}

// Missing key means factory; an empty value is an intentional empty instruction.
internal static class EditableInstructions
{
    internal const string Hybrid=ChatAttribution.DefaultHybridText;
    internal const string Laboratory="Use tools to modify files and verify their actual results, errors, and exit codes.";
    internal const string Work="Execute the user's task step by step. Perform the next action using a tool or provide a final answer based on verified results.";
    internal const string Analysis="Review the previous memory revision and the results of the current work cycle.";
    internal static string? Factory(string key)=>key switch
    {
        "hybrid"=>Hybrid,"laboratory"=>Laboratory,"agent_work"=>Work,
        "comment_actions"=>ContextInstructionSources.CommentActions,"handoff"=>ContextInstructionSources.Handoff,
        "initial_analysis" or "periodic_analysis"=>Analysis,"tool_recovery"=>LaboratoryToolRecovery.Instruction,
        _=>null
    };
    internal static string Resolve(IReadOnlyDictionary<string,string>? values,string key,string factory)
        =>values!=null&&values.TryGetValue(key,out var text)&&text!=null?text:factory;
    internal static string FollowedBySpace(string value)=>value.Length==0||char.IsWhiteSpace(value[^1])?value:value+" ";
}
