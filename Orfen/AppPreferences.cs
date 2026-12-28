using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Orfen;

public sealed class AppPreferences
{
    internal const int FactoryApiWorkingContextLimit = 65536;
    internal const int PreviousFactoryApiWorkingContextLimit = 8192;
    internal const int ApiWorkingContextLimitMigrationVersion = 1;
    List<ModelParticipantSettings> participants=ModelParticipantCatalog.FactoryDefaults();
    public List<ModelParticipantSettings> Participants
    {
        get=>participants;
        set=>participants=ModelParticipantCatalog.Normalize(value);
    }
    // Legacy properties remain source-compatible for callers and older profile tools.
    // Their values are projections of Participants and are not persisted as state.
    [JsonIgnore]
    public string ModelSource
    {
        get=>ModelParticipantCatalog.LegacySource(Participants);
        set=>ModelParticipantCatalog.SetLegacySource(Participants,value);
    }
    [JsonIgnore]
    public List<string> ModelOrder
    {
        get=>ModelParticipantCatalog.LegacyOrder(Participants);
        set=>ModelParticipantCatalog.SetLegacyOrder(Participants,value);
    }
    [JsonIgnore]
    public string OpenAiModelId
    {
        get=>ModelParticipantCatalog.Find(Participants,ModelParticipantCatalog.ApiParticipantId)?.ModelReference??"";
        set=>ModelParticipantCatalog.SetReference(Participants,ModelParticipantCatalog.ApiParticipantId,value);
    }
    public Dictionary<string,int> OpenAiMaxTokens { get; set; } = new();
    public Dictionary<string,string> OpenAiReasoningEfforts { get; set; } = new();
    public bool StartupContextInspector {get;set;}=true;
    [JsonIgnore]
    public string? LastModelPath
    {
        get=>ModelParticipantCatalog.Find(Participants,ModelParticipantCatalog.LocalParticipantId)?.ModelReference;
        set=>ModelParticipantCatalog.SetReference(Participants,ModelParticipantCatalog.LocalParticipantId,value);
    }
    public List<LocalModelHistoryEntry> LocalModelHistory { get; set; } = new();
    public bool CleanMode { get; set; } = false;
    public bool HistoryEnabled { get; set; } = true;
    public bool LocalFullHistory { get; set; } = false;
    public int HistoryTokenLimit { get; set; } = 8192;
    public int ApiWorkingContextLimit {get;set;}=FactoryApiWorkingContextLimit;
    // Persisted migration marker lets a later user choice of 8192 remain distinct
    // from the old factory default that existing profiles saved before 0.9.1.
    public int ApiWorkingContextLimitSchemaVersion {get;set;}=ApiWorkingContextLimitMigrationVersion;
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
            var json=File.ReadAllText(PathName);
            using var document=JsonDocument.Parse(json);
            var root=document.RootElement;
            var settings=JsonSerializer.Deserialize<AppPreferences>(json,JsonOptions)??new();
            bool migrateApiWorkingContext=!root.TryGetProperty(nameof(ApiWorkingContextLimitSchemaVersion),out var apiLimitVersion)||
                apiLimitVersion.ValueKind!=JsonValueKind.Number||!apiLimitVersion.TryGetInt32(out int savedApiLimitVersion)||
                savedApiLimitVersion<ApiWorkingContextLimitMigrationVersion;
            if(migrateApiWorkingContext)
            {
                // 8192 was the previous factory default and is upgraded. Any
                // other stored value is treated as an explicit user choice.
                if(root.TryGetProperty(nameof(ApiWorkingContextLimit),out var savedApiLimit)&&
                    savedApiLimit.ValueKind==JsonValueKind.Number&&savedApiLimit.TryGetInt32(out int savedLimit)&&
                    savedLimit==PreviousFactoryApiWorkingContextLimit)
                    settings.ApiWorkingContextLimit=FactoryApiWorkingContextLimit;
                settings.ApiWorkingContextLimitSchemaVersion=ApiWorkingContextLimitMigrationVersion;
            }
            settings.ResponseProcessing??=new();
            settings.InstructionTemplates??=new();
            settings.Language=string.Equals(settings.Language,"en",StringComparison.OrdinalIgnoreCase)?"en":"ru";
            if(!root.TryGetProperty(nameof(Participants),out _))settings.MigrateLegacy(root);
            settings.AdditionalSettings??=new(StringComparer.OrdinalIgnoreCase);
            foreach(var key in new[]{"ModelSource","ModelOrder","OpenAiModelId","LastModelPath"})settings.AdditionalSettings.Remove(key);
            settings.LocalModelHistory??=new();
            if(migrateApiWorkingContext)
            {
                try{settings.Save();}
                catch(Exception error){AppDiagnostics.Log($"API working-context default migration could not be persisted: {error.Message}");}
            }
            return settings;
        }
        catch{return new();}
    }

    void MigrateLegacy(JsonElement root)
    {
        var source=root.TryGetProperty("ModelSource",out var sourceNode)&&sourceNode.ValueKind==JsonValueKind.String
            ?sourceNode.GetString():ModelSourceKind.Both;
        var order=root.TryGetProperty("ModelOrder",out var orderNode)&&orderNode.ValueKind==JsonValueKind.Array
            ?orderNode.EnumerateArray().Where(x=>x.ValueKind==JsonValueKind.String).Select(x=>x.GetString()??"").ToArray()
            :new[]{ModelSourceKind.OpenAiApi,ModelSourceKind.LocalGguf};
        var local=root.TryGetProperty("LastModelPath",out var pathNode)&&pathNode.ValueKind==JsonValueKind.String?pathNode.GetString():null;
        var api=root.TryGetProperty("OpenAiModelId",out var apiNode)&&apiNode.ValueKind==JsonValueKind.String?apiNode.GetString():"";
        Participants=ModelParticipantCatalog.FactoryDefaults();
        ModelParticipantCatalog.SetLegacyOrder(Participants,order);
        ModelParticipantCatalog.SetLegacySource(Participants,source);
        ModelParticipantCatalog.SetReference(Participants,ModelParticipantCatalog.LocalParticipantId,local);
        ModelParticipantCatalog.SetReference(Participants,ModelParticipantCatalog.ApiParticipantId,api);
    }

    public void Save()
    {
        var folder=Path.GetDirectoryName(PathName)!;Directory.CreateDirectory(folder);var temporary=PathName+".tmp";
        var json=JsonSerializer.SerializeToNode(this,JsonOptions) as JsonObject??new JsonObject();
        json["ModelSource"]=ModelSource;
        json["ModelOrder"]=JsonSerializer.SerializeToNode(ModelOrder,JsonOptions);
        json["OpenAiModelId"]=OpenAiModelId;
        json["LastModelPath"]=LastModelPath;
        File.WriteAllText(temporary,json.ToJsonString(JsonOptions));File.Move(temporary,PathName,true);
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
