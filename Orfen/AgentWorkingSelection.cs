using System.Text.Json;

namespace Orfen;

// Projects the live transcript without modifying the archive or the agent's state.
// User additions and memory metadata remain pinned; tool calls and replies are atomic.
internal static class AgentWorkingSelection
{
    internal sealed record Result(object[] Messages,long Tokens,int ExcludedBlocks);
    internal static async Task<Result> SelectAsync(IReadOnlyList<object> messages,int protectedCount,int limit,
        Func<IReadOnlyList<object>,CancellationToken,Task<long>> count,
        Func<IReadOnlyList<object>,CancellationToken,Task<bool>> fits,CancellationToken token,
        HistoryWindowCursor? window=null,string? selectionRevision=null)
    {
        if(protectedCount<0||protectedCount>messages.Count||limit<1)throw new ArgumentOutOfRangeException();
        var units=new List<(bool Pinned,List<object> Items)>();
        for(int i=protectedCount;i<messages.Count;i++)
        {
            token.ThrowIfCancellationRequested();
            var node=JsonSerializer.SerializeToElement(messages[i]);
            string? role=node.TryGetProperty("role",out var r)?r.GetString():null;
            if(role=="tool" && units.Count>0 && !units[^1].Pinned)
                units[^1].Items.Add(messages[i]);
            else
                units.Add((role is "user" or "system" or "developer",new(){messages[i]}));
        }
        var blocks=units.Where(u=>!u.Pinned).ToArray();
        async Task<long> Size(int first)
        {
            var items=blocks.Skip(first).SelectMany(b=>b.Items).ToArray();
            return items.Length==0?0:await count(items,token);
        }
        object[] Build(int first)
        {
            int n=0;
            return messages.Take(protectedCount).Concat(units.Where(u=>u.Pinned||n++>=first).SelectMany(u=>u.Items)).ToArray();
        }
        int start=0;
        if(window!=null)
        {
            window.Prepare(selectionRevision??string.Empty);
            if(window.WorkingAnchor!=null)
                for(int i=0;i<blocks.Length;i++)
                    if(blocks[i].Items.Any(item=>ReferenceEquals(item,window.WorkingAnchor)))
                    {start=i+(window.WorkingAnchorAfter?1:0);break;}
        }
        start=await HistoryWindowBoundary.TrimAfterOverflowAsync(start,blocks.Length,limit,(first,_)=>Size(first),token);
        async Task<bool> Fits(int first)=>await Size(first)<=limit&&await fits(Build(first),token);
        if(start<blocks.Length&&!await Fits(start))
            start=await HistoryWindowBoundary.TrimToTargetAsync(start,blocks.Length,
                (long)Math.Floor(limit*HistoryWindowBoundary.RetainedFraction),(first,_)=>Size(first),token);
        int? hardStart=await HistoryWindowBoundary.FindEarliestFittingAsync(start,blocks.Length,Fits,token);
        start=hardStart??blocks.Length;
        if(window!=null)
        {
            if(blocks.Length==0)window.SetWorkingBoundary(null);
            else if(start<blocks.Length)window.SetWorkingBoundary(blocks[start].Items[0]);
            else window.SetWorkingBoundary(blocks[^1].Items[0],true);
        }
        return new(Build(start),await Size(start),start);
    }
}

internal sealed record AgentDialogueTurn(Guid Id,IReadOnlyList<object> Messages);
internal sealed record AgentDialogueSelection(object[] Messages,int Start,long HistoryTokens,int ExcludedMessages);

internal static class AgentDialogueHistorySelection
{
    internal static async Task<AgentDialogueSelection> SelectAsync(IReadOnlyList<AgentDialogueTurn> turns,int? historyLimit,
        HistoryWindowCursor window,string revision,
        Func<IReadOnlyList<object>,CancellationToken,Task<long>> countHistory,
        Func<IReadOnlyList<object>,CancellationToken,Task<bool>> fits,
        Func<CancellationToken,Task<long>> hardHistoryCapacity,CancellationToken token)
    {
        int current=Math.Max(0,turns.Count-1);var ids=turns.Select(t=>t.Id).ToArray();
        int start=HistoryWindowBoundary.ResolveStart(ids,current,window,revision);
        async Task<long> Size(int first)
        {
            int count=Math.Max(0,current-first);if(count==0)return 0;
            var history=turns.Skip(first).Take(count).SelectMany(t=>t.Messages).ToArray();
            return await countHistory(history,token);
        }
        if(historyLimit is > 0)
            start=await HistoryWindowBoundary.TrimAfterOverflowAsync(start,current,historyLimit.Value,(first,_)=>Size(first),token);
        if(start<turns.Count&&!await fits(turns.Skip(start).SelectMany(t=>t.Messages).ToArray(),token))
        {
            long available=Math.Max(0,await hardHistoryCapacity(token));
            long target=(long)Math.Floor(available*HistoryWindowBoundary.RetainedFraction);
            start=await HistoryWindowBoundary.TrimToTargetAsync(start,current,target,(first,_)=>Size(first),token);
        }
        async Task<bool> Fits(int first)=>await fits(turns.Skip(first).SelectMany(t=>t.Messages).ToArray(),token);
        int? hardStart=await HistoryWindowBoundary.FindEarliestFittingAsync(start,current,Fits,token);
        if(hardStart is null)throw new LaboratoryContextLimitException(AppText.Pick(
            "Текущий запрос и обязательные инструкции не помещаются в контекст модели.",
            "The current request and required instructions do not fit the model context."));
        start=hardStart.Value;
        if(ids.Length>0)window.SetBoundary(ids[Math.Min(start,ids.Length-1)]);
        return new(turns.Skip(start).SelectMany(t=>t.Messages).ToArray(),start,await Size(start),turns.Take(start).Sum(t=>t.Messages.Count));
    }
}
