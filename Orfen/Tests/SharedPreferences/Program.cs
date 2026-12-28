using System.Text.Json;
using System.Text.Json.Nodes;
using Orfen;

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

if(args.Contains("--instruction-restart"))
{
    Check(OrfenData.IsPortable,"Restart verification requires isolated profile.");
    var loaded=AppPreferences.Load();
    Check(loaded.InstructionTemplates["initial_analysis"]=="Initial custom"&&loaded.InstructionTemplates["periodic_analysis"]==""&&!loaded.InstructionTemplates.ContainsKey("hybrid"),"Instruction values changed after restart.");
    Console.WriteLine("PASS instruction templates after fresh process");
    return;
}

if (args.Contains("--migration"))
{
    Check(OrfenData.IsPortable, "Migration requires an isolated portable profile.");
    var root = OrfenData.LocalRoot;
    Check(!Directory.Exists(root), "Migration test requires a fresh profile.");
    var legacyRoot = Path.Combine(root, "LunaLocalLlm");
    Directory.CreateDirectory(legacyRoot);
    File.WriteAllText(Path.Combine(legacyRoot, "app-settings.json"), """{"Language":"en","UnknownFutureField":42}""");
    File.WriteAllText(Path.Combine(legacyRoot, "chats.json"), "legacy chats");
    File.WriteAllText(Path.Combine(legacyRoot, "tts-settings.json"), "voice settings");
    var migrated = OrfenData.ProfileRoot;
    Check(File.ReadAllText(Path.Combine(migrated, "chats.json")) == "legacy chats", "Chats were not copied.");
    Check(File.ReadAllText(Path.Combine(migrated, "app-settings.json")).Contains("UnknownFutureField"), "Unknown fields were lost.");
    Check(File.Exists(Path.Combine(legacyRoot, "tts-settings.json")), "Legacy profile was modified.");
    Check(!File.Exists(Path.Combine(migrated, "tts-settings.json")), "Public imported voice settings.");
    File.WriteAllText(Path.Combine(migrated, "chats.json"), "new chats");
    Check(File.ReadAllText(Path.Combine(OrfenData.ProfileRoot, "chats.json")) == "new chats", "Existing profile was overwritten.");
    Console.WriteLine("Profile migration passed.");
    return;
}

Check(OrfenData.IsPortable, "An isolated test directory with a portable-profile.enabled marker is required.");
var directory = Path.Combine(OrfenData.ProfileRoot);
Check(!Directory.Exists(directory), "The test profile must be new.");
Directory.CreateDirectory(directory);
var appPath = Path.Combine(directory, "app-settings.json");
const string legacy = """
{
  "ModelSource": "openai-api", "OpenAiModelId": "test-model",
  "StartupContextInspector": false, "LastModelPath": "test.gguf",
  "HistoryEnabled": false, "LaboratoryToolsEnabled": false,
  "LaboratoryFullAccessEnabled": true, "LaboratoryRestrictToWorkspace": true,
  "DevelopmentWorkspacePath": "test-workspace", "Language": "en",
  "AgentExecution": { "MaxIterations": 12, "MaxSeconds": 90, "PreparationTimeoutSeconds": 45 },
  "AgentModules": { "MemoryRead": false, "MemoryWrite": 2, "CommentActions": false },
  "ResponseProcessing": { "RemoveMarkdown": false, "RemoveEmoji": false, "LegacyOption2": false, "FutureOption": 42 },
  "LegacyOption": "keep"
}
""";
File.WriteAllText(appPath, legacy);
var preferences = AppPreferences.Load();
Check(preferences.ModelSource == "openai-api" && preferences.OpenAiModelId == "test-model"
    && !preferences.StartupContextInspector && preferences.LastModelPath == "test.gguf"
    && !preferences.HistoryEnabled && !preferences.LaboratoryToolsEnabled
    && preferences.LaboratoryFullAccessEnabled && preferences.LaboratoryRestrictToWorkspace
    && preferences.DevelopmentWorkspacePath == "test-workspace" && preferences.Language == "en"
    && preferences.AgentExecution == new AgentExecutionOptions(12, 90, 45)
    && !preferences.AgentModules.MemoryRead && preferences.AgentModules.MemoryWrite == MemoryWriteMode.Automatic
    && !preferences.AgentModules.CommentActions, "Common settings were not loaded.");
Check(preferences.ApiWorkingContextLimit==65536&&preferences.HistoryTokenLimit==8192&&preferences.GgufWorkingContextLimit==32768,
    "Factory context defaults changed outside the API working limit.");
Check(preferences.Participants.Count==2&&
    preferences.Participants[0].ParticipantId=="openai-api"&&preferences.Participants[0].IsActive&&
    preferences.Participants[0].ModelReference=="test-model"&&
    preferences.Participants[1].ParticipantId=="local-gguf"&&!preferences.Participants[1].IsActive&&
    preferences.Participants[1].ModelReference=="test.gguf",
    "Legacy model routing was not migrated to stable participant settings.");
Check(!preferences.ResponseProcessing.RemoveMarkdown && !preferences.ResponseProcessing.RemoveEmoji,
    "Legacy processing settings were not loaded.");
preferences.HistoryEnabled = true;
preferences.ModelOrder=["local-gguf","openai-api"];
preferences.ModelSource="both";
preferences.LastModelPath="C:\\models\\replacement.gguf";
preferences.OpenAiModelId="gpt-next";
preferences.Participants.Add(new ModelParticipantSettings{ParticipantId="future-reviewer",SourceKind="local-gguf",ModelReference="future.gguf",IsActive=false});
preferences.InstructionTemplates["initial_analysis"]="Initial custom";
preferences.InstructionTemplates["periodic_analysis"]="";
preferences.Save();
var saved = JsonNode.Parse(File.ReadAllText(appPath))!;
Check(saved["LegacyOption"]!.GetValue<string>() == "keep"
    && saved["ResponseProcessing"]!["FutureOption"]!.GetValue<int>() == 42
    && !saved["ResponseProcessing"]!["LegacyOption2"]!.GetValue<bool>(), "Legacy fields were lost.");
Check(saved["Participants"] is JsonArray savedParticipants&&savedParticipants.Count==3&&
    savedParticipants[0]!["ParticipantId"]!.GetValue<string>()=="local-gguf"&&
    savedParticipants[1]!["ParticipantId"]!.GetValue<string>()=="openai-api"&&
    saved["ModelOrder"]![0]!.GetValue<string>()=="local-gguf"&&
    saved["ModelSource"]!.GetValue<string>()=="both"&&
    saved["OpenAiModelId"]!.GetValue<string>()=="gpt-next"&&
    saved["LastModelPath"]!.GetValue<string>()=="C:\\models\\replacement.gguf",
    "Canonical participant settings or legacy projections were not saved.");
var reloaded = AppPreferences.Load();
Check(reloaded.HistoryEnabled, "Restart round trip failed.");
Check(reloaded.Participants.Count==3&&reloaded.Participants[0].ParticipantId=="local-gguf"&&
    reloaded.Participants[0].ModelReference=="C:\\models\\replacement.gguf"&&
    reloaded.Participants[1].ParticipantId=="openai-api"&&
    reloaded.Participants[1].ModelReference=="gpt-next"&&reloaded.Participants[2].ParticipantId=="future-reviewer",
    "Participant order, replacement references, or unknown IDs changed during reload.");

// Canonical participant data wins over conflicting legacy projections.
saved["Participants"]=JsonSerializer.SerializeToNode(new[]{
    new ModelParticipantSettings{ParticipantId="future-reviewer",SourceKind="local-gguf",ModelReference="future.gguf",IsActive=false},
    new ModelParticipantSettings{ParticipantId="openai-api",SourceKind="openai-api",ModelReference="canonical-api",IsActive=true},
    new ModelParticipantSettings{ParticipantId="local-gguf",SourceKind="local-gguf",ModelReference="canonical-local.gguf",IsActive=false}
});
saved["ModelSource"]="local-gguf";
saved["ModelOrder"]=new JsonArray("local-gguf","openai-api");
saved["OpenAiModelId"]="legacy-api";
saved["LastModelPath"]="legacy-local.gguf";
File.WriteAllText(appPath,saved.ToJsonString(new JsonSerializerOptions{WriteIndented=true}));
reloaded=AppPreferences.Load();
Check(reloaded.Participants.Select(x=>x.ParticipantId).SequenceEqual(new[]{"future-reviewer","openai-api","local-gguf"})&&
    reloaded.ModelSource=="openai-api"&&reloaded.ModelOrder.SequenceEqual(new[]{"openai-api","local-gguf"})&&
    reloaded.OpenAiModelId=="canonical-api"&&reloaded.LastModelPath=="canonical-local.gguf",
    "Canonical participants did not take precedence over legacy projections.");
reloaded.Save();
var canonicalSaved=JsonNode.Parse(File.ReadAllText(appPath))!;
Check(canonicalSaved["Participants"]![0]!["ParticipantId"]!.GetValue<string>()=="future-reviewer"&&
    canonicalSaved["Participants"]![1]!["ModelReference"]!.GetValue<string>()=="canonical-api",
    "Canonical unknown ID or participant reference was lost on save.");
Check(reloaded.InstructionTemplates["initial_analysis"]=="Initial custom"&&reloaded.InstructionTemplates["periodic_analysis"]==""&&!reloaded.InstructionTemplates.ContainsKey("hybrid"),"Instruction template states did not survive restart.");
var restart=new System.Diagnostics.ProcessStartInfo("dotnet"){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};
restart.ArgumentList.Add(System.Reflection.Assembly.GetExecutingAssembly().Location);
restart.ArgumentList.Add("--instruction-restart");
using(var process=System.Diagnostics.Process.Start(restart)??throw new InvalidOperationException("Could not start restart verification."))
{
    var output=process.StandardOutput.ReadToEnd();var errors=process.StandardError.ReadToEnd();process.WaitForExit();
    Check(process.ExitCode==0,"Instruction restart verification failed: "+errors);Console.Write(output);
}

// Existing 0.9.0 profiles serialized the old factory value 8192. Upgrade only
// that unversioned default, preserve other configured values, and persist the
// migration so a later explicit user choice of 8192 remains stable.
File.WriteAllText(appPath,"""{"ApiWorkingContextLimit":8192,"HistoryTokenLimit":7777,"GgufWorkingContextLimit":24576}""");
var upgradedFactory=AppPreferences.Load();
Check(upgradedFactory.ApiWorkingContextLimit==65536&&upgradedFactory.HistoryTokenLimit==7777&&upgradedFactory.GgufWorkingContextLimit==24576,
    "Old API factory value was not upgraded independently of history and GGUF values.");
var migratedDocument=JsonNode.Parse(File.ReadAllText(appPath))!;
Check(migratedDocument["ApiWorkingContextLimit"]!.GetValue<int>()==65536&&
    migratedDocument["ApiWorkingContextLimitSchemaVersion"]!.GetValue<int>()==1,
    "Updated API factory value and migration marker were not persisted.");
File.WriteAllText(appPath,"""{"ApiWorkingContextLimit":24576,"HistoryTokenLimit":4444,"GgufWorkingContextLimit":16384}""");
var preservedCustom=AppPreferences.Load();
Check(preservedCustom.ApiWorkingContextLimit==24576&&preservedCustom.HistoryTokenLimit==4444&&preservedCustom.GgufWorkingContextLimit==16384,
    "Existing custom context values were not preserved.");
preservedCustom.ApiWorkingContextLimit=8192;
preservedCustom.Save();
Check(AppPreferences.Load().ApiWorkingContextLimit==8192,
    "A user-selected 8192 API working limit was re-migrated on restart.");
Console.WriteLine("PASS isolated legacy and common preference compatibility");
