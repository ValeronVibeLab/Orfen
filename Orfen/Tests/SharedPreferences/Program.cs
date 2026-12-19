using System.Text.Json;
using System.Text.Json.Nodes;
using Orfen;

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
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
Check(!preferences.ResponseProcessing.RemoveMarkdown && !preferences.ResponseProcessing.RemoveEmoji,
    "Legacy processing settings were not loaded.");
preferences.HistoryEnabled = true;
preferences.Save();
var saved = JsonNode.Parse(File.ReadAllText(appPath))!;
Check(saved["LegacyOption"]!.GetValue<string>() == "keep"
    && saved["ResponseProcessing"]!["FutureOption"]!.GetValue<int>() == 42
    && !saved["ResponseProcessing"]!["LegacyOption2"]!.GetValue<bool>(), "Legacy fields were lost.");
var reloaded = AppPreferences.Load();
Check(reloaded.HistoryEnabled, "Restart round trip failed.");
Console.WriteLine("PASS isolated legacy and common preference compatibility");
