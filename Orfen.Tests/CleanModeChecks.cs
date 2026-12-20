using System.Net;
using System.Text;
using Orfen;

static class CleanModeChecks
{
    sealed class Tokenizer : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.RequestUri?.AbsolutePath != "/tokenize") throw new InvalidOperationException("Unexpected request");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"tokens\":[1]}", Encoding.UTF8, "application/json")
            });
        }
    }

    public static void CheckLive()
    {
        static void Check(bool value) { if(!value) throw new InvalidOperationException("Clean Mode live check failed"); }
        var prefs=new AppPreferences { CleanMode=true, LaboratoryToolsEnabled=true };
        var restored=System.Text.Json.JsonSerializer.Deserialize<AppPreferences>(System.Text.Json.JsonSerializer.Serialize(prefs))!;
        var policy=new ModelInteractionPolicy(false);
        Check(!new AppPreferences().CleanMode && restored.CleanMode && restored.LaboratoryToolsEnabled);
        policy.CleanMode=restored.CleanMode;
        Check(!policy.UseAgent(restored.LaboratoryToolsEnabled));
        policy.CleanMode=false;
        Check(policy.UseAgent(restored.LaboratoryToolsEnabled));
        Console.WriteLine("Clean Mode live and persistence checks passed.");
    }

    public static async Task Run()
    {
        foreach(var (key,min,max,step) in new (string,double,double,double)[] {
            ("temperature",0,2,0.05),("topP",0,1,0.01),("minP",0,1,0.01),
            ("repeat",0,2,0.01),("frequency",-2,2,0.1),("presence",-2,2,0.1) })
        {
            var range=ControlPanelWindow.GenerationSliderRange(key);
            if(range!=(min,max,step))throw new InvalidOperationException("Slider range: "+key);
        }
        var precise=new ModelProfile { Temperature=0.733, TopP=0.923 };
        if(precise.Validate()!=null)throw new InvalidOperationException("Manual precision rejected");
        static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
        Check(!new AppPreferences().CleanMode, "Clean Mode should default to off");
        var prefs=new AppPreferences { CleanMode=true, LaboratoryToolsEnabled=true };
        var restored=System.Text.Json.JsonSerializer.Deserialize<AppPreferences>(System.Text.Json.JsonSerializer.Serialize(prefs))!;
        Check(restored.CleanMode && restored.LaboratoryToolsEnabled, "Settings round trip");
        var live=new ModelInteractionPolicy(false);
        live.CleanMode=true;
        Check(!live.UseAgent(restored.LaboratoryToolsEnabled), "Clean Mode precedence");
        live.CleanMode=false;
        Check(live.UseAgent(restored.LaboratoryToolsEnabled), "Development preference restored");
        var saved = new[] { new ChatMessage("user", "first"), new ChatMessage("assistant", "reply"),
            new ChatMessage("activity", "internal"), new ChatMessage("system", "old instruction"), new ChatMessage("user", "last") };
        using var http = new HttpClient(new Tokenizer()) { BaseAddress = new Uri("http://localhost") };
        var local = new LlamaServer();
        local.UseDiagnosticClient(http);
        var cloud = new OpenAiApiEngine();
        foreach (bool clean in new[] { true, false })
        foreach (bool history in new[] { true, false })
        {
            var policy = new ModelInteractionPolicy(clean);
            var (common, chat) = policy.UserInstructions("global marker", "chat marker");
            Check(policy.UseAgent(true) == !clean && !policy.UseAgent(false), "Agent route");
            foreach (var feature in Enum.GetValues<OrfenInteractionFeature>())
                Check(policy.Allows(feature) == !clean, "Feature availability");
            var historyMessages = policy.ChatHistory(saved);
            var contexts = new[]
            {
                await local.BuildContextAsync(historyMessages, history, common, chat, CancellationToken.None),
                await cloud.BuildContextAsync(historyMessages, history, common, chat, CancellationToken.None)
            };
            foreach (var messages in contexts)
            {
                Check(messages.Any(m => m.role == "system") == !clean, "System instruction presence");
                Check(messages.Any(m => m.content.Contains("global marker")) == !clean, "Global instructions");
                Check(messages.Any(m => m.content.Contains("chat marker")) == !clean, "Chat instructions");
                Check(messages.Count(m => m.role is "user" or "assistant") == (history ? 3 : 1), "History selection");
                Check(messages.All(m => m.content != "old instruction"), "Historical system messages must be excluded");
                Check(messages.Any(m => m.role == "system" && m.content.Contains("global marker")) == !clean, "Current global instructions");
                Check(messages.Any(m => m.role == "system" && m.content.Contains("chat marker")) == !clean, "Current chat instructions");
                Check(messages.Last().content == "last" && messages.All(m => m.role != "activity"), "History content");
            }
        }
        Console.WriteLine("Clean Mode synthetic checks passed for GGUF and OpenAI context composition.");
    }
}
