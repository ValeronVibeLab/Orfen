using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Orfen;

internal static class ThinkingChecks
{
    sealed class Templates : HttpMessageHandler
    {
        public readonly List<bool> Flags=[];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            using var json=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            bool flag=json.RootElement.GetProperty("chat_template_kwargs").GetProperty("enable_thinking").GetBoolean();
            Flags.Add(flag);
            return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(new{prompt=flag?"on":"off"}),Encoding.UTF8,"application/json")};
        }
    }
    sealed class Completions : HttpMessageHandler
    {
        public readonly List<(bool Stream,bool? Flag)> Requests=[];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            using var json=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            var root=json.RootElement;
            bool stream=root.GetProperty("stream").GetBoolean();
            bool? flag=root.TryGetProperty("chat_template_kwargs",out var kwargs)?kwargs.GetProperty("enable_thinking").GetBoolean():null;
            Requests.Add((stream,flag));
            string body=stream
                ?"data: {\"choices\":[{\"delta\":{\"content\":\"ok\"},\"finish_reason\":\"stop\"}]}\n\ndata: [DONE]\n"
                :"{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"ok\"},\"finish_reason\":\"stop\"}]}";
            return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(body,Encoding.UTF8,stream?"text/event-stream":"application/json")};
        }
    }
    static void Check(bool condition){if(!condition)throw new Exception("Reasoning control check failed");}
    internal static void Unit()
    {
        OpenAiRequestChecks.Run();
        Check(ThinkingTemplateProbe.Classify(null,null,null)==ThinkingSupport.Unknown);
        Check(ThinkingTemplateProbe.Classify("plain template",null,null)==ThinkingSupport.Unsupported);
        Check(ThinkingTemplateProbe.Classify("reasoning_effort",null,null)==ThinkingSupport.Unknown);
        Check(ThinkingTemplateProbe.Classify("enable_thinking","same","same")==ThinkingSupport.Unknown);
        using var handler=new Templates();using var client=new HttpClient(handler){BaseAddress=new Uri("http://localhost")};
        Check(ThinkingTemplateProbe.DetectAsync(client,"enable_thinking").GetAwaiter().GetResult()==ThinkingSupport.Supported);
        Check(handler.Flags.SequenceEqual(new[]{false,true}));
        foreach(bool enabled in new[]{false,true})
        {
            var profile=new ModelProfile{ThinkingEnabled=enabled};
            var restored=JsonSerializer.Deserialize<ModelProfile>(JsonSerializer.Serialize(profile.Copy()))!;
            Check(restored.ThinkingEnabled==enabled&&profile.SameLoadSettings(restored));
            var request=LlamaServer.CreateRequest(Array.Empty<ChatMessage>(),true,enabled,restored);
            using var json=JsonDocument.Parse(JsonSerializer.Serialize(request));
            Check(json.RootElement.GetProperty("chat_template_kwargs").GetProperty("enable_thinking").GetBoolean()==enabled);
            var unsupported=LlamaServer.CreateRequest(Array.Empty<ChatMessage>(),false,enabled,restored);
            Check(!unsupported.ContainsKey("chat_template_kwargs"));
            var tools=new Dictionary<string,object>();ThinkingTemplateProbe.Apply(tools,true,enabled);
            using var toolJson=JsonDocument.Parse(JsonSerializer.Serialize(tools));
            Check(toolJson.RootElement.GetProperty("chat_template_kwargs").GetProperty("enable_thinking").GetBoolean()==enabled);
        }
        using var completions=new Completions();
        using var completionClient=new HttpClient(completions){BaseAddress=new Uri("http://localhost")};
        var engine=new LlamaServer();
        engine.UseDiagnosticClient(completionClient);
        typeof(LlamaServer).GetProperty("ThinkingSupport")!.SetValue(engine,ThinkingSupport.Supported);
        foreach(bool enabled in new[]{false,true})
        {
            engine.UpdateGenerationSettings(new ModelProfile{ThinkingEnabled=enabled});
            string output="";
            var chat=engine.ChatAsync(Array.Empty<ChatMessage>(),enabled,t=>output+=t,null,CancellationToken.None).GetAwaiter().GetResult();
            var agent=engine.ToolChatAsync(Array.Empty<object>(),Array.Empty<object>(),false,CancellationToken.None).GetAwaiter().GetResult();
            Check(chat.HasContent&&output=="ok"&&agent.Content=="ok");
            Check(completions.Requests.TakeLast(2).SequenceEqual(new[]{(true,(bool?)enabled),(false,(bool?)enabled)}));
        }
        Check(new ModelProfile().ThinkingEnabled==null&&ModelProfile.FactoryDefaults().ThinkingEnabled==false);
        var auto=new ModelProfile();
        Check(auto.Temperature==0.7);
        var autoRequest=LlamaServer.CreateRequest(Array.Empty<ChatMessage>(),true,auto.ThinkingEnabled,auto);
        Check(!autoRequest.ContainsKey("chat_template_kwargs"));
        var autoTools=new Dictionary<string,object>();ThinkingTemplateProbe.Apply(autoTools,true,auto.ThinkingEnabled);
        Check(!autoTools.ContainsKey("chat_template_kwargs"));
    }
}

internal static class OpenAiRequestChecks
{
    sealed class Capture : HttpMessageHandler
    {
        internal readonly List<JsonElement> Requests=[];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            if(request.RequestUri?.AbsoluteUri!="https://api.openai.com/v1/chat/completions")throw new Exception("Unexpected endpoint");
            using var json=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            Requests.Add(json.RootElement.Clone());
            bool stream=json.RootElement.GetProperty("stream").GetBoolean();
            string body=stream
                ? "data: {\"choices\":[{\"delta\":{\"content\":\"ok\"}}]}\n\ndata: [DONE]\n"
                : "{\"choices\":[{\"message\":{\"content\":\"ok\"},\"finish_reason\":\"stop\"}]}";
            return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(body,Encoding.UTF8,stream?"text/event-stream":"application/json")};
        }
    }
    internal static void Run()
    {
        var old=Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        Environment.SetEnvironmentVariable("OPENAI_API_KEY","test-only");
        try
        {
            using var capture=new Capture();
            using var http=new HttpClient(capture);
            var engine=new OpenAiApiEngine(http);
            var token=CancellationToken.None;
            var tools=new object[]{new{type="function",function=new{name="list_files",parameters=new{type="object",properties=new{}}}}};
            foreach(var model in new[]{"gpt-4.1","gpt-5.1"})
            {
                engine.StartAsync(model,"high").GetAwaiter().GetResult();
                engine.ChatAsync([new ChatMessage("user","hello")],_=>{},token).GetAwaiter().GetResult();
                foreach(var access in new[]{"workspace restricted","full access"})
                    engine.ToolChatAsync([new{role="system",content=access},new{role="user",content="list files"}],tools,false,token,1024).GetAwaiter().GetResult();
                foreach(var request in capture.Requests.TakeLast(3))
                {
                    if(request.TryGetProperty("reasoning_effort",out var effort)!=(model=="gpt-5.1"))throw new Exception("Reasoning parameter presence");
                    if(model=="gpt-5.1"&&effort.GetString()!="high")throw new Exception("Reasoning parameter value");
                    foreach(var name in new[]{"temperature","top_k","min_p","seed"})
                        if(request.TryGetProperty(name,out _))throw new Exception("Unexpected parameter: "+name);
                }
                if(capture.Requests[^3].GetProperty("stream").GetBoolean()!=true||
                   capture.Requests[^2].GetProperty("stream").GetBoolean()||
                   !capture.Requests[^1].TryGetProperty("tools",out _))throw new Exception("Request mode mismatch");
            }
            engine.StartAsync("gpt-5.1").GetAwaiter().GetResult();
            engine.ToolChatAsync([],[],false,token,1024).GetAwaiter().GetResult();
            if(capture.Requests[^1].TryGetProperty("reasoning_effort",out _)||capture.Requests[^1].TryGetProperty("tools",out _))
                throw new Exception("Default fields must be omitted");
        }
        finally{Environment.SetEnvironmentVariable("OPENAI_API_KEY",old);}
    }
}
