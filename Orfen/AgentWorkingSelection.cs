using System.Text.Json;

namespace Orfen;

// Projects the live transcript without modifying the archive or the agent's state.
// User additions and memory metadata remain pinned; tool calls and replies are atomic.
internal static class AgentWorkingSelection
{
    internal sealed record Result(object[] Messages,long Tokens,int ExcludedBlocks);
    internal static async Task<Result> SelectAsync(IReadOnlyList<object> messages,int protectedCount,int limit,
        Func<IReadOnlyList<object>,CancellationToken,Task<long>> count,
        Func<IReadOnlyList<object>,CancellationToken,Task<bool>> fits,CancellationToken token)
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
        // Find the longest suffix within the hard working limit and model window.
        // Pinned instructions and user messages are checked by fits, separately.
        int start=blocks.Length,lo=0,hi=blocks.Length;
        while(lo<=hi)
        {
            int mid=lo+(hi-lo)/2;
            if(await Size(mid)<=limit && await fits(Build(mid),token))
            {start=mid;hi=mid-1;}
            else lo=mid+1;
        }
        return new(Build(start),await Size(start),start);
    }
}
