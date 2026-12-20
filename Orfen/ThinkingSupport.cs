using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;

namespace Orfen;

public enum ThinkingSupport { Unknown, Supported, Unsupported }

internal static class ThinkingTemplateProbe
{
    internal static void Apply(Dictionary<string,object> request,bool supported,bool? enabled)
    {
        if(supported&&enabled.HasValue)request["chat_template_kwargs"]=new{enable_thinking=enabled.Value};
    }

    internal static ThinkingSupport Classify(string? template,string? off,string? on)
    {
        if(string.IsNullOrWhiteSpace(template))return ThinkingSupport.Unknown;
        if(!template.Contains("enable_thinking",StringComparison.Ordinal))
            return template.Contains("reasoning_effort",StringComparison.Ordinal)?ThinkingSupport.Unknown:ThinkingSupport.Unsupported;
        if(off==null||on==null||off==on)return ThinkingSupport.Unknown;
        return ThinkingSupport.Supported;
    }

    internal static async Task<ThinkingSupport> DetectAsync(HttpClient client,string? template)
    {
        if(string.IsNullOrWhiteSpace(template)||!template.Contains("enable_thinking",StringComparison.Ordinal))
            return Classify(template,null,null);
        try
        {
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(8));
            async Task<string?> Render(bool enabled)
            {
                using var response=await client.PostAsJsonAsync("/apply-template",new
                {
                    messages=new[]{new{role="user",content="What is 2 + 2?"}},
                    add_generation_prompt=true,chat_template_kwargs=new{enable_thinking=enabled}
                },timeout.Token);
                response.EnsureSuccessStatusCode();
                using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token));
                return json.RootElement.TryGetProperty("prompt",out var prompt)&&prompt.ValueKind==JsonValueKind.String?prompt.GetString():null;
            }
            return Classify(template,await Render(false),await Render(true));
        }
        catch{return ThinkingSupport.Unknown;}
    }
}
