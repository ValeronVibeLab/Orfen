using System.Net;
using System.Text;
using System.Text.Json;
using Orfen;

static class ContextWireEquivalenceChecks
{
    sealed class Capture : HttpMessageHandler
    {
        internal readonly List<string> Bodies=[];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            var raw=await request.Content!.ReadAsStringAsync(token);
            if(request.RequestUri!.AbsolutePath=="/apply-template")return new(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(new{prompt=raw}),Encoding.UTF8,"application/json")};
            if(request.RequestUri.AbsolutePath=="/tokenize")return new(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(new{tokens=Enumerable.Repeat(1,raw.Length/4).ToArray()}),Encoding.UTF8,"application/json")};
            Bodies.Add(raw);
            var reply=request.RequestUri!.AbsolutePath.Contains("responses")
                ?"{\"status\":\"completed\",\"output\":[],\"usage\":{\"input_tokens\":60,\"output_tokens\":1}}"
                :"{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"ok\"},\"finish_reason\":\"stop\"}],\"usage\":{\"prompt_tokens\":60,\"completion_tokens\":1}}";
            return new(HttpStatusCode.OK){Content=new StringContent(reply,Encoding.UTF8,"application/json")};
        }
    }
    internal static async Task Run(string before,string after,Action<bool,string> check)
    {
        var oldKey=Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        try
        {
            Environment.SetEnvironmentVariable("OPENAI_API_KEY","synthetic-only");
            foreach(bool cloud in new[]{false,true})
            {
                async Task<(string[] Bodies,int[] Budgets)> Send(string instruction)
                {
                    using var handler=new Capture();using var client=new HttpClient(handler){BaseAddress=new Uri("http://localhost")};
                    var engine=new HybridModelEngine(null,client);
                    if(cloud){await engine.ConnectCloudAsync("gpt-6-sol");engine.SelectTransport(ModelSourceKind.OpenAiApi);}
                    else engine.UseDiagnosticClient(client);
                    object[] tools=[AgentHistoryArchive.Definition()];
                    object[] messages=[new{role="system",content=instruction},new{role="user",content="task"},new{role="assistant",content=(string?)null,tool_calls=new[]{new{id="c1",type="function",function=new{name="history_search",arguments="{}"}}}},new{role="tool",tool_call_id="c1",content="result"},new{role="user",content="continue"}];
                    int first=await engine.GetFullHistoryBudgetAsync(messages,tools,CancellationToken.None);
                    await engine.ToolChatAsync(messages,tools,false,CancellationToken.None,first);
                    int second=await engine.GetFullHistoryBudgetAsync(messages,tools,CancellationToken.None);
                    await engine.ToolChatAsync(messages,tools,false,CancellationToken.None,second);
                    return (handler.Bodies.ToArray(),[first,second]);
                }
                var previous=await Send(before);var current=await Send(after);
                check(previous.Bodies.Length==2&&current.Bodies.SequenceEqual(previous.Bodies)&&current.Budgets.SequenceEqual(previous.Budgets),cloud?"Responses wire request or budget changed":"GGUF wire request or budget changed");
                using var body=JsonDocument.Parse(current.Bodies[1]);
                check(body.RootElement.TryGetProperty(cloud?"input":"messages",out _)&&body.RootElement.TryGetProperty("tools",out _)&&body.RootElement.TryGetProperty(cloud?"max_output_tokens":"max_tokens",out _),"wire fields missing");
                if(cloud)check(body.RootElement.TryGetProperty("prompt_cache_options",out _)&&current.Bodies[1].Contains("prompt_cache_breakpoint"),"cache boundary not exercised");
            }
        }
        finally{Environment.SetEnvironmentVariable("OPENAI_API_KEY",oldKey);}
    }
}
