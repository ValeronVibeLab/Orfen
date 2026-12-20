using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Orfen;

public sealed class AppPreferences
{
    public string ModelSource { get; set; } = ModelSourceKind.LocalGguf;
    public string OpenAiModelId { get; set; } = "";
    public Dictionary<string,int> OpenAiMaxTokens { get; set; } = new();
    public Dictionary<string,string> OpenAiReasoningEfforts { get; set; } = new();
    public bool StartupContextInspector {get;set;}=true;
    public string? LastModelPath { get; set; }
    public bool CleanMode { get; set; } = false;
    public bool HistoryEnabled { get; set; } = true;
    public bool LocalFullHistory { get; set; } = false;
    public int HistoryTokenLimit { get; set; } = 8192;
    public int ApiWorkingContextLimit {get;set;}=8192;
    public int GgufWorkingContextLimit {get;set;}=32768;
    public bool LaboratoryToolsEnabled { get; set; } = false;
    public bool LaboratoryFullAccessEnabled { get; set; } = false;
    public bool LaboratoryRestrictToWorkspace { get; set; } = true;
    public AgentExecutionOptions AgentExecution {get;set;}=new();
    public AgentModuleSettings AgentModules {get;set;}=new();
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
            settings.Language=string.Equals(settings.Language,"en",StringComparison.OrdinalIgnoreCase)?"en":"ru";
            settings.ModelSource=ModelSourceKind.Normalize(settings.ModelSource);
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
