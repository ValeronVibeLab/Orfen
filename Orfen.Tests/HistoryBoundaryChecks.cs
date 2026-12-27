using Orfen;
using System.Text.Json;

internal static class HistoryBoundaryChecks
{
    internal static async Task Run()
    {
        var firstId=Guid.NewGuid();var secondId=Guid.NewGuid();var thirdId=Guid.NewGuid();
        var u1=new ChatMessage("user","u1"){Id=firstId};var a1=new ChatMessage("assistant","a1");
        var u2=new ChatMessage("user","u2"){Id=secondId};var a2=new ChatMessage("assistant","a2");
        var u3=new ChatMessage("user","u3"){Id=thirdId};
        var source=new List<ChatMessage>{u1,a1,u2,a2,u3};
        var original=source.Select(m=>(m.Id,m.role,m.content)).ToArray();
        var cursor=new HistoryWindowCursor();
        var instructions=new[]{new ChatMessage("system","rules")};
        Task<long> Count(IReadOnlyList<ChatMessage> items,CancellationToken _)=>Task.FromResult(items.Sum(x=>(long)x.content.Length));
        var selected=await ChatHistorySelection.SelectAsync(source,true,instructions,1000,0,1,Count,CancellationToken.None,
            historyLimit:6,window:cursor,selectionRevision:"model-a/participant-1");
        Check(cursor.StartMessageId==secondId,"first overflow did not commit a whole-turn boundary");
        Check(selected.Any(m=>m.Id==u2.Id)&&selected.Any(m=>m.Id==a2.Id)&&!selected.Any(m=>m.Id==u1.Id),
            "history boundary split or retained the wrong complete turn");

        var a3=new ChatMessage("assistant","a3");source.Add(a3);
        selected=await ChatHistorySelection.SelectAsync(source,true,instructions,1000,0,1,Count,CancellationToken.None,
            historyLimit:6,window:cursor,selectionRevision:"model-a/participant-1");
        Check(cursor.StartMessageId==secondId&&selected.Any(m=>m.Id==u2.Id)&&selected.Any(m=>m.Id==a3.Id),
            "boundary moved before the next overflow or lost a later response");

        var u4=new ChatMessage("user","u4");source.Add(u4);
        selected=await ChatHistorySelection.SelectAsync(source,true,instructions,1000,0,1,Count,CancellationToken.None,
            historyLimit:6,window:cursor,selectionRevision:"model-a/participant-1");
        Check(cursor.StartMessageId==thirdId&&selected.Any(m=>m.Id==u3.Id)&&selected.Any(m=>m.Id==a3.Id)&&
            !selected.Any(m=>m.Id==u2.Id),"second overflow did not advance to the next complete turn");

        var a4=new ChatMessage("assistant","a4");source.Add(a4);
        selected=await ChatHistorySelection.SelectAsync(source,true,instructions,1000,0,1,Count,CancellationToken.None,
            historyLimit:6,window:cursor,selectionRevision:"model-a/participant-1");
        Check(cursor.StartMessageId==thirdId&&selected.Any(m=>m.Id==a4.Id),
            "stable boundary did not remain fixed while the retained history fit");

        var u5=new ChatMessage("user","u5");source.Add(u5);
        selected=await ChatHistorySelection.SelectAsync(source,true,instructions,1000,0,1,Count,CancellationToken.None,
            historyLimit:6,window:cursor,selectionRevision:"model-a/participant-1");
        Check(cursor.StartMessageId==u4.Id&&!selected.Any(m=>m.Id==u3.Id)&&selected.Any(m=>m.Id==u4.Id),
            "subsequent overflow did not preserve the newest complete turn");
        Check(source.Select(m=>(m.Id,m.role,m.content)).SequenceEqual(original.Concat(source.Skip(original.Length).Select(m=>(m.Id,m.role,m.content)))),
            "saved conversation was mutated");

        var resetCursor=new HistoryWindowCursor();
        selected=await ChatHistorySelection.SelectAsync(source,true,instructions,1000,0,1,Count,CancellationToken.None,
            historyLimit:100,window:resetCursor,selectionRevision:"same-model/participant-a");
        Check(selected.Any(m=>m.Id==u1.Id),"first selection unexpectedly omitted the oldest turn");
        selected=await ChatHistorySelection.SelectAsync(source,true,instructions,1000,0,1,Count,CancellationToken.None,
            historyLimit:100,window:resetCursor,selectionRevision:"same-model/participant-b");
        Check(selected.Any(m=>m.Id==u1.Id),"participant revision reused another participant's boundary");
        selected=await ChatHistorySelection.SelectAsync(source,true,instructions,1000,0,1,Count,CancellationToken.None,
            historyLimit:100,window:resetCursor,selectionRevision:"changed-instructions");
        Check(selected.Any(m=>m.Id==u1.Id),"instruction/profile revision did not reset the boundary");
        selected=await ChatHistorySelection.SelectAsync(source,false,instructions,1000,0,1,Count,CancellationToken.None,
            historyLimit:6,window:resetCursor,selectionRevision:"history-off");
        Check(!selected.Any(m=>m.Id==u1.Id)&&selected.Any(m=>m.Id==u5.Id),"disabled history retained older turns");
        selected=await ChatHistorySelection.SelectAsync(source,true,instructions,1000,0,1,Count,CancellationToken.None,
            historyLimit:null,window:new HistoryWindowCursor(),selectionRevision:"full-history");
        Check(selected.Count==instructions.Length+source.Count,"full history was softly trimmed");
        selected=await ChatHistorySelection.SelectAsync(source,true,instructions,8,0,1,Count,CancellationToken.None,
            historyLimit:null,window:new HistoryWindowCursor(),selectionRevision:"full-history-hard-overflow");
        Check(selected.Count==instructions.Length+1&&selected[^1].Id==u5.Id,
            "hard context overflow did not leave a reserve at whole-turn boundaries");

        var store=new HybridModelEngine();var chat=Guid.NewGuid();
        var local=store.HistoryWindow(chat,"participant-local","chat","local/model");
        var api=store.HistoryWindow(chat,"participant-api","chat","openai:model");
        var otherModel=store.HistoryWindow(chat,"participant-local","chat","local/model-v2");
        var otherChat=store.HistoryWindow(Guid.NewGuid(),"participant-local","chat","local/model");
        Check(!ReferenceEquals(local,api)&&!ReferenceEquals(local,otherModel)&&!ReferenceEquals(local,otherChat)&&
            ReferenceEquals(local,store.HistoryWindow(chat,"participant-local","chat","local/model")),
            "window state was not independent by chat, participant and model");
        store.ResetHistoryWindows(chat);
        Check(local.StartMessageId==null,"chat reset did not clear logical boundaries");

        await DevelopmentTurnBoundary();
        await WorkingBoundary();
        Console.WriteLine("PASS: stable chat and Development boundaries, reserve, independent cursors, whole turns and immutable source history");
    }

    static async Task DevelopmentTurnBoundary()
    {
        Guid first=Guid.NewGuid(),second=Guid.NewGuid(),third=Guid.NewGuid();
        object user1=new{role="user",content="task-1"};
        object call1=new{role="assistant",tool_calls=new[]{new{id="a"}}};
        object result1=new{role="tool",tool_call_id="a",content="result-1"};
        object user2=new{role="user",content="task-2"};
        object call2=new{role="assistant",tool_calls=new[]{new{id="b"}}};
        object result2=new{role="tool",tool_call_id="b",content="result-2"};
        object user3=new{role="user",content="task-3"};
        var source=new[]{user1,call1,result1,user2,call2,result2,user3};
        var turns=new[]{new AgentDialogueTurn(first,new[]{user1,call1,result1}),
            new AgentDialogueTurn(second,new[]{user2,call2,result2}),new AgentDialogueTurn(third,new[]{user3})};
        var cursor=new HistoryWindowCursor();
        Task<long> Count(IReadOnlyList<object> items,CancellationToken _)=>Task.FromResult(items.Count*10L);
        Task<bool> Fits(IReadOnlyList<object> items,CancellationToken _)=>Task.FromResult(items.Count<=20);
        Task<long> Capacity(CancellationToken _)=>Task.FromResult(100L);
        var result=await AgentDialogueHistorySelection.SelectAsync(turns,40,cursor,"development/participant-a",
            Count,Fits,Capacity,CancellationToken.None);
        Check(result.Start==1&&cursor.StartMessageId==second&&result.Messages.Length==4&&
            ReferenceEquals(result.Messages[0],user2)&&ReferenceEquals(result.Messages[1],call2)&&
            ReferenceEquals(result.Messages[2],result2),"Development trimmed inside or across the wrong tool turn");
        object call3=new{role="assistant",tool_calls=new[]{new{id="c"}}};object result3=new{role="tool",tool_call_id="c",content="result-3"};
        var updatedTurns=new[]{turns[0],turns[1],new AgentDialogueTurn(third,new[]{user3,call3,result3})};
        result=await AgentDialogueHistorySelection.SelectAsync(updatedTurns,40,cursor,"development/participant-a",
            Count,Fits,Capacity,CancellationToken.None);
        Check(result.Start==1&&cursor.StartMessageId==second,"Development boundary moved without an overflow");
        Guid fourth=Guid.NewGuid();object user4=new{role="user",content="task-4"};
        var nextTurns=updatedTurns.Append(new AgentDialogueTurn(fourth,new[]{user4})).ToArray();
        result=await AgentDialogueHistorySelection.SelectAsync(nextTurns,40,cursor,"development/participant-a",
            Count,Fits,Capacity,CancellationToken.None);
        Check(result.Start==2&&cursor.StartMessageId==third&&
            result.Messages.Any(m=>ReferenceEquals(m,user3))&&result.Messages.Any(m=>ReferenceEquals(m,call3))&&
            result.Messages.Any(m=>ReferenceEquals(m,result3))&&
            !result.Messages.Any(m=>ReferenceEquals(m,user2)),"Development did not advance by complete turns on overflow");
        Check(source.Length==7&&ReferenceEquals(source[1],call1)&&ReferenceEquals(source[2],result1),
            "Development selection mutated source/tool history");
    }

    static async Task WorkingBoundary()
    {
        object system=new{role="system",content="rules"};object task=new{role="user",content="task"};
        object call1=new{role="assistant",tool_calls=new[]{new{id="a"}}};object result1=new{role="tool",tool_call_id="a",content="old-1"};
        object call2=new{role="assistant",tool_calls=new[]{new{id="b"}}};object result2=new{role="tool",tool_call_id="b",content="old-2"};
        var messages=new List<object>{system,task,call1,result1,call2,result2};
        var cursor=new HistoryWindowCursor();
        Task<long> Count(IReadOnlyList<object> items,CancellationToken _)=>Task.FromResult(items.Count*10L);
        Task<bool> Fits(IReadOnlyList<object> items,CancellationToken _)=>Task.FromResult(items.Count<=5);
        var selected=await AgentWorkingSelection.SelectAsync(messages,2,20,Count,Fits,CancellationToken.None,cursor,"work-window");
        Check(selected.ExcludedBlocks==2&&selected.Messages.Length==2,"working overflow did not release a reserve at whole tool blocks");
        object call3=new{role="assistant",tool_calls=new[]{new{id="c"}}};object result3=new{role="tool",tool_call_id="c",content="new-1"};
        messages.Add(call3);messages.Add(result3);
        selected=await AgentWorkingSelection.SelectAsync(messages,2,20,Count,Fits,CancellationToken.None,cursor,"work-window");
        Check(selected.Messages.Any(m=>ReferenceEquals(m,call3))&&selected.Messages.Any(m=>ReferenceEquals(m,result3))&&
            !selected.Messages.Any(m=>ReferenceEquals(m,call1)||ReferenceEquals(m,result1)),
            "working boundary reintroduced old operations or split a tool exchange");
    }

    static void Check(bool condition,string message){if(!condition)throw new Exception(message);}
}
