using System.Text.Json;
using Orfen;

internal static class SettingsSnapshotChecks
{
    internal static void Run()
    {
        string privateRoot = Path.Combine(Path.GetTempPath(), "someone", "private-profile");
        const string instruction = "PRIVATE_INSTRUCTION_BODY_DO_NOT_EXPORT";
        const string globalInstruction = "PRIVATE_GLOBAL_INSTRUCTION_DO_NOT_EXPORT";
        const string stopText = "PRIVATE_STOP_TEXT_DO_NOT_EXPORT";
        const string credential = "sk-test-secret-value-must-not-appear";

        var preferences = new AppPreferences
        {
            Language = "en",
            HistoryTokenLimit = 4096,
            ApiWorkingContextLimit = AppPreferences.FactoryApiWorkingContextLimit,
            LaboratoryToolsEnabled = true,
            LaboratoryFullAccessEnabled = true,
            LaboratoryRestrictToWorkspace = false,
            DevelopmentWorkspacePath = privateRoot + @"\workspace",
            InstructionTemplates = new Dictionary<string, string> { ["custom"] = instruction },
            LocalModelHistory = [new("private-model", privateRoot + @"\models\private-model.gguf")],
            Participants =
            [
                new ModelParticipantSettings { ParticipantId = "local-gguf", SourceKind = ModelSourceKind.LocalGguf, ModelReference = privateRoot + @"\models\private-model.gguf", IsActive = true, AutomaticDisplayName="private-model", AutomaticNameOrdinal=1 },
                new ModelParticipantSettings { ParticipantId = "openai-api", SourceKind = ModelSourceKind.OpenAiApi, ModelReference = "gpt-test", IsActive = false, DisplayNameOverride="Cloud reviewer", AutomaticDisplayName="gpt-test", AutomaticNameOrdinal=2 }
            ],
            ResponseProcessing = new ResponseProcessingPreferences { RemoveMarkdown = false, RemoveEmoji = true },
            AdditionalSettings = new Dictionary<string, JsonElement>
            {
                ["AccessToken"] = JsonSerializer.SerializeToElement(credential),
                ["FutureFlag"] = JsonSerializer.SerializeToElement("PRIVATE_EXTENSION_VALUE"),
                ["CleanTextForSpeech"] = JsonSerializer.SerializeToElement(false)
            }
        };
        var profiles = new ModelProfileStore();
        profiles.Profiles[privateRoot + @"\models\private-model.gguf"] = new ModelProfile
        {
            Temperature = 0.31,
            ContextSize = 16384,
            StopSequences = [stopText],
            KvCacheTypeK = "q8_0",
            KvCacheTypeV = "q8_0"
        };
        var window = new WindowPlacementSettings { Width = 1440, Height = 900, MainSplitRatio = 0.62, JournalSplitRatio = 0.4, SidebarVisible = false };
        var sections = SettingsSnapshot.CreateSections(preferences, profiles, window, globalInstruction);
        Check(!sections.ContainsKey("Voice") && !sections.ContainsKey("Audio"), "Public snapshot contains Personal-only groups");
        Check(!JsonSerializer.Serialize(sections).Contains("CleanTextForSpeech", StringComparison.OrdinalIgnoreCase), "Public snapshot contains Personal speech setting");

        var document = SettingsSnapshot.CreateDocument(sections, new DateTimeOffset(2026, 12, 26, 12, 34, 56, TimeSpan.Zero));
        var json = SettingsSnapshot.Serialize(document);
        Check(document.SchemaVersion == 1 && document.Application.Edition == OrfenData.Edition && document.Application.Version.Length > 0,
            "Application metadata missing");
        Check(document.UpdatedAtUtc == new DateTimeOffset(2026, 12, 26, 12, 34, 56, TimeSpan.Zero), "Timestamp changed");
        Check(json.Contains("HistoryTokenLimit") == false && json.Contains("historyTokenLimit") && json.Contains("4096"), "Applied settings missing");
        using (var applied = JsonDocument.Parse(json))
        {
            var context=applied.RootElement.GetProperty("settings").GetProperty("ConversationAndContext");
            Check(context.GetProperty("apiWorkingContextLimit").GetInt32()==65536&&
                context.GetProperty("historyTokenLimit").GetInt32()==4096&&
                context.GetProperty("ggufWorkingContextLimit").GetInt32()==32768,
                "API working limit changed history or GGUF settings.");
        }
        Check(json.Contains("modelGenerationProfiles") && json.Contains("16384") && json.Contains("0.31"), "Model profiles missing");
        using (var applied = JsonDocument.Parse(json))
        {
            var root = applied.RootElement.GetProperty("settings");
            var modelParticipants = root.GetProperty("ModelSelection").GetProperty("participants");
            Check(modelParticipants[0].GetProperty("participantId").GetString() == "local-gguf" && modelParticipants[0].GetProperty("active").GetBoolean(),
                "Participant order or active state missing");
            Check(!modelParticipants[1].GetProperty("active").GetBoolean(), "Inactive participant state missing");
            Check(modelParticipants[1].GetProperty("displayNameOverride").GetString()=="Cloud reviewer"&&
                  modelParticipants[1].GetProperty("automaticDisplayName").GetString()=="gpt-test"&&
                  modelParticipants[1].GetProperty("automaticNameOrdinal").GetInt32()==2&&
                  root.GetProperty("ModelSelection").GetProperty("nextAutomaticNameOrdinal").GetInt32()==3,
                "Participant display-name settings missing from SettingsSnapshot.");
            var development = root.GetProperty("Development");
            Check(development.GetProperty("toolsEnabled").GetBoolean() && development.GetProperty("fullAccessEnabled").GetBoolean() &&
                !development.GetProperty("restrictToWorkspace").GetBoolean(), "Development/access states missing");
            var layout = root.GetProperty("Window");
            Check(!layout.GetProperty("sidebarVisible").GetBoolean() && layout.GetProperty("mainSplitRatio").GetDouble() == 0.62 &&
                layout.GetProperty("journalSplitRatio").GetDouble() == 0.4, "Saved interface layout values missing");
            var profileSettings = root.GetProperty("Application").GetProperty("modelGenerationProfiles")[0].GetProperty("settings");
            Check(profileSettings.GetProperty("kvCacheTypeK").GetString() == "q8_0" &&
                profileSettings.GetProperty("kvCacheTypeV").GetString() == "q8_0" &&
                profileSettings.GetProperty("flashAttentionMode").GetString() == "on",
                "Selected KV cache formats or derived Flash Attention mode missing from snapshot");
        }
        Check(json.Contains("<redacted>") && json.Contains("<redacted: extension setting>"), "Sensitive values are not marked redacted");
        foreach (var runtimeField in new[] { "ramUsed", "generationSpeed", "inputTokens", "outputTokens", "activeGeneration", "currentRunId" })
            Check(!json.Contains(runtimeField, StringComparison.OrdinalIgnoreCase), $"Runtime field leaked into settings: {runtimeField}");
        foreach (var secret in new[] { privateRoot, instruction, globalInstruction, stopText, credential, "PRIVATE_EXTENSION_VALUE", "private-capture-device-id" })
            Check(!json.Contains(secret, StringComparison.Ordinal), $"Sensitive value leaked: {secret}");

        var folder = Path.Combine(Path.GetTempPath(), "orfen-settings-snapshot-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var path = Path.Combine(folder, "SettingsSnapshot.json");
            Check(SettingsSnapshot.TryWrite(path, document), "Initial snapshot write failed");
            using (var saved = JsonDocument.Parse(File.ReadAllText(path)))
                Check(saved.RootElement.GetProperty("settings").GetProperty("ConversationAndContext").GetProperty("historyTokenLimit").GetInt32() == 4096,
                    "Written value differs from applied settings");

            preferences.HistoryTokenLimit = 777;
            preferences.Language = "ru";
            preferences.HistoryEnabled = false;
            preferences.Participants =
            [
                new ModelParticipantSettings { ParticipantId = "openai-api", SourceKind = ModelSourceKind.OpenAiApi, ModelReference = "gpt-test", IsActive = true },
                new ModelParticipantSettings { ParticipantId = "local-gguf", SourceKind = ModelSourceKind.LocalGguf, ModelReference = privateRoot + @"\models\private-model.gguf", IsActive = false }
            ];
            preferences.LaboratoryToolsEnabled = false;
            preferences.LaboratoryFullAccessEnabled = false;
            preferences.LaboratoryRestrictToWorkspace = true;
            window.SidebarVisible = true;
            window.MainSplitRatio = 0.48;
            window.JournalSplitRatio = 0.33;
            profiles.Profiles[privateRoot + @"\models\private-model.gguf"].Temperature = 0.85;
            var changed = SettingsSnapshot.CreateDocument(SettingsSnapshot.CreateSections(preferences, profiles, window), DateTimeOffset.UtcNow);
            Check(SettingsSnapshot.TryWrite(path, changed), "Snapshot update failed");
            using (var saved = JsonDocument.Parse(File.ReadAllText(path)))
            {
                var root = saved.RootElement.GetProperty("settings");
                Check(root.GetProperty("ConversationAndContext").GetProperty("historyTokenLimit").GetInt32() == 777 &&
                    !root.GetProperty("ConversationAndContext").GetProperty("historyEnabled").GetBoolean(), "Updated context values were not written");
                Check(root.GetProperty("Application").GetProperty("language").GetString() == "ru", "Language update was not written");
                var participants = root.GetProperty("ModelSelection").GetProperty("participants");
                Check(participants[0].GetProperty("participantId").GetString() == "openai-api" && participants[0].GetProperty("active").GetBoolean() &&
                    !participants[1].GetProperty("active").GetBoolean(), "Participant update was not written");
                var development = root.GetProperty("Development");
                Check(!development.GetProperty("toolsEnabled").GetBoolean() && !development.GetProperty("fullAccessEnabled").GetBoolean() &&
                    development.GetProperty("restrictToWorkspace").GetBoolean(), "Development/access update was not written");
                var layout = root.GetProperty("Window");
                Check(layout.GetProperty("sidebarVisible").GetBoolean() && layout.GetProperty("mainSplitRatio").GetDouble() == 0.48 &&
                    layout.GetProperty("journalSplitRatio").GetDouble() == 0.33, "Layout update was not written");
                Check(root.GetProperty("Application").GetProperty("modelGenerationProfiles")[0].GetProperty("settings").GetProperty("temperature").GetDouble() == 0.85,
                    "Model profile update was not written");
            }

            File.WriteAllText(path, "external edit");
            Check(SettingsSnapshot.CreateSections(preferences, profiles, window)["ConversationAndContext"] is not null,
                "Snapshot source unexpectedly depends on the file");
            File.Delete(path);
            var reset = new AppPreferences();
            var resetDocument = SettingsSnapshot.CreateDocument(SettingsSnapshot.CreateSections(reset, new ModelProfileStore(), window), DateTimeOffset.UtcNow);
            Check(SettingsSnapshot.TryWrite(path, resetDocument) && File.Exists(path), "Deleted snapshot was not recreated");
            using (var saved = JsonDocument.Parse(File.ReadAllText(path)))
            {
                var context=saved.RootElement.GetProperty("settings").GetProperty("ConversationAndContext");
                Check(context.GetProperty("historyTokenLimit").GetInt32() == 8192&&
                    context.GetProperty("apiWorkingContextLimit").GetInt32()==65536&&
                    context.GetProperty("ggufWorkingContextLimit").GetInt32()==32768,
                    "Reset factory values were not written independently.");
            }

            var blocker = Path.Combine(folder, "not-a-directory");
            File.WriteAllText(blocker, "blocker");
            Check(!SettingsSnapshot.TryWrite(Path.Combine(blocker, "snapshot.json"), resetDocument), "Failed write should return false");
        }
        finally
        {
            try { Directory.Delete(folder, true); } catch { }
        }
    }

    static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
