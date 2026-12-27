using System.Text.Json;
using System.Text.Json.Serialization;

namespace Orfen;

public sealed class ResponseProcessingPreferences
{
    public bool RemoveMarkdown { get; set; } = true;
    public bool RemoveEmoji { get; set; } = false;
    // Retain legacy and future fields when a profile is saved by either edition.
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalSettings { get; set; }
}
