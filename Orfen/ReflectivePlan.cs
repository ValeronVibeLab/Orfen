using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Encodings.Web;

namespace Orfen;

public sealed class ReflectivePlan
{
    public MemoryModuleOptions? Modules {get;set;}
    internal IReadOnlyDictionary<string,string>? InstructionTemplates {get;set;}
    static readonly JsonSerializerOptions Relaxed=new(){Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
    public string MemoryRead(JsonElement args)
    {
        if(Modules?.WorkingMemory!=true)return "ERROR: working memory is disabled";
        string? section=args.TryGetProperty("section",out var sec)?sec.GetString():null;
        string? id=args.TryGetProperty("id",out var key)?key.GetString():null;
        if(section==null)return EncodeRead(ModelDocument())??"{}";
        if(!Modules.Sections.GetValueOrDefault(section))return "ERROR: section is disabled";
        string storage=section.ToLowerInvariant().Replace(' ','_');
        if(storage=="next_action")return EncodeRead(Document?[storage])??"null";
        if(Document?[storage] is not JsonArray entries)return "[]";
        return EncodeRead(id==null?entries:entries.FirstOrDefault(e=>e?["id"]?.ToString()==id))??"null";
    }
    // Project only exact duplicate text fields out of tool responses. The stored
    // document and its revision history remain unchanged.
    static string? EncodeRead(JsonNode? node)
    {
        if(node==null)return null;
        var copy=node.DeepClone();
        void Compact(JsonNode? item)
        {
            if(item is JsonArray array){foreach(var child in array)Compact(child);return;}
            if(item is not JsonObject obj)return;
            if(obj["id"] is JsonValue && obj["description"] is JsonValue description &&
                obj["detailed_analysis"] is JsonValue detail &&
                description.TryGetValue<string>(out var text) &&
                detail.TryGetValue<string>(out var analysis) && text==analysis)
                obj.Remove("detailed_analysis");
            foreach(var child in obj.ToArray())Compact(child.Value);
        }
        Compact(copy);
        return copy.ToJsonString(Relaxed);
    }
    public string MemoryWrite(JsonElement args)
    {
        if(Modules?.WorkingMemory!=true)return "ERROR: working memory is disabled";
        string section=args.TryGetProperty("section",out var sec)&&sec.ValueKind==JsonValueKind.String?sec.GetString()??"Project":"Project";
        string? id=args.TryGetProperty("id",out var key)&&key.ValueKind==JsonValueKind.String?key.GetString():null;
        string? field=args.TryGetProperty("field",out var f)&&f.ValueKind==JsonValueKind.String?f.GetString():null;
        if(!Modules.Sections.GetValueOrDefault(section))return "ERROR: section is disabled or unknown";
        if(!string.IsNullOrEmpty(field)&&field=="id")return "ERROR: id cannot be changed";
        bool hasText=args.TryGetProperty("text",out var text)&&text.ValueKind==JsonValueKind.String;
        bool hasValue=args.TryGetProperty("value",out var value);
        if(!hasText&&(string.IsNullOrWhiteSpace(field)||!hasValue))return "ERROR: provide text or field and value";
        id=string.IsNullOrWhiteSpace(id)?Guid.NewGuid().ToString("N"):id;
        string storage=section.ToLowerInvariant().Replace(' ','_');
        var copy=Document?.DeepClone().AsObject()??new JsonObject();
        // Enabled structured sections must exist when Accept validates the document.
        foreach (var required in new[] { "Progress", "Completion Criteria" })
            if (Modules.Sections.GetValueOrDefault(required))
                copy[required.ToLowerInvariant().Replace(' ','_')] ??= new JsonArray();
        if(storage=="next_action")
        {
            if(!hasText)return "ERROR: Next Action requires text";
            if(copy[storage]?.ToString()==text.GetString())return Encode(new{status="unchanged",id="next_action",section});
            copy[storage]=text.GetString();
            try{Accept(copy.ToJsonString(Relaxed));}catch(FormatException error){return "ERROR: "+error.Message;}
            return Encode(new{status="updated",id="next_action",section});
        }
        if(copy[storage] is not JsonArray)copy[storage]=new JsonArray();
        var entries=copy[storage]!.AsArray();
        var before=copy.ToJsonString(Relaxed);
        var entry=entries.FirstOrDefault(e=>e?["id"]?.ToString()==id) as JsonObject;
        bool created=entry==null;
        if(entry==null){entry=new JsonObject{["id"]=id};entries.Add(entry);}
        if(hasText)entry["description"]=text.GetString();
        if(created&&!hasText&&hasValue)entry["description"]=value.ValueKind==JsonValueKind.String?value.GetString():value.GetRawText();
        if(hasValue&&field!=null)
        {
            entry[field]=JsonNode.Parse(value.GetRawText());
        }
        if(storage=="progress"&&entry["status"]==null)entry["status"]="Pending";
        if(storage=="completion_criteria"&&entry["status"]==null)entry["status"]="Pending";
        if(copy.ToJsonString(Relaxed)==before)return Encode(new{status="unchanged",id,section});
        try{Accept(copy.ToJsonString(Relaxed));}
        catch(FormatException error){return "ERROR: "+error.Message;}
        return Encode(new{status=created?"created":"updated",id,section});
    }
    public static IReadOnlyList<object> MemoryTools()=>new object[]{
        new{type="function",function=new{name="memory_read",description="Читает рабочую память активной задачи или указанной задачи этого чата, целиком, по разделу или записи.",parameters=new{type="object",properties=new{section=new{type="string",description="Project, Tools, Progress или Completion Criteria."},id=new{type="string"},task_id=new{type="string",description="Optional task ID in the current chat."}},additionalProperties=false}}},
        new{type="function",function=new{name="memory_write",description="По необходимости создаёт или обновляет запись активной задачи в разделе рабочей памяти: Project, Tools, Progress или Completion Criteria. Укажи section, необязательный id, затем text или field и value. По умолчанию Project.",parameters=new{type="object",properties=new{section=new{type="string",description="Project — существенные сведения о проекте; Tools — полезные особенности применения инструментов, не журнал вызовов; Progress — актуальное состояние задачи (status: Pending, InProgress, Completed, Failed, Blocked); Completion Criteria — требования и условия завершения (status: Pending, Verified, Blocked; для Blocked нужен reason)."},id=new{type="string"},text=new{type="string"},field=new{type="string"},value=new{}},additionalProperties=false}}}
    };
    public string Plan {get;private set;}="";
    JsonObject ModelDocument()
    {
        var copy=Document?.DeepClone().AsObject()??new JsonObject();
        copy.Remove("operational");
        return copy;
    }
    internal string ModelPlan=>string.IsNullOrEmpty(Plan)?"":ModelDocument().ToJsonString(Relaxed);
    public int Version {get;private set;}
    public int WorkOperations {get;set;}
    public int Iterations {get;set;}
    public int Cycle {get;set;}=1;
    public string? Candidate {get;set;}
    public List<object> CycleHistory {get;}=[];
    public List<object> AllHistory {get;}=[];
    public List<List<object>> Groups {get;}=[];
    public List<object> RecentHistory(int count)=>Groups.TakeLast(Math.Max(1,count)).SelectMany(x=>x).ToList();
    public string WorkPrompt(bool read=true,bool write=true,bool automatic=true)
    {
        var text=EditableInstructions.Resolve(InstructionTemplates,"agent_work",EditableInstructions.Work);
        if(Modules?.WorkingMemory==true&&read)text+=" Общая рабочая память доступна через memory_read.";
        if(Modules?.WorkingMemory==true&&write)text+=" Для записи доступен memory_write.";
        if(automatic&&write)text+=" Сохраняй только сведения, которые имеют существенную ценность для дальнейшей работы. Запись в память не является обязательной частью выполнения каждого запроса. Не сохраняй повторно уже известную информацию и сведения, не имеющие дальнейшей практической ценности.";
        if(Modules?.HistorySearch==true)text+=" Предыдущие действия доступны через history_search.";
        if(Modules?.RepetitionControl==true)text+=" Перед повтором действия проверь его предыдущий результат.";
        return text;
    }
    public string AnalysisPrompt(string phase="initial_analysis")
    {
        if(Modules==null)return AnalysisInstruction;
        var enabled=Modules.Sections.Where(x=>x.Value).Select(x=>x.Key.ToLowerInvariant().Replace(' ','_')).ToArray();
        string instruction=EditableInstructions.FollowedBySpace(EditableInstructions.Resolve(InstructionTemplates,phase,EditableInstructions.Analysis))+"Верни полный JSON документ с включёнными разделами: "+string.Join(", ",enabled)+". Каждый раздел, кроме next_action, представляет собой массив записей с устойчивыми id и непустыми description. Сохраняй действующие записи и исправляй их по подтверждённым результатам. Не включай отключённые разделы. ";
        if(Modules.TaskProgress)instruction+="Для progress используй status Pending, InProgress, Completed, Failed или Blocked, result и номер operation при наличии. ";
        if(Modules.CompletionCriteria)instruction+="Для completion_criteria используй status Pending, Verified или Blocked и reason для блокировки. ";
        if(Modules.VerifyEvidence)instruction+="Verified требует evidence с номерами успешных операций из evidence_index. ";
        if(Modules.StateTracking)instruction+="Для объектов сохраняй initial, current и revisions при подтверждённых изменениях. ";
        instruction+="Сохраняй стабильные id. Не утверждай неподтверждённое. Верни только JSON.";
        return instruction;
    }
    public bool Pending {get;set;}=true;
    public List<object> LastGroup {get;set;}=[];
    readonly List<JsonElement> messages=[];
    readonly Dictionary<int,bool> evidence=[];
    public JsonObject? Document {get;private set;}
    public object Evidence()=>evidence.Select(x=>new{id=x.Key,success=x.Value}).ToArray();
    public int RecordOperation(bool success){int id=evidence.Count+1;evidence[id]=success;return id;}
    public void RecordMessage(object message)=>messages.Add(JsonSerializer.SerializeToElement(message));
    static JsonElement MessageForModel(JsonElement message)
    {
        // Keep the stored transport message intact. History search returns a readable view.
        var copy=JsonNode.Parse(message.GetRawText());
        void RemoveTransportFields(JsonNode? node)
        {
            if(node is JsonObject obj)
            {
                obj.Remove("_responses_output");
                obj.Remove("encrypted_content");
                foreach(var child in obj.ToArray())RemoveTransportFields(child.Value);
            }
            else if(node is JsonArray array)foreach(var child in array)RemoveTransportFields(child);
        }
        RemoveTransportFields(copy);
        return JsonSerializer.SerializeToElement(copy);
    }
    public string ReadMessages(JsonElement args)=>ReadMessages(args,null);
    internal string ReadMessages(JsonElement args,IReadOnlyList<TaskMemorySession.ProtectedTaskMessage>? protectedMessages)
    {
        string? query=args.TryGetProperty("query",out var queryValue)&&queryValue.ValueKind==JsonValueKind.String?queryValue.GetString():null;
        bool recent=args.TryGetProperty("recent",out var recentValue)&&recentValue.ValueKind==JsonValueKind.True;
        if(query?.Length>1000)return "ERROR: query is too long";
        int limit=args.TryGetProperty("limit",out var b)&&b.TryGetInt32(out int l)?Math.Clamp(l,1,20):5;
        var all=new List<JsonElement>();var seenIds=new HashSet<Guid>();var seenContent=new HashSet<string>(StringComparer.Ordinal);
        if(protectedMessages!=null)
            foreach(var item in protectedMessages)
            {
                string key=item.Role+"\n"+item.Content;
                if(item.MessageId!=Guid.Empty&&!seenIds.Add(item.MessageId)||!seenContent.Add(key))continue;
                all.Add(JsonSerializer.SerializeToElement(new{ id=item.MessageId,role=item.Role,content=item.Content,
                    participant_id=item.ParticipantId,model=item.ModelName,protected_task_context=true }));
            }
        foreach(var item in messages)
        {
            Guid? id=item.TryGetProperty("Id",out var idValue)&&idValue.TryGetGuid(out var parsedId)?parsedId:
                item.TryGetProperty("id",out idValue)&&idValue.TryGetGuid(out parsedId)?parsedId:null;
            string role=item.TryGetProperty("role",out var roleValue)?roleValue.GetString()??"unknown":"unknown";
            string content=item.TryGetProperty("content",out var contentValue)?contentValue.ValueKind==JsonValueKind.String?contentValue.GetString()??"":contentValue.GetRawText():item.GetRawText();
            if(id is Guid messageId&&!seenIds.Add(messageId)||!seenContent.Add(role+"\n"+content))continue;
            all.Add(item);
        }
        IEnumerable<JsonElement> selected=all;
        if(!string.IsNullOrWhiteSpace(query))selected=selected.Where(item=>item.GetRawText().Contains(query,StringComparison.OrdinalIgnoreCase));
        if(recent)selected=selected.TakeLast(limit);
        var matches=selected.ToArray();
        int start=args.TryGetProperty("message_start",out var a)&&a.TryGetInt32(out int n)?Math.Clamp(n,1,matches.Length+1):1;
        var page=matches.Skip(start-1).Take(limit).Select((m,i)=>new{number=start+i,message=CompactMessage(MessageForModel(m))}).ToArray();
        return Encode(new{messages=page,total=matches.Length,next_start=start+page.Length<=matches.Length?(int?)(start+page.Length):null,
            query=string.IsNullOrWhiteSpace(query)?null:query,recent});
    }
    static JsonElement CompactMessage(JsonElement message)
    {
        if(!message.TryGetProperty("content",out var content)||content.ValueKind!=JsonValueKind.String)return message;
        string text=content.GetString()??string.Empty;
        if(text.StartsWith("[Prior participant actions;",StringComparison.Ordinal)&&text.Length>768)
            return JsonSerializer.SerializeToElement(new{role="user",content=text[..768]+"… Full operation results are available through history_search scope=operations."});
        return message;
    }
    public void Accept(string plan)
    {
        JsonObject next;try{next=JsonNode.Parse(plan) as JsonObject??throw new FormatException("Plan must be a JSON object.");}catch(JsonException e){throw new FormatException("Invalid plan JSON.",e);}
        if(Document!=null)
            foreach(var priorSection in Document)
            {
                if(priorSection.Value is not JsonArray oldEntries)continue;
                if(next[priorSection.Key] is not JsonArray newEntries){next[priorSection.Key]=oldEntries.DeepClone();continue;}
                foreach(var oldEntry in oldEntries.OfType<JsonObject>())
                {
                    string? id=oldEntry["id"]?.ToString();
                    if(id==null)continue;
                    var updated=newEntries.OfType<JsonObject>().FirstOrDefault(e=>e["id"]?.ToString()==id);
                    if(updated==null){newEntries.Add(oldEntry.DeepClone());continue;}
                    foreach(var property in oldEntry)
                        if(updated[property.Key]==null)updated[property.Key]=property.Value?.DeepClone();

                }
            }
        if(Modules!=null)
            foreach(var section in Modules.Sections.Where(x=>x.Value).Select(x=>x.Key.ToLowerInvariant().Replace(' ','_')).Where(x=>x is not ("knowledge" or "progress" or "completion_criteria" or "next_action")))
            {
                if(next[section]==null)next[section]=new JsonArray();
                if(next[section] is not JsonArray entries)throw new FormatException("Section must be an array: "+section);
                var ids=new HashSet<string>(StringComparer.Ordinal);
                foreach(var entry in entries)
                {
                    string? id=entry?["id"]?.ToString();
                    if(string.IsNullOrWhiteSpace(id)||!ids.Add(id)||string.IsNullOrWhiteSpace(entry?["description"]?.ToString()))throw new FormatException("Invalid entry in "+section+": id and description are required and id must be unique.");
                }
            }
        foreach(string section in new[]{"knowledge","progress","completion_criteria"}.Where(x=>Modules==null||Modules.Sections.GetValueOrDefault(x.Replace("completion_criteria","Completion Criteria"))))
        {
            if(next[section] is not JsonArray entries)throw new FormatException("Missing section: "+section);
            var ids=new HashSet<string>(StringComparer.Ordinal);
            foreach(var entry in entries)
            {
                string? id=entry?["id"]?.GetValue<string>();
                // Some models supply the result and status without repeating a description.
                if(section=="progress"&&entry is JsonObject progress&&string.IsNullOrWhiteSpace(progress["description"]?.ToString())&&!string.IsNullOrWhiteSpace(progress["result"]?.ToString()))
                    progress["description"]=progress["result"]!.ToString();
                if(string.IsNullOrWhiteSpace(id)||!ids.Add(id)||string.IsNullOrWhiteSpace(entry?["description"]?.GetValue<string>()))throw new FormatException("Invalid entry in "+section+" (id="+(id??"missing")+"): id must be unique and description must be nonempty.");
                string? status=entry?["status"]?.GetValue<string>();
                if(section=="progress"&&status is not ("Pending" or "InProgress" or "Completed" or "Failed" or "Blocked"))throw new FormatException("Invalid progress status.");
                if(section=="completion_criteria"&&status is not ("Pending" or "Verified" or "Blocked"))throw new FormatException("Invalid criterion status.");
                if(section=="progress"&&Modules?.VerifyEvidence!=false&&entry?["operation"] is { } reference&&(!int.TryParse(reference.ToString(),out int operationId)||!evidence.ContainsKey(operationId)))throw new FormatException("Unknown progress operation.");
                if(section=="completion_criteria"&&status=="Verified"&&Modules?.VerifyEvidence!=false)
                {
                    if(entry?["evidence"] is not JsonArray refs||refs.Count==0||refs.Any(r=>r==null||!int.TryParse(r.ToString(),out int op)||!evidence.GetValueOrDefault(op)))throw new FormatException("Verified criterion requires successful operation IDs.");
                }
                if(section=="completion_criteria"&&status=="Blocked"&&string.IsNullOrWhiteSpace(entry?["reason"]?.GetValue<string>()))throw new FormatException("Blocked criterion requires reason.");
            }
            if(Document?[section] is JsonArray old)
                foreach(var prior in old)
                {
                    string id=prior!["id"]!.GetValue<string>();
                    var updated=entries.FirstOrDefault(e=>e?["id"]?.GetValue<string>()==id);
                    if(updated==null)throw new FormatException("Existing entry must be retained: "+id);
                    if(section=="completion_criteria"&&prior["description"]?.ToString()!=updated["description"]?.ToString()&&string.IsNullOrWhiteSpace(updated["change_reason"]?.ToString()))throw new FormatException("Criterion change requires reason: "+id+". Keep the previous description verbatim: "+prior["description"]?.ToString()+" or provide change_reason.");
                    if(section=="progress"&&prior["status"]?.ToString()=="Completed"&&updated["status"]?.ToString()!="Completed"&&string.IsNullOrWhiteSpace(updated["change_reason"]?.ToString()))throw new FormatException("Completed action change requires reason: "+id);
                }
        }
        if(Document!=null)
            foreach(var prior in Document)
                if(next[prior.Key]==null)next[prior.Key]=prior.Value?.DeepClone();
        if(Modules!=null)
            foreach(var key in next.Select(x=>x.Key).ToArray())
                if(!Modules.Sections.GetValueOrDefault(key.Replace('_',' ')))next.Remove(key);
        // Keep legacy data opaque in existing documents without exposing it to the model.
        next.Remove("operational");
        if(Document?["operational"] is { } legacy)next["operational"]=legacy.DeepClone();
        Document=next;Plan=next.ToJsonString(new JsonSerializerOptions{Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping});Version++;Pending=false;
    }
    public static object Changes(string previous,string current)
    {
        var before=string.IsNullOrEmpty(previous)?new JsonObject():JsonNode.Parse(previous)!.AsObject();
        var after=JsonNode.Parse(current)!.AsObject();
        var changes=new List<object>();
        foreach(string section in new[]{"knowledge","progress","completion_criteria"})
        {
            if(after[section] is not JsonArray)continue;
            var old=(before[section] as JsonArray??new JsonArray()).Where(n=>n?["id"]!=null).ToDictionary(n=>n!["id"]!.ToString(),n=>n);
            foreach(var item in after[section]!.AsArray())
            {
                string id=item!["id"]!.ToString();old.TryGetValue(id,out var prior);
                if(!JsonNode.DeepEquals(prior,item))changes.Add(new{section,id,before=prior,after=item});
            }
        }
        return changes;
    }
    // Replace only the document; message history and operation evidence belong to the running dialogue.
    internal void RestoreDocument(string? document,int version=0)
    {
        var validated=new ReflectivePlan{Modules=Modules};
        if(!string.IsNullOrEmpty(document))
        {
            validated.Accept(document);
            var original=JsonNode.Parse(document) as JsonObject;
            if(original?["operational"] is { } legacy && validated.Document!=null)
            {
                validated.Document["operational"]=legacy.DeepClone();
                validated.Plan=validated.Document.ToJsonString(Relaxed);
            }
        }
        Document=validated.Document;
        Plan=validated.Plan;
        Version=document==null?0:Math.Max(1,version);
        Pending=Document==null;
    }
    public static string Encode(object? value)=>JsonSerializer.Serialize(value,new JsonSerializerOptions{Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping});
    public const string WorkInstruction="Выполняй задачу пользователя по рабочему плану. Выбери следующее действие инструментом или дай итоговый ответ после проверки результата. История доступна через history_search. Учитывай ошибки и отличай подтверждённые сведения от предположений.";
    public const string AnalysisInstruction="""
        Изучи предыдущий план и все результаты текущего цикла. Верни только полный JSON документ с массивами knowledge, progress, completion_criteria и полем next_action. Каждый элемент имеет id и description. knowledge содержит подтверждённые знания. progress содержит status (Pending, InProgress, Completed, Failed, Blocked), result и operation (номер операции при наличии). completion_criteria содержит status (Pending, Verified, Blocked), evidence (массив номеров успешных операций) и reason для блокировки. При первом анализе сформулируй конкретные критерии исходной задачи. Сохраняй стабильные id, выполненные действия и критерии. Для изменения описания критерия или статуса завершённого действия укажи change_reason. Исправляй знания по доказательствам. Проверяй каждый критерий по фактическим результатам. Если осталось что выполнить, укажи следующее действие. Если задача невозможна, укажи причины блокировки. Номера операций доступны в evidence_index. Не утверждай неподтверждённое.
        """;
}
