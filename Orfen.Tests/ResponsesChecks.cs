using System.Net;
using System.Text;
using System.Text.Json;
using Orfen;

static class ResponsesChecks
{
    static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    sealed class Handler : HttpMessageHandler
    {
        internal readonly List<(string Path, JsonElement Body)> Requests = [];
        internal readonly Queue<(string Body, string Type)> Replies = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            Requests.Add((request.RequestUri!.AbsolutePath, json.RootElement.Clone()));
            var reply = Replies.Dequeue();
            return new HttpResponseMessage(HttpStatusCode.OK) {
                Content = new StringContent(reply.Body, Encoding.UTF8, reply.Type)
            };
        }
    }

    internal static void ReplayBudget(string path)
    {
        var rows = File.ReadLines(path).Select(line => {
            using var doc = JsonDocument.Parse(line);
            return doc.RootElement.Clone();
        }).ToArray();
        int last = Array.FindLastIndex(rows, r => r.GetProperty("kind").GetString() == "agent-request");
        Check(last >= 0, "missing request");
        var request = rows[last].GetProperty("data");
        var messages = request.GetProperty("messages").EnumerateArray().Select(x => (object)x.Clone()).ToList();
        var tools = request.GetProperty("tools").EnumerateArray().Select(x => (object)x.Clone()).ToArray();
        var response = rows.Skip(last + 1).First(r => r.GetProperty("kind").GetString() == "agent-response").GetProperty("data");
        int reported = response.GetProperty("PromptTokens").GetInt32();
        var previous = OpenAiApiEngine.ResponsesInput(messages);
        var schemas = OpenAiApiEngine.ResponsesTools(tools);
        foreach (var row in rows.Skip(last + 1))
        {
            var kind = row.GetProperty("kind").GetString();
            if (kind == "dialogue-assistant") messages.Add(row.GetProperty("data").Clone());
            if (kind == "dialogue-tool") messages.Add(row.GetProperty("data").GetProperty("message").Clone());
        }
        var input = OpenAiApiEngine.ResponsesInput(messages);
        long estimate = OpenAiApiEngine.EstimateResponsesInput(input, schemas, previous, schemas, reported);
        int oldBytes = JsonSerializer.SerializeToUtf8Bytes(new { messages, tools }).Length;
        Check(128000 - oldBytes - 4096 < 256, "fixture did not reproduce old failure");
        Check(128000 - estimate - 4096 >= 256, "budget still exhausted");
        Console.WriteLine($"Replay passed: reported={reported}, estimated={estimate}, old_bytes={oldBytes}, available={128000-estimate-4096}.");
    }

    internal static async Task Run()
    {
        var cache=new ResponsesPromptCache();
        var initial=System.Text.Json.Nodes.JsonNode.Parse("""[{"role":"user","content":"task"},{"role":"user","content":"volatile"}]""")!.AsArray();
        var marked=cache.Mark(initial)!;
        Check(marked[0]!["content"]![0]!["prompt_cache_breakpoint"]!=null &&
              initial[0]!["content"] is System.Text.Json.Nodes.JsonValue &&
              marked[1]!["content"] is System.Text.Json.Nodes.JsonValue,"stable cache boundary");
        var next=System.Text.Json.Nodes.JsonNode.Parse("""[{"role":"user","content":"task"},{"type":"function_call_output","call_id":"c","output":"result"},{"role":"user","content":"updated"}]""")!.AsArray();
        marked=cache.Mark(next)!;
        Check(marked[0]!["content"]![0]!["prompt_cache_breakpoint"]!=null &&
              marked[1]!["output"]![0]!["prompt_cache_breakpoint"]!=null,"retained and new boundaries");
        cache.Clear();
        marked=cache.Mark(initial,hasVolatileTail:false)!;
        Check(marked[1]!["content"]![0]!["prompt_cache_breakpoint"]!=null,"last stable message cached");
        Check(OpenAiApiEngine.SupportsExplicitCache("gpt-6-sol") &&
              !OpenAiApiEngine.SupportsExplicitCache("unknown"),"cache capability");
        using(var usage=JsonDocument.Parse("""{"usage":{"input_tokens":100,"input_tokens_details":{"cached_tokens":40,"cache_write_tokens":50}}}"""))
        {
            var timing=ServerTiming.Parse(usage.RootElement);
            Check(timing.CacheWriteTokens==50 && timing.OrdinaryInputTokens==10,"cache billing categories");
        }
        var old = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        Environment.SetEnvironmentVariable("OPENAI_API_KEY", "synthetic-test-key");
        try
        {
            var prefix = new System.Text.Json.Nodes.JsonArray();
            var schemas = new System.Text.Json.Nodes.JsonArray();
            var replay = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject {
                ["type"] = "reasoning", ["encrypted_content"] = new string('x', 100000)
            });
            long counted = OpenAiApiEngine.EstimateResponsesInput(replay, schemas, prefix, schemas, 100, 7);
            Check(counted < 1000 && counted >= 107, "ciphertext must not count as text");
            foreach (var sample in new[] {
                "Привет, мир! Повторяем русский текст.",
                "The quick brown fox jumps over the lazy dog.",
                "for (int i = 0; i < 100; i++) { value += i; }",
                "{\"name\":\"пример\",\"items\":[1,true,null]}",
                string.Concat(Enumerable.Repeat("Большой текст code 123. ", 20000)),
                "", "😀"
            })
            {
                int bytes = Encoding.UTF8.GetByteCount(sample);
                var estimate = DeliveryTokenAccounting.Measure(sample, bytes, false);
                Check(estimate.Utf8Bytes == bytes && estimate.EstimatedTokens == bytes && estimate.ExactTokens == null, "estimate accounting");
                var exact = DeliveryTokenAccounting.Measure(sample, 7, true);
                Check(exact.ExactTokens == 7 && exact.EstimatedTokens == null && exact.Method == "llama_server_tokenize", "exact accounting");
                var full = ToolResultDelivery.PrepareTokens(sample, Guid.Empty, bytes, bytes);
                Check(!full.Partial, "full budget");
                if (bytes > 128)
                    Check(ToolResultDelivery.PrepareTokens(sample, Guid.Empty, 0, bytes).Partial, "zero budget");
            }
            Check(DeliveryTokenAccounting.Measure("😀", 4, false).CharacterCount == 1, "Unicode scalar count");
            using var handler = new Handler();
            using var client = new HttpClient(handler);
            var engine = new OpenAiApiEngine(client);
            Check(OpenAiApiEngine.UsesResponses("gpt-6.1-sol"), "Responses routing");
            Check(OpenAiApiEngine.UsesResponses("gpt-5.6-luna"), "GPT-5.6 Luna Responses routing");
            Check(OpenAiApiEngine.UsesResponses("gpt-5.6-luna-2026-02-16"), "GPT-5.6 snapshot Responses routing");
            Check(!OpenAiApiEngine.UsesResponses("gpt-5.5"), "GPT-5.5 keeps Chat Completions routing");
            Check(!OpenAiApiEngine.UsesResponses("gpt-5"), "Chat routing");
            await engine.StartAsync("gpt-6.1-sol", "high");
            var tools = new object[] { new { type = "function", function = new {
                name = "read", description = "Read", parameters = new { type = "object" }
            } } };
            var messages = new List<object> { new { role = "user", content = "Read" } };
            handler.Replies.Enqueue(("{\"status\":\"completed\",\"output\":[{\"type\":\"reasoning\",\"encrypted_content\":\"opaque\"},{\"type\":\"function_call\",\"call_id\":\"c1\",\"name\":\"read\",\"arguments\":\"{}\"}],\"usage\":{\"input_tokens\":12,\"output_tokens\":7,\"input_tokens_details\":{\"cached_tokens\":3},\"output_tokens_details\":{\"reasoning_tokens\":4}}}", "application/json"));
            var first = await engine.ToolChatAsync(messages, tools, false, default, 100);
            Check(first.ToolCalls.Single().Id == "c1", "call id");
            Check(first.Timing?.Cached == 3 && first.Timing.ReasoningTokens == 4, "usage");
            var request = handler.Requests[0];
            Check(request.Path == "/v1/responses" && !request.Body.GetProperty("store").GetBoolean(), "endpoint/store");
            Check(request.Body.GetProperty("reasoning").GetProperty("effort").GetString() == "high", "effort");
            Check(request.Body.GetProperty("tools")[0].GetProperty("name").GetString() == "read", "schema");
            messages.Add(AgentHistoryArchive.ReadableAssistantMessage(first.Message));
            messages.Add(new { role = "tool", tool_call_id = "c1", content = "result" });
            handler.Replies.Enqueue(("{\"status\":\"completed\",\"output\":[{\"type\":\"message\",\"content\":[{\"type\":\"output_text\",\"text\":\"done\"}]}],\"usage\":{\"input_tokens\":20,\"output_tokens\":2}}", "application/json"));
            var second = await engine.ToolChatAsync(messages, tools, false, default, 100);
            var input = handler.Requests[1].Body.GetProperty("input");
            Check(input[1].GetProperty("encrypted_content").GetString() == "opaque", "reasoning replay");
            Check(input[3].GetProperty("call_id").GetString() == "c1" && second.Content == "done", "tool output");
            handler.Replies.Enqueue(("data: {\"type\":\"response.output_text.delta\",\"delta\":\"Hi\"}\n\ndata: {\"type\":\"response.completed\",\"response\":{\"usage\":{\"input_tokens\":2,\"output_tokens\":1}}}\n\n", "text/event-stream"));
            var legacyMessages = OpenAiApiEngine.ChatCompletionsMessages(messages);
            Check(!JsonSerializer.Serialize(legacyMessages).Contains("_responses_output"), "legacy metadata");
            using (var partial = JsonDocument.Parse("""{"status":"incomplete","incomplete_details":{"reason":"max_output_tokens"},"output":[{"type":"function_call","call_id":"c","name":"read","arguments":"{"}]}"""))
            {
                var incomplete = OpenAiApiEngine.ParseResponsesResult(partial.RootElement);
                Check(incomplete.FinishReason == "length" && incomplete.ToolCalls.Count == 0 && incomplete.IncompleteToolName=="read", "incomplete tool");
                Check(LaboratoryToolRecovery.ShouldRetry(true,incomplete.FinishReason,0,incomplete.IncompleteToolName!=null,false,false,256) &&
                    !LaboratoryToolRecovery.ShouldRetry(false,incomplete.FinishReason,0,true,false,false,256),"recovery setting");
            }
            foreach(string reason in new[]{"content_filter","max_messages","reasoning_deadline_exceeded","unknown"})
            {
                using var partial=JsonDocument.Parse(JsonSerializer.Serialize(new{status="incomplete",incomplete_details=new{reason},output=Array.Empty<object>()}));
                Check(OpenAiApiEngine.ParseResponsesResult(partial.RootElement).FinishReason=="incomplete:"+reason,"incomplete reason "+reason);
            }
            using(var missing=JsonDocument.Parse("""{"status":"incomplete","output":[]}"""))
                Check(OpenAiApiEngine.ParseResponsesResult(missing.RootElement).FinishReason=="incomplete:unknown","missing reason");
            using(var invalid=JsonDocument.Parse("""{"status":"completed","output":[{"type":"function_call","call_id":"c","name":"read","arguments":"{"}]}"""))
            {
                try { OpenAiApiEngine.ParseResponsesResult(invalid.RootElement);throw new Exception("Missing argument error"); }
                catch(ToolArgumentParseException error) { Check(error.ToolName=="read"&&error.FinishReason=="stop","Responses argument diagnostic"); }
            }
            var text = new StringBuilder();
            var chat = await engine.ChatAsync([new ChatMessage("user", "Hi")], s => text.Append(s), default);
            Check(text.ToString() == "Hi" && chat.PromptTokens == 2, "stream");
            handler.Replies.Enqueue(("data: {\"type\":\"response.incomplete\",\"response\":{\"status\":\"incomplete\",\"incomplete_details\":{\"reason\":\"content_filter\"},\"usage\":{\"input_tokens\":2,\"output_tokens\":0}}}\n\n", "text/event-stream"));
            var filtered=await engine.ChatAsync([new ChatMessage("user","Hi")],_=>{},default);
            Check(filtered.FinishReason=="incomplete:content_filter","stream incomplete reason");
            await engine.StartAsync("gpt-5.6-luna", "high");
            var gpt56Messages=new List<object>{new{role="user",content="Read"}};
            handler.Replies.Enqueue(("{\"status\":\"completed\",\"output\":[{\"type\":\"reasoning\",\"encrypted_content\":\"gpt56-private-state\"},{\"type\":\"function_call\",\"call_id\":\"g56c1\",\"name\":\"read\",\"arguments\":\"{}\"}],\"usage\":{\"input_tokens\":11,\"output_tokens\":5,\"input_tokens_details\":{\"cached_tokens\":2},\"output_tokens_details\":{\"reasoning_tokens\":3}}}", "application/json"));
            int gpt56FirstIndex=handler.Requests.Count;
            var gpt56First=await engine.ToolChatAsync(gpt56Messages,tools,false,default,100);
            var gpt56FirstRequest=handler.Requests[gpt56FirstIndex];
            Check(gpt56FirstRequest.Path=="/v1/responses" && !gpt56FirstRequest.Body.TryGetProperty("reasoning_effort",out _), "GPT-5.6 tool request uses Responses wire format");
            Check(gpt56FirstRequest.Body.GetProperty("reasoning").GetProperty("effort").GetString()=="high", "GPT-5.6 participant effort preserved");
            Check(gpt56FirstRequest.Body.GetProperty("tools")[0].GetProperty("name").GetString()=="read", "GPT-5.6 Responses tool schema");
            Check(gpt56First.ToolCalls.Single().Id=="g56c1" && gpt56First.Timing?.Cached==2 && gpt56First.Timing.ReasoningTokens==3, "GPT-5.6 tool call and usage");
            gpt56Messages.Add(AgentHistoryArchive.ReadableAssistantMessage(gpt56First.Message));
            gpt56Messages.Add(new{role="tool",tool_call_id="g56c1",content="result"});
            handler.Replies.Enqueue(("{\"status\":\"completed\",\"output\":[{\"type\":\"message\",\"content\":[{\"type\":\"output_text\",\"text\":\"done\"}]}],\"usage\":{\"input_tokens\":20,\"output_tokens\":2}}", "application/json"));
            int gpt56SecondIndex=handler.Requests.Count;
            var gpt56Second=await engine.ToolChatAsync(gpt56Messages,tools,false,default,100);
            var gpt56SecondInput=handler.Requests[gpt56SecondIndex].Body.GetProperty("input");
            Check(gpt56SecondInput[1].GetProperty("encrypted_content").GetString()=="gpt56-private-state", "GPT-5.6 reasoning item replay");
            Check(gpt56SecondInput[2].GetProperty("type").GetString()=="function_call" &&
                gpt56SecondInput[3].GetProperty("type").GetString()=="function_call_output" &&
                gpt56SecondInput[3].GetProperty("call_id").GetString()=="g56c1" && gpt56Second.Content=="done", "GPT-5.6 tool result replay");
            handler.Replies.Enqueue(("data: {\"type\":\"response.output_text.delta\",\"delta\":\"Hi\"}\n\ndata: {\"type\":\"response.completed\",\"response\":{\"usage\":{\"input_tokens\":2,\"output_tokens\":1}}}\n\n", "text/event-stream"));
            var gpt56ChatText=new StringBuilder();
            int gpt56ChatIndex=handler.Requests.Count;
            await engine.ChatAsync([new ChatMessage("user","Hi")],text=>{gpt56ChatText.Append(text);},default);
            var gpt56ChatRequest=handler.Requests[gpt56ChatIndex];
            Check(gpt56ChatText.ToString()=="Hi" && gpt56ChatRequest.Path=="/v1/responses" &&
                gpt56ChatRequest.Body.GetProperty("reasoning").GetProperty("effort").GetString()=="high", "GPT-5.6 ordinary chat uses Responses and keeps participant effort");
            using var defaultHandler=new Handler();
            using var defaultClient=new HttpClient(defaultHandler);
            var defaultEngine=new OpenAiApiEngine(defaultClient);
            await defaultEngine.StartAsync("gpt-5.6-luna");
            defaultHandler.Replies.Enqueue(("{\"status\":\"completed\",\"output\":[{\"type\":\"message\",\"content\":[{\"type\":\"output_text\",\"text\":\"ok\"}]}],\"usage\":{\"input_tokens\":2,\"output_tokens\":1}}", "application/json"));
            await defaultEngine.ToolChatAsync([new{role="user",content="Hi"}],tools,false,default,100);
            Check(!defaultHandler.Requests[0].Body.TryGetProperty("reasoning",out _), "unset GPT-5.6 effort remains unset");
            await engine.StartAsync("gpt-5", "low");
            handler.Replies.Enqueue(("{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"ok\"},\"finish_reason\":\"stop\"}],\"usage\":{\"prompt_tokens\":4,\"completion_tokens\":2}}", "application/json"));
            var legacy = await engine.ToolChatAsync([new { role = "user", content = "Hi" }], [], false, default, 100);
            Check(handler.Requests.Last().Path == "/v1/chat/completions" && legacy.Content == "ok", "legacy");
            handler.Replies.Enqueue(("""{"choices":[{"message":{"role":"assistant","tool_calls":[{"id":"c","function":{"name":"read","arguments":"{"}}]},"finish_reason":"length"}]}""","application/json"));
            var cut=await engine.ToolChatAsync([new{role="user",content="Hi"}],[],false,default,100);
            Check(cut.ToolCalls.Count==0&&cut.IncompleteToolName=="read"&&cut.FinishReason=="length","chat incomplete call");
            handler.Replies.Enqueue(("""{"choices":[{"message":{"role":"assistant","tool_calls":[{"id":"c","function":{"name":"read","arguments":"{"}}]},"finish_reason":"tool_calls"}]}""","application/json"));
            try { await engine.ToolChatAsync([new{role="user",content="Hi"}],[],false,default,100);throw new Exception("Missing chat argument error"); }
            catch(ToolArgumentParseException error) { Check(error.ToolName=="read"&&error.FinishReason=="tool_calls","chat argument diagnostic"); }
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            try { await engine.ChatAsync([new ChatMessage("user", "Hi")], _ => {}, cancelled.Token); throw new Exception("Cancellation missing"); }
            catch (OperationCanceledException) { }
            Console.WriteLine("Responses synthetic checks passed.");
        }
        finally { Environment.SetEnvironmentVariable("OPENAI_API_KEY", old); }
    }
}
