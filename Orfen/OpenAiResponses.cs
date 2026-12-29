using System.IO;
using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Orfen;

// Cache annotations are applied to a wire copy only. The conversation and
// token-budget input remain unchanged.
internal sealed class ResponsesPromptCache
{
    string? anchor;
    List<string> recent=[];
    internal void Clear(){anchor=null;recent.Clear();}

    internal JsonArray? Mark(JsonArray original,bool hasVolatileTail=true)
    {
        var input=(JsonArray)original.DeepClone();
        if(input.Count==0)return null;
        var boundaries=new Dictionary<string,int>();
        using var hash=System.Security.Cryptography.IncrementalHash.CreateHash(
            System.Security.Cryptography.HashAlgorithmName.SHA256);
        string? latest=null;
        // The optional last item is the volatile operation registry. Normalize supported
        // stable blocks consistently, including blocks marked on earlier turns.
        for(int i=0;i<input.Count-(hasVolatileTail?1:0);i++)
        {
            if(input[i] is not JsonObject item)continue;
            string? field=null;
            if(item["role"]?.GetValue<string>()=="user")field="content";
            else if(item["type"]?.GetValue<string>()=="function_call_output")field="output";
            bool eligible=field!=null && item[field] is JsonValue value &&
                value.TryGetValue<string>(out _);
            if(eligible)
            {
                string text=item[field!]!.GetValue<string>();
                item[field!]=new JsonArray(new JsonObject{["type"]="input_text",["text"]=text});
            }
            byte[] bytes=JsonSerializer.SerializeToUtf8Bytes(item);
            hash.AppendData(BitConverter.GetBytes(bytes.Length));hash.AppendData(bytes);
            if(eligible)
            {
                latest=Convert.ToHexString(hash.GetCurrentHash());
                boundaries[latest]=i;
            }
        }
        if(latest==null){Clear();return null;}
        if(anchor==null||!boundaries.ContainsKey(anchor))anchor=latest;
        var selected=new[]{anchor}.Concat(recent.Where(boundaries.ContainsKey).TakeLast(2))
            .Append(latest).Distinct().ToArray();
        foreach(string key in selected)
        {
            var item=(JsonObject)input[boundaries[key]]!;
            string field=item["type"]?.GetValue<string>()=="function_call_output"?"output":"content";
            ((JsonObject)((JsonArray)item[field]!)[0]!)["prompt_cache_breakpoint"]=new JsonObject{["mode"]="explicit"};
        }
        recent=selected.Where(k=>k!=anchor).TakeLast(2).ToList();
        return input;
    }
}

sealed partial class OpenAiApiEngine
{
    // Explicit prompt-cache controls are available on GPT-5.6 and later.
    // Keep an exact allowlist until additional model IDs have been verified.
    internal static bool SupportsExplicitCache(string? id)=>id?.Trim().ToLowerInvariant() is
        "gpt-6-sol" or "gpt-6.1-sol" or "gpt-6.2-sol" or "gpt-6.2-astra" or "gpt-6.3-astra";
    readonly ResponsesPromptCache promptCache=new();
    // GPT-5.6 reasoning with function tools and GPT-6 tool calling use Responses.
    // Other existing models retain their transport.
    internal static bool UsesResponses(string? id) => id != null &&
        System.Text.RegularExpressions.Regex.IsMatch(id, @"^(?:gpt-5\.6|gpt-6)(?:[.-]|$)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    bool UseResponses => UsesResponses(model);

    internal static JsonArray ResponsesInput(IReadOnlyList<object> messages)
    {
        var input = new JsonArray();
        foreach (var message in messages)
        {
            var node = JsonSerializer.SerializeToNode(message) as JsonObject
                ?? throw new InvalidOperationException("Invalid conversation message.");
            // Replay the complete output of this step, including encrypted reasoning.
            if (node["_responses_output"] is JsonArray output)
            {
                foreach (var item in output) input.Add(item?.DeepClone());
                continue;
            }
            var role = node["role"]?.GetValue<string>();
            if (role == "tool")
            {
                input.Add(new JsonObject {
                    ["type"] = "function_call_output",
                    ["call_id"] = node["tool_call_id"]?.DeepClone(),
                    ["output"] = node["content"]?.DeepClone() ?? JsonValue.Create("")
                });
                continue;
            }
            if (node["tool_calls"] is JsonArray calls)
            {
                if (!string.IsNullOrEmpty(node["content"]?.GetValue<string>()))
                    input.Add(new JsonObject { ["role"] = role, ["content"] = node["content"]?.DeepClone() });
                foreach (var call in calls)
                {
                    var fn = call!["function"]!;
                    var args = fn["arguments"];
                    input.Add(new JsonObject {
                        ["type"] = "function_call", ["call_id"] = call["id"]?.DeepClone(),
                        ["name"] = fn["name"]?.DeepClone(),
                        ["arguments"] = JsonValue.Create(args is JsonValue ? args.GetValue<string>() : args?.ToJsonString() ?? "{}")
                    });
                }
                continue;
            }
            input.Add(new JsonObject { ["role"] = role, ["content"] = node["content"]?.DeepClone() });
        }
        return input;
    }

    readonly object responsesBudgetLock = new();
    JsonArray? lastResponsesInput, lastResponsesTools;
    int? lastResponsesInputTokens, lastResponsesReasoningTokens;
    JsonArray? lastChatInput, lastChatTools;
    int? lastChatInputTokens;
    string? lastCountRequest;
    int? lastCountValue;

    void ResetResponsesBudget()
    {
        lock (responsesBudgetLock)
        {
            lastResponsesInput = lastResponsesTools = null;
            lastResponsesInputTokens = lastResponsesReasoningTokens = null;
            lastChatInput = lastChatTools = null;
            lastChatInputTokens = null;
            lastCountRequest = null;
            lastCountValue = null;
            workingBaseKey=null;workingBaseTokens=null;
            promptCache.Clear();
        }
    }

    static JsonArray ArrayNode(object? value) => value == null ? new JsonArray() :
        JsonSerializer.SerializeToNode(value) as JsonArray ?? new JsonArray();

    void RememberChatInput(Dictionary<string,object?> request,int? tokens)
    {
        lock(responsesBudgetLock)
        {
            lastChatInput=ArrayNode(request.GetValueOrDefault("messages"));
            lastChatTools=ArrayNode(request.GetValueOrDefault("tools"));
            lastChatInputTokens=tokens;
        }
    }

    string? workingBaseKey;
    int? workingBaseTokens;
    internal bool IsResponses=>UseResponses;
    // Always anchor to the last actual request, never to a previous estimate.
    // A changed suffix (usually the registry) is removed before the new suffix is added.
    internal static InputTokenCount EstimateResponsesTokens(JsonArray input,JsonArray tools,
        JsonArray? previous=null,JsonArray? previousTools=null,int? reported=null,int? reasoning=null)
    {
        static long Item(JsonNode? item)
        {
            if(item==null)return 1;
            var copy=item.DeepClone();
            void Strip(JsonNode? node)
            {
                if(node is JsonObject obj)
                {
                    obj.Remove("encrypted_content");
                    foreach(var child in obj.ToArray())Strip(child.Value);
                }
                else if(node is JsonArray array)foreach(var child in array)Strip(child);
            }
            Strip(copy);
            var options=new JsonSerializerOptions{Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
            return TextTokenEstimate.Count(copy.ToJsonString(options))+4L;
        }
        static bool Reasoning(JsonNode? item)=>item is JsonObject obj&&obj["type"]?.GetValue<string>()=="reasoning";
        static bool Registry(JsonNode? item)=>item is JsonObject obj&&obj["role"]?.GetValue<string>()=="user"&&
            obj["content"] is JsonValue value&&value.TryGetValue<string>(out var text)&&text.StartsWith(AgentHistoryArchive.RegistryHeader,StringComparison.Ordinal);
        long Standalone(){long n=Item(tools);foreach(var item in input)n+=Item(item);return n;}
        if(reported is not int actual||previous==null||previousTools==null||!JsonNode.DeepEquals(tools,previousTools))
            return new(Standalone(),"estimated_text");
        int common=0;
        while(common<Math.Min(input.Count,previous.Count)&&JsonNode.DeepEquals(input[common],previous[common]))common++;
        // Removed reasoning is opaque and its rendered size is unknown.
        if(previous.Skip(common).Any(Reasoning))return new(Standalone(),"estimated_text");
        long count=actual;
        for(int i=common;i<previous.Count;i++)count-=Item(previous[i]);
        for(int i=common;i<input.Count;i++)count+=Item(input[i]);
        if(reasoning is int r && input.Skip(common).Any(Reasoning) &&
            (common==previous.Count || common==previous.Count-1&&Registry(previous[common])))count+=r;
        return count>=0?new(count,"estimated_usage_anchor"):new(Standalone(),"estimated_text");
    }
    internal async Task<(long Count,string Method)> CountWorkingAsync(IReadOnlyList<object> messages,
        IReadOnlyList<object> prefix,IReadOnlyList<object> tools,int limit,CancellationToken token)
    {
        if(messages.Count==0)return (0,"empty");
        var wire=ResponsesInput(messages);
        long estimate=EstimateResponsesTokens(wire,new JsonArray()).Count-EstimateResponsesTokens(new JsonArray(),new JsonArray()).Count;
        string method="estimated_text";
        var baseWire=ResponsesInput(prefix);
        var combined=new JsonArray();
        foreach(var item in baseWire)combined.Add(item?.DeepClone());
        foreach(var item in wire)combined.Add(item?.DeepClone());
        var schemas=ResponsesTools(tools);
        string baseKey=JsonSerializer.Serialize(InputCountRequest(RequireModel(),baseWire,schemas));
        // A retained input usage figure includes instructions and tool schemas.
        // Subtract their separately measured baseline only when it is available.
        if(estimate>=limit*0.8 && (workingBaseKey!=baseKey || !workingBaseTokens.HasValue))
        {
            var baseline=await TryCountResponsesAsync(baseWire,schemas,token);
            workingBaseKey=baseKey;workingBaseTokens=baseline;
        }
        lock(responsesBudgetLock)
        {
            if(prefix.Count>0 && lastResponsesInput!=null && lastResponsesInput.Count>=baseWire.Count &&
                Enumerable.Range(0,baseWire.Count).All(i=>JsonNode.DeepEquals(lastResponsesInput[i],baseWire[i])))
            {
                var anchored=EstimateResponsesTokens(combined,schemas,lastResponsesInput,lastResponsesTools,lastResponsesInputTokens,lastResponsesReasoningTokens);
                long baseline=workingBaseKey==baseKey&&workingBaseTokens is int exactBase?exactBase:
                    EstimateResponsesTokens(baseWire,schemas).Count;
                long delta=anchored.Count-baseline;
                if(anchored.Source=="estimated_usage_anchor" && delta>=0)
                {
                    estimate=delta;method="estimated_usage_anchor";
                }
            }
        }
        if(estimate>=limit*0.8)
        {
            var exact=await TryCountResponsesAsync(wire,new JsonArray(),token);
            if(exact.HasValue)return (exact.Value,"api_input_tokens");
        }
        return (estimate,method);
    }

    internal long EstimateWorkingTokens(IReadOnlyList<object> messages)
    {
        if(messages.Count==0)return 0;
        var input=UseResponses?ResponsesInput(messages):ArrayNode(ChatCompletionsMessages(messages));
        // A standalone estimate has no usage anchor; encrypted reasoning is excluded.
        return EstimateResponsesInput(input,new JsonArray())-EstimateResponsesInput(new JsonArray(),new JsonArray());
    }

    InputTokenCount EstimateChatInput(JsonArray input,JsonArray tools)
    {
        lock(responsesBudgetLock)
            return new(EstimateResponsesInput(input,tools,lastChatInput,lastChatTools,lastChatInputTokens),
                lastChatInputTokens.HasValue ? "estimated_with_usage_anchor_if_prefix_matches" : "estimated_utf8");
    }

    static Dictionary<string,object?> InputCountRequest(string model,JsonArray input,JsonArray tools)
    {
        var body=new Dictionary<string,object?> { ["model"]=model, ["input"]=input };
        if(tools.Count>0)body["tools"]=tools;
        return body;
    }

    async Task<int?> TryCountResponsesAsync(JsonArray input,JsonArray tools,CancellationToken token)
    {
        var body=InputCountRequest(RequireModel(),input,tools);
        string key=JsonSerializer.Serialize(body);
        lock(responsesBudgetLock)if(key==lastCountRequest)return lastCountValue;
        try
        {
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            using var request=new HttpRequestMessage(HttpMethod.Post,"https://api.openai.com/v1/responses/input_tokens");
            request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",ApiKey);
            request.Content=JsonContent.Create(body);
            using var response=await http.SendAsync(request,timeout.Token);
            response.EnsureSuccessStatusCode();
            using var json=JsonDocument.Parse(await response.Content.ReadAsStreamAsync(timeout.Token));
            int count=json.RootElement.GetProperty("input_tokens").GetInt32();
            lock(responsesBudgetLock){lastCountRequest=key;lastCountValue=count;}
            return count;
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested){throw;}
        catch(Exception){return null;}
    }

    internal async Task<int> GetFullHistoryBudgetAsync(IReadOnlyList<object> messages,IReadOnlyList<object> tools,CancellationToken token,bool delivery=false)
    {
        var input=UseResponses?ResponsesInput(messages):ArrayNode(ChatCompletionsMessages(messages));
        var schemas=UseResponses?ResponsesTools(tools):ArrayNode(tools);
        InputTokenCount measurement;
        if(UseResponses)
        {
            lock(responsesBudgetLock)
                measurement=EstimateResponsesTokens(input,schemas,lastResponsesInput,lastResponsesTools,
                    lastResponsesInputTokens,lastResponsesReasoningTokens);
            // Count only when the estimate would reduce the existing generation/delivery budget.
            if((long)ContextSize-measurement.Count-LaboratoryGenerationBudget.CloudReserve<LaboratoryGenerationBudget.MinimumResponse)
            {
                var exact=await TryCountResponsesAsync(input,schemas,token);
                if(exact.HasValue)measurement=new(exact.Value,"prepared_prompt_exact");
            }
        }
        else measurement=EstimateChatInput(input,schemas);
        TaskMonitor.Current?.SetPreparedInput(measurement);
        return LaboratoryGenerationBudget.Output(ContextSize,measurement.Count,LaboratoryGenerationBudget.CloudReserve,delivery?null:Capabilities.MaximumOutput,delivery?0:MaxTokens);
    }

    // The API reports the previous input count. Estimate only the new suffix
    // when the exact wire prefix and tool definitions still match.
    internal static long EstimateResponsesInput(JsonArray input, JsonArray tools,
        JsonArray? previousInput = null, JsonArray? previousTools = null, int? reportedInput = null, int? previousReasoning = null)
    {
        bool anchored = reportedInput.HasValue && previousInput != null && previousTools != null
            && JsonNode.DeepEquals(tools, previousTools) && previousInput.Count <= input.Count;
        if (anchored)
            for (int i = 0; i < previousInput!.Count; i++)
                if (!JsonNode.DeepEquals(input[i], previousInput[i])) { anchored = false; break; }

        static long EstimateItem(JsonNode? item)
        {
            if (item == null) return 4;
            var copy = item.DeepClone();
            void RemoveEncrypted(JsonNode? node)
            {
                if (node is JsonObject obj)
                {
                    obj.Remove("encrypted_content");
                    foreach (var pair in obj.ToArray()) RemoveEncrypted(pair.Value);
                }
                else if (node is JsonArray array) foreach (var child in array) RemoveEncrypted(child);
            }
            RemoveEncrypted(copy);
            var options = new JsonSerializerOptions {
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            };
            // UTF-8 bytes are a conservative estimate, not a tokenizer count.
            return System.Text.Encoding.UTF8.GetByteCount(copy.ToJsonString(options)) + 16L;
        }
        // The last output may carry encrypted reasoning. Its reported token
        // count is a separate estimate of semantic context, never ciphertext bytes.
        bool replayingReasoning = anchored && input.Skip(previousInput!.Count)
            .Any(item => item is JsonObject obj && obj["type"]?.GetValue<string>() == "reasoning");
        long count = anchored ? reportedInput!.Value + (replayingReasoning ? previousReasoning ?? 0 : 0) : EstimateItem(tools);
        for (int i = anchored ? previousInput!.Count : 0; i < input.Count; i++)
            count += EstimateItem(input[i]);
        return count;
    }

    int GetResponsesBudget(IReadOnlyList<object> messages, IReadOnlyList<object> tools)
    {
        var input = ResponsesInput(messages);
        var schemas = ResponsesTools(tools);
        lock (responsesBudgetLock)
        {
            long estimate = EstimateResponsesTokens(input, schemas, lastResponsesInput, lastResponsesTools, lastResponsesInputTokens, lastResponsesReasoningTokens).Count;
            return LaboratoryGenerationBudget.Output(ContextSize,estimate,LaboratoryGenerationBudget.CloudReserve,Capabilities.MaximumOutput,MaxTokens);
        }
    }

    internal static IReadOnlyList<object> ChatCompletionsMessages(IReadOnlyList<object> messages)
    {
        return messages.Select(message =>
        {
            var node = JsonSerializer.SerializeToNode(message) as JsonObject;
            if (node == null || !node.ContainsKey("_responses_output")) return message;
            node.Remove("_responses_output");
            return (object)node;
        }).ToArray();
    }

    internal static JsonArray ResponsesTools(IReadOnlyList<object> tools)
    {
        var result = new JsonArray();
        foreach (var tool in tools)
        {
            var node = JsonSerializer.SerializeToNode(tool)!;
            var fn = node["function"] ?? throw new InvalidOperationException("Unsupported tool schema.");
            result.Add(new JsonObject {
                ["type"] = "function", ["name"] = fn["name"]?.DeepClone(),
                ["description"] = fn["description"]?.DeepClone(),
                ["parameters"] = fn["parameters"]?.DeepClone(), ["strict"] = false
            });
        }
        return result;
    }

    Dictionary<string,object?> ResponsesRequest(IReadOnlyList<object> messages, bool stream)
    {
        var body = new Dictionary<string,object?> {
            ["model"] = RequireModel(), ["input"] = ResponsesInput(messages),
            ["store"] = false, ["stream"] = stream
        };
        if (ReasoningEffort != null) body["reasoning"] = new { effort = ReasoningEffort };
        return body;
    }

    async Task<HttpResponseMessage> SendResponsesAsync(Dictionary<string,object?> body,
        CancellationToken token, bool streaming, ContextSnapshot? snapshot = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "https://api.openai.com/v1/responses");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ApiKey);
        try
        {
            HttpResponseMessage response;
            if (snapshot != null)
                response = await ContextInspector.SendAsync(http, request, body, snapshot, token);
            else
            {
                request.Content = JsonContent.Create(body);
                response = await http.SendAsync(request, streaming ? HttpCompletionOption.ResponseHeadersRead : HttpCompletionOption.ResponseContentRead, token);
            }
            if (!response.IsSuccessStatusCode)
            {
                var detail = await response.Content.ReadAsStringAsync(token);
                var status = response.StatusCode;
                response.Dispose();
                throw new HttpRequestException($"OpenAI API: {(int)status}: {detail[..Math.Min(detail.Length, 1000)]}");
            }
            return response;
        }
        finally { request.Dispose(); }
    }

    internal static string ResponsesFinishReason(JsonElement root)
    {
        string? status=root.TryGetProperty("status",out var s)?s.GetString():null;
        if(status=="completed")return "stop";
        if(status!="incomplete")return status??"unknown";
        string? reason=root.TryGetProperty("incomplete_details",out var details)&&details.ValueKind==JsonValueKind.Object&&
            details.TryGetProperty("reason",out var r)&&r.ValueKind==JsonValueKind.String?r.GetString():null;
        return reason=="max_output_tokens"?"length":"incomplete:"+(reason??"unknown");
    }

    internal static ToolChatResult ParseResponsesResult(JsonElement root,int maxTokens=0)
    {
        var output = root.GetProperty("output");
        var calls = new List<ToolCall>();
        var wireCalls = new List<object>();
        var text = new System.Text.StringBuilder();
        var status = root.TryGetProperty("status", out var st) ? st.GetString() : null;
        string finish=ResponsesFinishReason(root);
        string? incompleteToolName=null;
        var timing=ServerTiming.Parse(root);
        if (status == "failed") throw new HttpRequestException("OpenAI response failed.");
        foreach (var item in output.EnumerateArray())
        {
            var type = item.GetProperty("type").GetString();
            if (type == "message" && item.TryGetProperty("content", out var content))
                foreach (var part in content.EnumerateArray())
                    if (part.TryGetProperty("type", out var pt) && pt.GetString() == "output_text")
                        text.Append(part.GetProperty("text").GetString());
            if (type != "function_call") continue;
            // Never execute partial arguments from an incomplete response.
            if (status != "completed")
            {
                if(finish=="length"&&item.TryGetProperty("name",out var partialName))incompleteToolName=partialName.GetString();
                continue;
            }
            var id = item.GetProperty("call_id").GetString() ?? throw new JsonException("Missing call_id.");
            var name = item.GetProperty("name").GetString() ?? throw new JsonException("Missing function name.");
            var raw = item.GetProperty("arguments").GetString() ?? "{}";
            int callCount=output.EnumerateArray().Count(x=>x.TryGetProperty("type",out var t)&&t.GetString()=="function_call");
            var args=ToolArgumentDiagnostics.Parse(name,callCount,raw,finish,timing.Input,timing.Output,maxTokens);
            calls.Add(new ToolCall(id, name, args));
            wireCalls.Add(new { id, type = "function", function = new { name, arguments = raw } });
        }
        var message = JsonSerializer.SerializeToElement(new {
            role = "assistant", content = text.ToString(), tool_calls = wireCalls,
            _responses_output = output
        });
        return new ToolChatResult(text.ToString(), calls, message, finish, timing.Input, timing.Output) { Timing = timing, IncompleteToolName=incompleteToolName };
    }

    async Task<ToolChatResult> ResponsesToolsAsync(IReadOnlyList<object> messages, IReadOnlyList<object> tools,
        bool required, CancellationToken token, int? maxTokens, ContextSnapshot? snapshot)
    {
        var body = ResponsesRequest(messages, false);
        body["max_output_tokens"] = LaboratoryGenerationBudget.Require(LaboratoryGenerationBudget.Output(int.MaxValue,0,0,Capabilities.MaximumOutput,Math.Min(maxTokens ?? await GetFullHistoryBudgetAsync(messages,tools,token),MaxTokens>0?MaxTokens:int.MaxValue)),maxTokens is > 0 ? (MaxTokens>0?Math.Min(maxTokens.Value,MaxTokens):maxTokens.Value) : MaxTokens);
        if (tools.Count > 0)
        {
            body["tools"] = ResponsesTools(tools);
            body["tool_choice"] = required ? "required" : "auto";
            body["parallel_tool_calls"] = false;
            if(SupportsExplicitCache(model) && messages.Count>0)
            {
                var tail=JsonSerializer.SerializeToElement(messages[^1]);
                bool registryTail=tail.TryGetProperty("role",out var role) && role.GetString()=="user" &&
                    tail.TryGetProperty("content",out var content) && content.ValueKind==JsonValueKind.String &&
                    content.GetString()!.StartsWith(AgentHistoryArchive.RegistryHeader,StringComparison.Ordinal);
                lock(responsesBudgetLock)
                {
                    var marked=promptCache.Mark((JsonArray)body["input"]!,registryTail);
                    if(marked!=null)
                    {
                        body["input"]=marked;
                        body["prompt_cache_options"]=new {mode="explicit",ttl="30m"};
                    }
                }
            }
        }
        using var response = await SendResponsesAsync(body, token, false, snapshot);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(token));
        var result = ParseResponsesResult(json.RootElement,maxTokens??0);
        lock (responsesBudgetLock)
        {
            // Budget anchors use the original logical input, without cache annotations.
            lastResponsesInput = ResponsesInput(messages);
            lastResponsesTools = body.TryGetValue("tools", out var schemas) ? (JsonArray)schemas! : new JsonArray();
            lastResponsesInputTokens = result.PromptTokens;
            lastResponsesReasoningTokens = result.Timing?.ReasoningTokens;
        }
        return result;
    }

    async Task<ChatResult> ResponsesChatAsync(IReadOnlyList<ChatMessage> messages, Action<string> onText, CancellationToken token,Action<bool>? reasoningState=null)
    {
        var body = ResponsesRequest(messages.Cast<object>().ToArray(), true);
        InputTokenCount prepared;
        lock(responsesBudgetLock)
            prepared=EstimateResponsesTokens((JsonArray)body["input"]!,new JsonArray(),lastResponsesInput,lastResponsesTools,
                lastResponsesInputTokens,lastResponsesReasoningTokens);
        if(LaboratoryGenerationBudget.Output(ContextSize,prepared.Count,LaboratoryGenerationBudget.CloudReserve,Capabilities.MaximumOutput,MaxTokens)<LaboratoryGenerationBudget.Minimum(MaxTokens))
        {
            var exact=await TryCountResponsesAsync((JsonArray)body["input"]!,new JsonArray(),token);
            if(exact.HasValue)prepared=new(exact.Value,"prepared_prompt_exact");
        }
        int output=LaboratoryGenerationBudget.Require(LaboratoryGenerationBudget.Output(ContextSize,prepared.Count,LaboratoryGenerationBudget.CloudReserve,Capabilities.MaximumOutput,MaxTokens),MaxTokens);
        body["max_output_tokens"]=output;
        TaskMonitor.Current?.ChatPrepared(prepared,output);
        var clock = Stopwatch.StartNew();
        TimeSpan? first = null;
        string? finish = null;
        ServerTiming? timing = null;
        bool reasoning = false,reasoningActive=false;
        var reasoningText=new LiveApplicationEvents.TextStream("Reasoning");
        using var response = await SendResponsesAsync(body, token, true);
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        using var reader = new StreamReader(stream);
        while (await reader.ReadLineAsync(token) is { } line)
        {
            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
            var data = line[5..].TrimStart();
            if (data == "[DONE]") break;
            using var json = JsonDocument.Parse(data);
            var root = json.RootElement;
            if (!root.TryGetProperty("type", out var kind)) continue;
            switch (kind.GetString())
            {
                case "response.output_text.delta":
                    var text = root.GetProperty("delta").GetString();
                    if (!string.IsNullOrEmpty(text)) { if(reasoningActive){reasoningState?.Invoke(false);reasoningActive=false;}first ??= clock.Elapsed; onText(text); }
                    break;
                case "response.reasoning_summary_text.delta":
                case "response.reasoning_text.delta":
                    if(!reasoning)reasoning=true;if(!reasoningActive){reasoningState?.Invoke(true);reasoningActive=true;}
                    if(root.TryGetProperty("delta",out var delta)&&delta.ValueKind==JsonValueKind.String)reasoningText.Append(delta.GetString());
                    break;
                case "response.completed":
                case "response.incomplete":
                    var result = root.GetProperty("response");
                    timing = ServerTiming.Parse(result);
                    finish = kind.GetString()=="response.completed"?"stop":ResponsesFinishReason(result);
                    reasoning |= timing.ReasoningTokens > 0;
                    break;
                case "response.failed":
                case "error":
                    throw new HttpRequestException("OpenAI streaming response failed.");
            }
        }
        reasoningText.Flush();
        if (finish == null) throw new HttpRequestException("OpenAI stream ended before completion.");
        lock(responsesBudgetLock)
        {
            lastResponsesInput=(JsonArray)body["input"]!;
            lastResponsesTools=new JsonArray();
            lastResponsesInputTokens=timing?.Input;
            lastResponsesReasoningTokens=timing?.ReasoningTokens;
        }
        return new ChatResult(first.HasValue, reasoning, finish, timing?.Input, timing?.Output,
            first, first is { } at ? clock.Elapsed - at : null) { Timing = timing, PreparedInput=prepared };
    }
}
