namespace Orfen;

/// <summary>Persistent selection of the local or cloud model transport.</summary>
internal static class ModelSourceKind
{
    public const string LocalGguf="local-gguf";
    public const string OpenAiApi="openai-api";
    public static string Normalize(string? value)=>string.Equals(value,OpenAiApi,StringComparison.OrdinalIgnoreCase)?OpenAiApi:LocalGguf;
}

internal sealed record ModelSourceOption(string Id,string Title)
{
    public override string ToString()=>Title;
}
