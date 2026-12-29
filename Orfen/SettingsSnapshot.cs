using System.IO;
using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Orfen;

/// <summary>One-way, privacy-filtered view of settings already held by the application.</summary>
internal static class SettingsSnapshot
{
    static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    internal static string FilePath => Path.Combine(OrfenData.ProfileRoot, "SettingsSnapshot.json");

    internal static Dictionary<string, object?> CreateSections(
        AppPreferences preferences, ModelProfileStore profiles, WindowPlacementSettings window, string? globalInstructions = null)
    {
        var localHistory = (preferences.LocalModelHistory ?? []).Select(item => new
        {
            name = string.IsNullOrWhiteSpace(item.Name) ? "<empty>" : SafeModelFileName(item.Name),
            path = "<redacted>"
        }).ToArray();

        var participants = (preferences.Participants ?? []).Select(item => new
        {
            participantId = item.ParticipantId,
            sourceKind = item.SourceKind,
            active = item.IsActive,
            modelReference = SafeModelReference(item.SourceKind, item.ModelReference),
            displayNameOverride = item.DisplayNameOverride,
            automaticDisplayName = item.AutomaticDisplayName,
            automaticNameOrdinal = item.AutomaticNameOrdinal,
            openAiProfile = string.Equals(item.SourceKind,ModelSourceKind.OpenAiApi,StringComparison.OrdinalIgnoreCase)
                ?item.OpenAiProfile:null
        }).ToArray();

        var redactedInstructions = (preferences.InstructionTemplates ?? new Dictionary<string, string>())
            .OrderBy(item => item.Key, StringComparer.OrdinalIgnoreCase)
            .Select(item => new
            {
                name = SafeSettingName(item.Key),
                configured = true,
                empty = string.IsNullOrEmpty(item.Value),
                value = "<redacted>"
            }).ToArray();

        var extensionKeys = (preferences.AdditionalSettings ?? new Dictionary<string, System.Text.Json.JsonElement>()).Keys.AsEnumerable();
        extensionKeys = extensionKeys.Where(key => !string.Equals(key, "CleanTextForSpeech", StringComparison.OrdinalIgnoreCase));
        var extensionSettings = extensionKeys.OrderBy(key => key, StringComparer.OrdinalIgnoreCase)
            .Select(key => new { name = SafeSettingName(key), value = "<redacted: extension setting>" }).ToArray();

        var modelProfiles = profiles.Profiles
            .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Select(pair => new
            {
                model = SafeModelFileName(pair.Key),
                settings = ProfileSettings(pair.Value)
            }).ToArray();

        var apiCredentialConfigured = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OPENAI_API_KEY"));

        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["ModelSelection"] = new
            {
                participants,
                retiredParticipantIds = preferences.RetiredParticipantIds ?? [],
                nextAutomaticNameOrdinal = preferences.NextAutomaticNameOrdinal,
                localModelHistory = localHistory,
                openAiMaxTokens = preferences.OpenAiMaxTokens ?? new Dictionary<string, int>(),
                openAiReasoningEfforts = preferences.OpenAiReasoningEfforts ?? new Dictionary<string, string>(),
                openAiCredential = new { configured = apiCredentialConfigured, value = "<redacted>" }
            },
            ["ConversationAndContext"] = new
            {
                historyEnabled = preferences.HistoryEnabled,
                localFullHistory = preferences.LocalFullHistory,
                historyTokenLimit = preferences.HistoryTokenLimit,
                apiWorkingContextLimit = preferences.ApiWorkingContextLimit,
                ggufWorkingContextLimit = preferences.GgufWorkingContextLimit,
                responseProcessing = new
                {
                    removeMarkdown = preferences.ResponseProcessing?.RemoveMarkdown ?? true,
                    removeEmoji = preferences.ResponseProcessing?.RemoveEmoji ?? false
                }
            },
            ["Development"] = new
            {
                cleanMode = preferences.CleanMode,
                toolsEnabled = preferences.LaboratoryToolsEnabled,
                fullAccessEnabled = preferences.LaboratoryFullAccessEnabled,
                restrictToWorkspace = preferences.LaboratoryRestrictToWorkspace,
                workspacePath = preferences.DevelopmentWorkspacePath is null ? null : "<redacted>",
                execution = preferences.AgentExecution ?? new AgentExecutionOptions(),
                modules = preferences.AgentModules ?? new AgentModuleSettings(),
                instructionTemplates = redactedInstructions
            },
            ["Application"] = new
            {
                language = preferences.Language,
                startupContextInspector = preferences.StartupContextInspector,
                modelGenerationProfiles = modelProfiles,
                extensionSettings
            },
            ["Instructions"] = new
            {
                globalConfigured = !string.IsNullOrWhiteSpace(globalInstructions),
                globalValue = "<redacted>"
            },
            ["Window"] = new
            {
                left = window.Left,
                top = window.Top,
                width = window.Width,
                height = window.Height,
                maximized = window.Maximized,
                mainSplitRatio = window.MainSplitRatio,
                journalSplitRatio = window.JournalSplitRatio,
                sidebarVisible = window.SidebarVisible,
                sidebarWidth = window.SidebarWidth
            }
        };
    }


    internal static SettingsSnapshotDocument CreateDocument(Dictionary<string, object?> sections, DateTimeOffset updatedAtUtc)
    {
        var version = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? Assembly.GetExecutingAssembly().GetName().Version?.ToString()
            ?? "unknown";
        return new SettingsSnapshotDocument(
            SchemaVersion: 1,
            Application: new SettingsSnapshotApplication(version, OrfenData.Edition),
            UpdatedAtUtc: updatedAtUtc.ToUniversalTime(),
            Settings: sections);
    }

    internal static bool TryWrite(string path, SettingsSnapshotDocument document)
    {
        string? temporary = null;
        try
        {
            var fullPath = Path.GetFullPath(path);
            var folder = Path.GetDirectoryName(fullPath)!;
            Directory.CreateDirectory(folder);
            temporary = fullPath + ".tmp-" + Guid.NewGuid().ToString("N");
            File.WriteAllText(temporary, JsonSerializer.Serialize(document, JsonOptions));
            File.Move(temporary, fullPath, true);
            return true;
        }
        catch (Exception error)
        {
            if (temporary is not null)
                try { File.Delete(temporary); } catch { }
            try { AppDiagnostics.Log($"settings snapshot write failed: {error.GetType().Name}"); } catch { }
            return false;
        }
    }

    internal static string Serialize(SettingsSnapshotDocument document) => JsonSerializer.Serialize(document, JsonOptions);

    static object ProfileSettings(ModelProfile? profile)
    {
        profile ??= ModelProfile.FactoryDefaults();
        return new
        {
            profile.ProfileVersion,
            profile.AutomaticContext,
            memoryPolicy = profile.MemoryPolicy,
            profile.Temperature,
            profile.TopP,
            profile.TopK,
            profile.MinP,
            profile.RepeatPenalty,
            profile.FrequencyPenalty,
            profile.PresencePenalty,
            profile.Seed,
            profile.MaxTokens,
            stopSequences = new { count = profile.StopSequences?.Count ?? 0, values = "<redacted>" },
            profile.ContextSize,
            profile.Threads,
            profile.PromptThreads,
            profile.BatchSize,
            profile.MicroBatchSize,
            profile.LoadMode,
            profile.KvCacheTypeK,
            profile.KvCacheTypeV,
            profile.FlashAttentionMode,
            profile.ThinkingEnabled
        };
    }

    static string SafeModelReference(string sourceKind, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "<not selected>";
        if (string.Equals(sourceKind, ModelSourceKind.LocalGguf, StringComparison.OrdinalIgnoreCase))
            return SafeModelFileName(value);
        return string.Equals(sourceKind, ModelSourceKind.OpenAiApi, StringComparison.OrdinalIgnoreCase)
            ? value
            : "<redacted>";
    }

    static string SafeModelFileName(string path)
    {
        try
        {
            var name = Path.GetFileName(path.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar));
            return string.IsNullOrWhiteSpace(name) ? "<configured local model>" : name;
        }
        catch { return "<configured local model>"; }
    }

    static string SafeSettingName(string name)
    {
        string compact = new(name.Where(char.IsLetterOrDigit).ToArray());
        bool sensitive = compact.Contains("secret", StringComparison.OrdinalIgnoreCase) ||
            compact.Contains("password", StringComparison.OrdinalIgnoreCase) ||
            compact.Contains("token", StringComparison.OrdinalIgnoreCase) ||
            compact.Contains("credential", StringComparison.OrdinalIgnoreCase) ||
            compact.Contains("apikey", StringComparison.OrdinalIgnoreCase);
        try { if (Path.IsPathRooted(name)) sensitive = true; } catch { sensitive = true; }
        return sensitive ? "<redacted setting name>" : name;
    }
}

internal sealed record SettingsSnapshotApplication(string Version, string Edition);
internal sealed record SettingsSnapshotDocument(int SchemaVersion, SettingsSnapshotApplication Application,
    DateTimeOffset UpdatedAtUtc, Dictionary<string, object?> Settings);
