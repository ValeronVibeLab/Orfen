namespace Orfen;

/// <summary>Persistent selection of the local or cloud model transport.</summary>
internal static class ModelSourceKind
{
    public const string LocalGguf="local-gguf";
    public const string OpenAiApi="openai-api";
    public const string Both="both";
    internal static string? FromParticipation(bool local,bool api)=> (local,api) switch {(true,true)=>Both,(true,false)=>LocalGguf,(false,true)=>OpenAiApi,_=>null};
    public static string NormalizeMode(string? value)=>string.Equals(value,Both,StringComparison.OrdinalIgnoreCase)?Both:Normalize(value);
    public static string Normalize(string? value)=>string.Equals(value,OpenAiApi,StringComparison.OrdinalIgnoreCase)?OpenAiApi:LocalGguf;
}

internal sealed record ModelSourceOption(string Id,string Title)
{
    public override string ToString()=>Title;
}


internal static class ModelExecutionOrder
{
    internal static readonly string[] CurrentModels=[ModelSourceKind.LocalGguf,ModelSourceKind.OpenAiApi];

    internal static List<string> Normalize(IEnumerable<string>? order,IEnumerable<string> available)
    {
        var roster=available.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var result=new List<string>();
        foreach(var source in order??Array.Empty<string>())
            if(roster.Contains(source,StringComparer.OrdinalIgnoreCase)&&!result.Contains(source,StringComparer.OrdinalIgnoreCase))
                result.Add(roster.First(x=>string.Equals(x,source,StringComparison.OrdinalIgnoreCase)));
        foreach(var source in roster)
            if(!result.Contains(source,StringComparer.OrdinalIgnoreCase))result.Add(source);
        return result;
    }

    internal static bool Move(List<string> order,string source,int direction)
    {
        if(direction is not (-1 or 1))return false;
        int index=order.FindIndex(x=>string.Equals(x,source,StringComparison.OrdinalIgnoreCase));
        int destination=index+direction;
        if(index<0||destination<0||destination>=order.Count)return false;
        (order[index],order[destination])=(order[destination],order[index]);
        return true;
    }

    internal static string[] Participants(IEnumerable<string> order,IEnumerable<string> active)
    {
        var selected=new HashSet<string>(active,StringComparer.OrdinalIgnoreCase);
        return order.Where(selected.Contains).ToArray();
    }
}
