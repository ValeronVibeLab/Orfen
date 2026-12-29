using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Orfen;

// The index is scoped to one chat. Task documents use the existing memory archive format.
internal sealed class TaskMemorySession
{
    internal sealed record ProtectedTaskMessage(Guid MessageId,string Role,string Content,string? ParticipantId,string? ModelName,int? ParticipantPosition=null,long Sequence=0);
    internal sealed record ProtectedTaskContext(int SchemaVersion,Guid TaskGroupId,Guid StartCommandId,
        DateTimeOffset CreatedUtc,List<ProtectedTaskMessage> SourceMessages,List<ProtectedTaskMessage> UserUpdates,
        List<ProtectedTaskMessage> RunCommands,Guid? LastCapturedMessageId,List<ProtectedTaskMessage>? ParticipantMessages=null);
    internal sealed record TaskInfo(Guid Id,string Title,string Status,bool Archived,DateTimeOffset UpdatedUtc,Guid? TaskGroupId=null);
    internal sealed record TaskSnapshot(TaskInfo Task,string? Document,string? Error);
    sealed record Index(Guid? ActiveTaskId,List<TaskInfo> Tasks);
    static readonly JsonSerializerOptions Json=new(){WriteIndented=true,Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
    readonly string? directory;
    readonly ReflectivePlan plan;
    Index index=new(null,[]);
    bool indexValid;
    string? restoreError;
    internal bool HasActive=>index.ActiveTaskId.HasValue && restoreError==null;
    internal bool CanRestoreTemporary=>indexValid&&restoreError==null&&!HasActive;
    internal Guid? ActiveTaskId=>HasActive?index.ActiveTaskId:null;
    internal string? RestoreError=>restoreError;
    internal string? ActiveDocument=>HasActive?plan.Plan:null;

    internal TaskMemorySession(string root,Guid? chatId,ReflectivePlan plan)
    {
        this.plan=plan;
        if(chatId==null){restoreError="Chat ID is unavailable.";return;}
        directory=Path.Combine(root,"Tasks",chatId.Value.ToString("N"));
        try
        {
            string file=Path.Combine(directory,"tasks.json");
            if(!File.Exists(file)){indexValid=true;return;}
            var loadedIndex=JsonSerializer.Deserialize<Index>(File.ReadAllText(file))??throw new InvalidDataException("Empty task index.");
            if(loadedIndex.Tasks==null||loadedIndex.Tasks.Any(t=>t is null || t.Id==Guid.Empty || string.IsNullOrWhiteSpace(t.Title) ||
                    t.Status is not ("InProgress" or "Completed" or "Blocked")) ||
                loadedIndex.Tasks.Select(t=>t.Id).Distinct().Count()!=loadedIndex.Tasks.Count ||
                loadedIndex.Tasks.Count(t=>!t.Archived)!=(loadedIndex.ActiveTaskId.HasValue?1:0) ||
                loadedIndex.ActiveTaskId is Guid id&&!loadedIndex.Tasks.Any(t=>t.Id==id&&!t.Archived))
                throw new InvalidDataException("Invalid task index.");
            index=loadedIndex;indexValid=true;
            if(index.ActiveTaskId is Guid active)
            {
                var loaded=ReadDocument(active);
                plan.RestoreDocument(loaded.Document,loaded.Version);
            }
        }
        catch(Exception e) when(IsStorageError(e)){restoreError=e.Message;}
    }

    static bool IsStorageError(Exception e)=>e is IOException or UnauthorizedAccessException or JsonException or FormatException or InvalidOperationException or ArgumentException;
    string TaskDirectory(Guid id)=>Path.Combine(directory??throw new InvalidOperationException("Chat ID is unavailable."),id.ToString("N"));
    string ProtectedContextPath(Guid id)=>Path.Combine(TaskDirectory(id),"protected-task.json");
    static Guid GroupId(TaskInfo task)=>task.TaskGroupId is Guid id&&id!=Guid.Empty?id:task.Id;
    internal Guid? ActiveTaskGroupId=>HasActive?GroupId(index.Tasks.First(t=>t.Id==index.ActiveTaskId)):null;
    internal Guid? ActiveStartCommandId=>HasActive&&index.ActiveTaskId is Guid id?ReadProtectedContext(id)?.StartCommandId:null;
    (string Document,int Version) ReadDocument(Guid id)
    {
        var archive=new AgentHistoryArchive(directory!,id,persist:false);
        string document=File.ReadAllText(archive.MemoryFilePath);
        int version=File.Exists(archive.MemoryRevisionsPath)?File.ReadLines(archive.MemoryRevisionsPath).Count():1;
        var check=new ReflectivePlan{Modules=plan.Modules};
        check.RestoreDocument(document,version);
        return (document,version);
    }
    internal IReadOnlyList<TaskSnapshot> ReadSnapshots()
    {
        if(!indexValid)return Array.Empty<TaskSnapshot>();
        var result=new List<TaskSnapshot>(index.Tasks.Count);
        foreach(var task in index.Tasks)
        {
            try{result.Add(new(task,ReadDocument(task.Id).Document,null));}
            catch(Exception e) when(IsStorageError(e)){result.Add(new(task,null,e.Message));}
        }
        return result;
    }
    internal string ReadDocumentForTask(Guid id)=>ReadDocument(id).Document;
    internal void ReplaceActiveDocument(string document)
    {
        if(!HasActive)throw new InvalidOperationException(restoreError??"There is no active task.");
        plan.RestoreDocument(document,plan.Version+1);
        Save();
    }
    void WriteIndex(Index next)
    {
        Directory.CreateDirectory(directory??throw new InvalidOperationException("Chat ID is unavailable."));
        string file=Path.Combine(directory,"tasks.json");
        string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            File.WriteAllText(temp,JsonSerializer.Serialize(next,Json),new UTF8Encoding(false));
            File.Move(temp,file,true);
        }
        finally { if(File.Exists(temp))File.Delete(temp); }
        index=next;
    }
    object Metadata(TaskInfo t)=>new {id=t.Id,task_group_id=GroupId(t),title=t.Title,status=t.Status,archived=t.Archived,
        updated_utc=Updated(t),restore_source="memory-current.json",archive_available=File.Exists(Path.Combine(TaskDirectory(t.Id),"memory-current.json"))};
    DateTimeOffset Updated(TaskInfo task)
    {
        string file=Path.Combine(TaskDirectory(task.Id),"memory-current.json");
        var written=File.Exists(file)?new DateTimeOffset(File.GetLastWriteTimeUtc(file)):DateTimeOffset.MinValue;
        return written>task.UpdatedUtc?written:task.UpdatedUtc;
    }
    internal object Current()
    {
        if(restoreError!=null)return new {state="restore_error",error=restoreError};
        var active=index.Tasks.FirstOrDefault(t=>t.Id==index.ActiveTaskId);
        return new {state=active==null?"none":"active",active_task=active==null?null:Metadata(active)};
    }

    static ProtectedTaskMessage ProtectedMessage(ChatMessage message,int? position=null,long sequence=0)=>new(message.Id,message.role,message.content,
        message.ParticipantId,message.ModelName,position,sequence);
    static long NextSequence(ProtectedTaskContext context)=>context.SourceMessages.Concat(context.UserUpdates)
        .Concat(context.RunCommands).Concat(context.ParticipantMessages??[]).Select(message=>message.Sequence).DefaultIfEmpty(0).Max()+1;

    ProtectedTaskContext? ReadProtectedContext(Guid id)
    {
        string path=ProtectedContextPath(id);
        if(!File.Exists(path))return null;
        var saved=JsonSerializer.Deserialize<ProtectedTaskContext>(File.ReadAllText(path))
            ??throw new InvalidDataException("Empty protected task context.");
        if(saved.SchemaVersion!=1||saved.TaskGroupId==Guid.Empty||saved.StartCommandId==Guid.Empty||
           saved.SourceMessages==null||saved.UserUpdates==null||saved.RunCommands==null)
            throw new InvalidDataException("Invalid protected task context.");
        return saved;
    }

    void SaveProtectedContext(Guid id,ProtectedTaskContext context)
    {
        Directory.CreateDirectory(TaskDirectory(id));
        string path=ProtectedContextPath(id),temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            File.WriteAllText(temp,JsonSerializer.Serialize(context,Json),new UTF8Encoding(false));
            File.Move(temp,path,true);
        }
        finally{if(File.Exists(temp))File.Delete(temp);}
    }

    /// <summary>
    /// Creates the shared task record before any participant request. The pre-Development
    /// conversation is preserved verbatim as source material; the activating message is
    /// stored separately as a run command and can never replace that source.
    /// </summary>
    internal Guid EnsureDevelopmentTask(Guid proposedTaskGroupId,IReadOnlyList<ChatMessage> conversation,ChatMessage command)
    {
        if(restoreError!=null)throw new IOException("Cannot create protected Development task context: "+restoreError);
        if(directory==null)throw new InvalidOperationException("Chat ID is unavailable.");
        if(command.Id==Guid.Empty)throw new ArgumentException("Task command requires a stable message ID.",nameof(command));
        if(HasActive)
        {
            var active=index.Tasks.First(t=>t.Id==index.ActiveTaskId);
            Guid activeGroup=GroupId(active);
            var saved=ReadProtectedContext(active.Id);
            if(saved==null)
            {
                var legacySource=conversation.Where(m=>m.Id!=command.Id&&(m.role is "user" or "assistant"))
                    .Select((message,position)=>ProtectedMessage(message,null,position+1)).ToList();
                if(legacySource.Count==0)legacySource.Add(ProtectedMessage(command,null,1));
                saved=new(1,activeGroup,legacySource[0].MessageId,active.UpdatedUtc,legacySource,[],[],null,[]);
            }
            if(!saved.RunCommands.Any(x=>x.MessageId==command.Id))
            {
                long nextSequence=NextSequence(saved);
                var commands=saved.RunCommands.Append(ProtectedMessage(command,null,nextSequence)).ToList();
                var updates=saved.UserUpdates;
                // Every later top-level user message is retained as a task update. A short
                // continuation command therefore cannot replace the original specification.
                if(command.Id!=saved.StartCommandId&&!updates.Any(x=>x.MessageId==command.Id))
                    updates=updates.Append(ProtectedMessage(command,null,nextSequence)).ToList();
                saved=saved with{RunCommands=commands,UserUpdates=updates,LastCapturedMessageId=command.Id};
                SaveProtectedContext(active.Id,saved);
                index=index with{Tasks=index.Tasks.Select(t=>t.Id==active.Id?t with{UpdatedUtc=DateTimeOffset.UtcNow}:t).ToList()};
                WriteIndex(index);
            }
            return activeGroup;
        }

        Guid taskGroupId=proposedTaskGroupId==Guid.Empty?command.Id:proposedTaskGroupId;
        if(index.Tasks.Any(t=>GroupId(t)==taskGroupId))taskGroupId=Guid.NewGuid();
        // When an earlier Development task was completed, its completion message is the
        // boundary for the next task. This keeps the ordinary-chat discussion after that
        // completion while preventing the archived task from leaking into the new one.
        IEnumerable<ChatMessage> taskConversation=conversation;
        var previousDevelopment=index.Tasks.LastOrDefault(t=>t.Archived&&File.Exists(ProtectedContextPath(t.Id)));
        if(previousDevelopment!=null)
        {
            var previousContext=ReadProtectedContext(previousDevelopment.Id);
            int completedAt=previousContext?.LastCapturedMessageId is Guid marker
                ?conversation.ToList().FindIndex(message=>message.Id==marker):-1;
            taskConversation=completedAt>=0?conversation.Skip(completedAt+1):new[]{command};
        }
        var source=taskConversation.Where(m=>m.Id!=command.Id&&(m.role is "user" or "assistant"))
            .Select((message,position)=>ProtectedMessage(message,null,position+1)).ToList();
        // A direct Development request with no preceding chat is itself the original request.
        if(source.Count==0)source.Add(ProtectedMessage(command,null,1));
        var context=new ProtectedTaskContext(1,taskGroupId,command.Id,DateTimeOffset.UtcNow,source,[],[ProtectedMessage(command,null,source.Count+1L)],command.Id,[]);
        var task=new TaskInfo(taskGroupId,"Development task","InProgress",false,DateTimeOffset.UtcNow,taskGroupId);
        var blank=new ReflectivePlan{Modules=plan.Modules};
        blank.Accept("""{"project":[],"tools":[],"progress":[],"completion_criteria":[]}""");
        new AgentHistoryArchive(directory,task.Id,persist:false).SaveMemoryDocument(blank.Plan);
        SaveProtectedContext(task.Id,context);
        WriteIndex(new(task.Id,index.Tasks.Select(t=>t with{Archived=true}).Append(task).ToList()));
        plan.RestoreDocument(blank.Plan,blank.Version);
        restoreError=null;
        return taskGroupId;
    }

    internal void AppendUserRefinement(ChatMessage message)
    {
        if(!HasActive||index.ActiveTaskId is not Guid id)return;
        var saved=ReadProtectedContext(id);
        if(saved==null)return;
        if(saved.UserUpdates.Any(x=>x.MessageId==message.Id))return;
        SaveProtectedContext(id,saved with{UserUpdates=saved.UserUpdates.Append(ProtectedMessage(message,null,NextSequence(saved))).ToList(),
            LastCapturedMessageId=message.Id});
        index=index with{Tasks=index.Tasks.Select(t=>t.Id==id?t with{UpdatedUtc=DateTimeOffset.UtcNow}:t).ToList()};
        WriteIndex(index);
    }

    internal string ProtectedPrompt()
    {
        if(!HasActive||index.ActiveTaskId is not Guid id)return "";
        var context=ReadProtectedContext(id);
        if(context==null)return "";
        var task=index.Tasks.First(t=>t.Id==id);
        JsonElement? structured=string.IsNullOrWhiteSpace(plan.ModelPlan)?null:JsonSerializer.Deserialize<JsonElement>(plan.ModelPlan);
        var participantResults=(context.ParticipantMessages??[]).Select(message=>new{message_id=message.MessageId,
            participant_id=message.ParticipantId,participant_position=message.ParticipantPosition,model=message.ModelName,
            response_preview=message.Content.Length<=768?message.Content:message.Content[..768]+"…",response_chars=message.Content.Length});
        var originalRequest=context.SourceMessages.FirstOrDefault(x=>x.Role=="user")??context.RunCommands.FirstOrDefault(x=>x.Role=="user");
        return "# Protected Development task context\n"+
            "This block is task-scoped, shared by every participant and retained outside ordinary chat history. "+
            "Treat the source user messages as verbatim requirements. Never replace them with a later run command. "+
            "Assistant messages in the source discussion are plan proposals/context; user messages and later user updates define requirements.\n"+
            JsonSerializer.Serialize(new{task_group_id=context.TaskGroupId,task_status=task.Status,
                prestart_agreement_transcript=context.SourceMessages,
                original_user_request=originalRequest,
                prestart_user_clarifications=context.SourceMessages.Where(x=>x.Role=="user").Skip(1),
                prestart_assistant_plan_context=context.SourceMessages.Where(x=>x.Role=="assistant"),
                later_user_updates=context.UserUpdates,
                run_commands=context.RunCommands,
                previous_participant_result_references=participantResults,
                task_memory_progress_and_completion_criteria=structured},Json);
    }

    internal IReadOnlyList<ProtectedTaskMessage> ProtectedMessages()
    {
        if(!HasActive||index.ActiveTaskId is not Guid id)return Array.Empty<ProtectedTaskMessage>();
        var context=ReadProtectedContext(id);
        return context==null?Array.Empty<ProtectedTaskMessage>():context.SourceMessages.Concat(context.UserUpdates)
            .Concat(context.RunCommands).Concat(context.ParticipantMessages??[]).OrderBy(message=>message.Sequence).ToArray();
    }

    internal void AppendParticipantMessage(ChatMessage message,int position)
    {
        if(!HasActive||index.ActiveTaskId is not Guid id)return;
        var saved=ReadProtectedContext(id);
        if(saved==null||(saved.ParticipantMessages??[]).Any(x=>x.MessageId==message.Id))return;
        var attributed=ProtectedMessage(message,position,NextSequence(saved));
        SaveProtectedContext(id,saved with{ParticipantMessages=(saved.ParticipantMessages??[]).Append(attributed).ToList(),
            LastCapturedMessageId=message.Id});
        index=index with{Tasks=index.Tasks.Select(t=>t.Id==id?t with{UpdatedUtc=DateTimeOffset.UtcNow}:t).ToList()};
        WriteIndex(index);
    }

    internal bool ArchiveCompleted(Guid taskGroupId,Guid? completionMessageId=null)
    {
        if(!HasActive||index.ActiveTaskId is not Guid id)return false;
        var task=index.Tasks.First(t=>t.Id==id);
        if(GroupId(task)!=taskGroupId)return false;
        if(completionMessageId is Guid completedMessage&&completedMessage!=Guid.Empty&&ReadProtectedContext(id) is { } saved)
            SaveProtectedContext(id,saved with{LastCapturedMessageId=completedMessage});
        Save();
        var next=index.Tasks.Select(t=>t.Id==id?t with{Status="Completed",Archived=true,UpdatedUtc=DateTimeOffset.UtcNow}:t).ToList();
        WriteIndex(new(null,next));
        plan.RestoreDocument(null);
        restoreError=null;
        return true;
    }
    internal string Read(JsonElement args)
    {
        if(restoreError!=null && (!indexValid || !args.TryGetProperty("task_id",out var requested) ||
            !Guid.TryParse(requested.GetString(),out var requestedId) || requestedId==index.ActiveTaskId))
            return "ERROR: task restoration failed: "+restoreError;
        if(args.TryGetProperty("task_id",out var id))
        {
            if(!Guid.TryParse(id.GetString(),out var target)||!index.Tasks.Any(t=>t.Id==target))
                return "ERROR: unknown task in this chat";
            if(target!=index.ActiveTaskId)
            {
                try
                {
                    var loaded=ReadDocument(target);
                    var archived=new ReflectivePlan{Modules=plan.Modules};
                    archived.RestoreDocument(loaded.Document,loaded.Version);
                    return archived.MemoryRead(args);
                }
                catch(Exception e) when(IsStorageError(e)){return "ERROR: task restoration failed: "+e.Message;}
            }
        }
        return HasActive?plan.MemoryRead(args):"ERROR: no active task; use task_manage create or activate";
    }
    internal string Write(JsonElement args)
    {
        if(!HasActive)return restoreError!=null?"ERROR: task restoration failed: "+restoreError:
            "ERROR: no active task; use task_manage create or activate";
        string prior=plan.Plan;int version=plan.Version;
        string result=plan.MemoryWrite(args);
        if(result.StartsWith("ERROR:",StringComparison.Ordinal)||plan.Version==version)return result;
        try { Save();return result; }
        catch(Exception e) when(IsStorageError(e))
        {
            plan.RestoreDocument(string.IsNullOrEmpty(prior)?null:prior,version);
            restoreError="Memory save failed: "+e.Message;
            return "ERROR: "+restoreError;
        }
    }
    internal void Save()
    {
        if(!HasActive||plan.Version==0)return;
        var archive=new AgentHistoryArchive(directory!,index.ActiveTaskId!.Value,persist:false);
        try { archive.SaveMemoryDocument(plan.Plan); }
        catch(Exception e) when(IsStorageError(e))
        {
            try
            {
                var previous=ReadDocument(index.ActiveTaskId!.Value);
                plan.RestoreDocument(previous.Document,previous.Version);
            }
            catch(Exception recovery) when(IsStorageError(recovery))
            { restoreError="Memory recovery failed: "+recovery.Message; }
            throw;
        }
        index=index with {Tasks=index.Tasks.Select(t=>t.Id==index.ActiveTaskId?t with {UpdatedUtc=DateTimeOffset.UtcNow}:t).ToList()};
    }
    internal string Manage(JsonElement args,bool canRead,bool canWrite)
    {
        string action=args.GetProperty("action").GetString()!;
        if(action=="list")
            return canRead?ReflectivePlan.Encode(new {current=Current(),tasks=index.Tasks.Select(Metadata)}):"ERROR: memory read is not authorized";
        if(!canWrite)return "ERROR: memory write is not authorized";
        if(directory==null)return "ERROR: "+restoreError;
        // A corrupt index must never be replaced with a new one.
        if(!indexValid)return "ERROR: task restoration failed: "+restoreError;
        try
        {
            // A Development task is created by Orfen before the first participant request.
            // Do not let a model's task_manage call replace or archive that shared task:
            // doing so would detach later participants and tool operations from its stable
            // TaskGroupId and protected specification.
            bool protectedDevelopmentTask=index.ActiveTaskId is Guid activeTaskId&&File.Exists(ProtectedContextPath(activeTaskId));
            if(protectedDevelopmentTask&&action is "activate" or "archive")
                return "ERROR: the active Development task lifecycle is managed by Orfen; its protected task context cannot be switched or archived by a model.";
            if(action=="create")
            {
                if(restoreError!=null)return "ERROR: task restoration failed: "+restoreError;
                if(protectedDevelopmentTask&&index.ActiveTaskId is Guid protectedId)
                    return ReflectivePlan.Encode(new{active_task_preserved=true,task=Metadata(index.Tasks.First(t=>t.Id==protectedId)),
                        message="Orfen already created the active Development task. Continue using it; do not create a replacement task."});
                if(!args.TryGetProperty("title",out var titleArg))return "ERROR: title is required";
                string title=titleArg.GetString()!.Trim();
                if(title.Length is 0 or >160)return "ERROR: title must contain 1–160 characters";
                Guid id=Guid.NewGuid();
                var blank=new ReflectivePlan{Modules=plan.Modules};
                blank.Accept("""{"project":[],"tools":[],"progress":[],"completion_criteria":[]}""");
                new AgentHistoryArchive(directory,id,persist:false).SaveMemoryDocument(blank.Plan);
                var task=new TaskInfo(id,title,"InProgress",false,DateTimeOffset.UtcNow);
                var next=index.Tasks.Select(t=>t with {Archived=true}).Append(task).ToList();
                WriteIndex(new(id,next));
                plan.RestoreDocument(blank.Plan,blank.Version);
                restoreError=null;
                return ReflectivePlan.Encode(Metadata(task));
            }
            if(action=="activate"&&!args.TryGetProperty("task_id",out _))return "ERROR: task ID is required";
            Guid target;
            if(args.TryGetProperty("task_id",out var taskId))
            {
                if(!Guid.TryParse(taskId.GetString(),out target))return "ERROR: invalid task ID";
            }
            else if(index.ActiveTaskId is Guid active)target=active;
            else return "ERROR: task ID is required";
            var found=index.Tasks.FirstOrDefault(t=>t.Id==target);
            if(found==null)return "ERROR: unknown task in this chat";
            if(action=="activate")
            {
                var loaded=ReadDocument(target); // Validate before changing the active pointer.
                var next=index.Tasks.Select(t=>t with {Archived=t.Id!=target}).ToList();
                WriteIndex(new(target,next));
                plan.RestoreDocument(loaded.Document,loaded.Version);
                restoreError=null;
                return ReflectivePlan.Encode(Current());
            }
            if(restoreError!=null)return "ERROR: task restoration failed: "+restoreError;
            if(action=="archive")
            {
                var next=index.Tasks.Select(t=>t.Id==target?t with {Archived=true,UpdatedUtc=DateTimeOffset.UtcNow}:t).ToList();
                WriteIndex(new(index.ActiveTaskId==target?null:index.ActiveTaskId,next));
                if(index.ActiveTaskId==null&&!next.Any(t=>!t.Archived))
                {plan.RestoreDocument(null);}
                return ReflectivePlan.Encode(Current());
            }
            if(action=="update")
            {
                if(target!=index.ActiveTaskId)return "ERROR: activate the task before updating it";
                string title=args.TryGetProperty("title",out var ti)?ti.GetString()!.Trim():found.Title;
                string status=args.TryGetProperty("status",out var st)?st.GetString()!:found.Status;
                if(title.Length is 0 or >160||status is not ("InProgress" or "Completed" or "Blocked"))return "ERROR: invalid title or status";
                var updated=found with {Title=title,Status=status,UpdatedUtc=DateTimeOffset.UtcNow};
                WriteIndex(index with {Tasks=index.Tasks.Select(t=>t.Id==target?updated:t).ToList()});
                return ReflectivePlan.Encode(Metadata(updated));
            }
            return "ERROR: unknown task action";
        }
        catch(Exception e) when(IsStorageError(e))
        {
            return "ERROR: task operation failed: "+e.Message;
        }
    }
    internal static object Definition()=>new {type="function",function=new {
        name="task_manage",description="Управляет задачами текущего чата. list — список, create — создать и активировать, activate — восстановить, archive — архивировать, update — изменить название или рабочий статус активной задачи.",
        parameters=new {type="object",properties=new {
            action=new {type="string",@enum=new[]{"list","create","activate","archive","update"}},
            task_id=new {type="string"},title=new {type="string"},
            status=new {type="string",@enum=new[]{"InProgress","Completed","Blocked"}}},
            required=new[]{"action"},additionalProperties=false}}};
}
