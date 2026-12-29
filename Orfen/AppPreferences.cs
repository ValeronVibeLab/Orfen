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
    public int NextAutomaticNameOrdinal { get; set; } = 3;
    public List<ModelParticipantSettings> Participants
    {
        get=>participants;
        set=>participants=ModelParticipantCatalog.Normalize(value);
    }
    public List<string> RetiredParticipantIds { get; set; } = new();
    // Legacy properties remain source-compatible for callers and older profile tools.
    // Their values are projections of Participants and are not persisted as state.
    [JsonIgnore]
    public string ModelSource
    {
        get=>ModelParticipantCatalog.LegacySource(Participants);
        set=>ModelParticipantCatalog.SetLegacySource(Participants,value,RetiredParticipantIds);
    }
    [JsonIgnore]
    public List<string> ModelOrder
    {
        get=>ModelParticipantCatalog.LegacyOrder(Participants);
        set=>ModelParticipantCatalog.SetLegacyOrder(Participants,value,RetiredParticipantIds);
    }
    [JsonIgnore]
    public string OpenAiModelId
    {
        get=>ModelParticipantCatalog.Find(Participants,ModelParticipantCatalog.ApiParticipantId)?.ModelReference??"";
        set=>SetOpenAiModelReference(ModelParticipantCatalog.ApiParticipantId,value);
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
    // Distinguishes the old factory default from a future explicit user choice of 8192.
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
                // Upgrade only the former factory default. Preserve all explicit alternatives.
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
            settings.RetiredParticipantIds??=new();
            settings.NormalizeOpenAiProfiles();
            bool participantIdentityMigration=settings.NormalizeParticipantIdentity();
            if(migrateApiWorkingContext||participantIdentityMigration)
            {
                try{settings.Save();}
                catch(Exception error){AppDiagnostics.Log($"Preference migration could not be persisted: {error.Message}");}
            }
            return settings;
        }
        catch{return new();}
    }

    internal void MigrateLegacy(JsonElement root)
    {
        var source=root.TryGetProperty("ModelSource",out var sourceNode)&&sourceNode.ValueKind==JsonValueKind.String
            ?sourceNode.GetString():ModelSourceKind.Both;
        var order=root.TryGetProperty("ModelOrder",out var orderNode)&&orderNode.ValueKind==JsonValueKind.Array
            ?orderNode.EnumerateArray().Where(x=>x.ValueKind==JsonValueKind.String).Select(x=>x.GetString()??"").ToArray()
            :new[]{ModelSourceKind.OpenAiApi,ModelSourceKind.LocalGguf};
        var local=root.TryGetProperty("LastModelPath",out var pathNode)&&pathNode.ValueKind==JsonValueKind.String?pathNode.GetString():null;
        var api=root.TryGetProperty("OpenAiModelId",out var apiNode)&&apiNode.ValueKind==JsonValueKind.String?apiNode.GetString():"";
        Participants=ModelParticipantCatalog.FactoryDefaults();
        Participants[0]=Participants[0] with{OpenAiProfile=null};
        ModelParticipantCatalog.SetLegacyOrder(Participants,order,RetiredParticipantIds);
        ModelParticipantCatalog.SetLegacySource(Participants,source,RetiredParticipantIds);
        ModelParticipantCatalog.SetReference(Participants,ModelParticipantCatalog.LocalParticipantId,local);
        ModelParticipantCatalog.SetReference(Participants,ModelParticipantCatalog.ApiParticipantId,api);
    }

    public void Save()
    {
        RetiredParticipantIds??=new();
        NormalizeOpenAiProfiles();
        NormalizeParticipantIdentity();
        var folder=Path.GetDirectoryName(PathName)!;Directory.CreateDirectory(folder);var temporary=PathName+".tmp";
        var json=JsonSerializer.SerializeToNode(this,JsonOptions) as JsonObject??new JsonObject();
        json["ModelSource"]=ModelSource;
        json["ModelOrder"]=JsonSerializer.SerializeToNode(ModelOrder,JsonOptions);
        json["OpenAiModelId"]=OpenAiModelId;
        json["LastModelPath"]=LastModelPath;
        File.WriteAllText(temporary,json.ToJsonString(JsonOptions));File.Move(temporary,PathName,true);
    }

    internal ModelParticipantSettings AddOpenAiParticipant()
    {
        NormalizeParticipantIdentity();
        if(NextAutomaticNameOrdinal<=0||NextAutomaticNameOrdinal==int.MaxValue)
            throw new InvalidOperationException("The participant name ordinal range is exhausted.");
        int ordinal=NextAutomaticNameOrdinal++;
        var participant=ModelParticipantCatalog.NewOpenAiParticipant(Participants,RetiredParticipantIds,ordinal);
        participant=participant with{AutomaticDisplayName=ModelParticipantCatalog.CreateUniqueAutomaticName(participant,Participants)};
        Participants.Add(participant);
        return participant;
    }

    internal bool SetParticipantDisplayName(string participantId,string? displayName)
    {
        int index=Participants.FindIndex(x=>string.Equals(x.ParticipantId,participantId,StringComparison.OrdinalIgnoreCase));
        if(index<0)return false;
        string? normalized=string.IsNullOrWhiteSpace(displayName)?null:displayName.Trim();
        Participants[index]=Participants[index] with{DisplayNameOverride=normalized};
        NormalizeParticipantDisplayNames();
        return true;
    }

    internal IReadOnlyList<ModelParticipantIdentity> ResolveParticipantIdentities(IReadOnlyList<ModelExecutionTarget> targets)
    {
        NormalizeParticipantIdentity();
        return ModelParticipantCatalog.ResolveIdentities(targets,Participants);
    }

    internal bool NormalizeParticipantIdentity()
    {
        Participants=ModelParticipantCatalog.Normalize(Participants);
        var ordered=Participants.OrderBy(item=>item.ParticipantId.Equals(ModelParticipantCatalog.LocalParticipantId,StringComparison.OrdinalIgnoreCase)?0:
                item.ParticipantId.Equals(ModelParticipantCatalog.ApiParticipantId,StringComparison.OrdinalIgnoreCase)?1:2)
            .ThenBy(item=>item.ParticipantId,StringComparer.OrdinalIgnoreCase).ToArray();
        var used=new HashSet<int>();
        bool changed=false;
        foreach(var participant in ordered)
        {
            if(participant.AutomaticNameOrdinal is int ordinal&&ordinal>0&&used.Add(ordinal))continue;
            int next=1;while(!used.Add(next))next++;
            int index=Participants.FindIndex(item=>string.Equals(item.ParticipantId,participant.ParticipantId,StringComparison.OrdinalIgnoreCase));
            Participants[index]=participant with{AutomaticNameOrdinal=next};
            changed=true;
        }
        int highest=used.Count==0?0:used.Max();
        int minimumNext=highest>=int.MaxValue-1?int.MaxValue:highest+1;
        if(NextAutomaticNameOrdinal<minimumNext||NextAutomaticNameOrdinal<=0)
        {NextAutomaticNameOrdinal=minimumNext;changed=true;}
        changed|=ModelParticipantCatalog.NormalizeDisplayNames(Participants);
        return changed;
    }

    bool NormalizeParticipantDisplayNames()=>ModelParticipantCatalog.NormalizeDisplayNames(Participants);

    internal bool RemoveOpenAiParticipant(string participantId)
    {
        RetiredParticipantIds??=new();
        bool removed=ModelParticipantCatalog.Retire(Participants,RetiredParticipantIds,participantId);
        if(removed)OpenAiParticipantProfiles.NormalizeRetired(RetiredParticipantIds);
        return removed;
    }

    internal OpenAiParticipantProfile GetOpenAiProfile(string participantId)
        =>ModelParticipantCatalog.Find(Participants,participantId)?.OpenAiProfile??new();

    internal void SetOpenAiProfile(string participantId,OpenAiParticipantProfile profile)
    {
        int index=Participants.FindIndex(x=>string.Equals(x.ParticipantId,participantId,StringComparison.OrdinalIgnoreCase));
        if(index<0||!string.Equals(Participants[index].SourceKind,ModelSourceKind.OpenAiApi,StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"OpenAI API participant '{participantId}' was not found.");
        Participants[index]=Participants[index] with{OpenAiProfile=profile with{MaxTokens=Math.Max(0,profile.MaxTokens)}};
    }

    internal void SetOpenAiModelReference(string participantId,string? modelId)
    {
        int index=Participants.FindIndex(x=>string.Equals(x.ParticipantId,participantId,StringComparison.OrdinalIgnoreCase));
        if(index<0||!string.Equals(Participants[index].SourceKind,ModelSourceKind.OpenAiApi,StringComparison.OrdinalIgnoreCase))return;
        var participant=Participants[index];
        var selected=string.IsNullOrWhiteSpace(modelId)?null:modelId.Trim();
        var profile=participant.OpenAiProfile??new();
        if(string.Equals(participantId,ModelParticipantCatalog.ApiParticipantId,StringComparison.OrdinalIgnoreCase)&&selected!=null)
            profile=new(){MaxTokens=OpenAiMaxTokens?.GetValueOrDefault(selected)??0,
                ReasoningEffort=OpenAiReasoningEfforts?.GetValueOrDefault(selected)};
        ModelParticipantCatalog.SetReference(Participants,participantId,selected);
        index=Participants.FindIndex(x=>string.Equals(x.ParticipantId,participantId,StringComparison.OrdinalIgnoreCase));
        if(index>=0)Participants[index]=Participants[index] with{OpenAiProfile=profile};
    }

    internal void NormalizeOpenAiProfiles()
    {
        RetiredParticipantIds??=new();
        OpenAiParticipantProfiles.NormalizeRetired(RetiredParticipantIds);
        Participants=ModelParticipantCatalog.Normalize(Participants);
        Participants.RemoveAll(x=>RetiredParticipantIds.Contains(x.ParticipantId,StringComparer.OrdinalIgnoreCase));
        for(int i=0;i<Participants.Count;i++)
        {
            var participant=Participants[i];
            if(!string.Equals(participant.SourceKind,ModelSourceKind.OpenAiApi,StringComparison.OrdinalIgnoreCase)||participant.OpenAiProfile!=null)continue;
            string? modelReference=participant.ModelReference;
            var profile=string.Equals(participant.ParticipantId,ModelParticipantCatalog.ApiParticipantId,StringComparison.OrdinalIgnoreCase)
                ?new OpenAiParticipantProfile
                {
                    MaxTokens=modelReference is {Length:>0}?OpenAiMaxTokens?.GetValueOrDefault(modelReference)??0:0,
                    ReasoningEffort=modelReference is {Length:>0}?OpenAiReasoningEfforts?.GetValueOrDefault(modelReference):null
                }
                :new OpenAiParticipantProfile();
            Participants[i]=participant with{OpenAiProfile=profile};
        }
    }
}

static class OpenAiParticipantProfiles
{
    internal static void NormalizeRetired(List<string> retired)
    {
        var unique=retired.Where(x=>!string.IsNullOrWhiteSpace(x)).Select(x=>x.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        retired.Clear();retired.AddRange(unique);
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
