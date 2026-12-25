using System.IO;

namespace Orfen;

// Mutations keep a single linear history. A changed turn invalidates everything after it.
internal static class ChatMessageActions
{
    internal static bool CanMutate(ChatSession chat, bool busy, bool agent, bool hybrid, string archiveRoot)
    {
        if(busy||agent||hybrid||chat.Messages.Any(m=>m.role=="activity"||m.AgentIteration.HasValue))return false;
        if(chat.Messages.Where(m=>m.role=="assistant"&&!string.IsNullOrEmpty(m.ModelKey))
            .Select(m=>m.ModelKey).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).Count()>1)return false;
        // Agent archives and task memory refer to immutable message IDs. Even a damaged archive
        // must prevent mutation, since its links cannot safely be reconstructed here.
        if(Directory.Exists(Path.Combine(archiveRoot,"Tasks",chat.Id.ToString("N"))))return false;
        return !chat.Messages.Any(m=>Directory.Exists(Path.Combine(archiveRoot,m.Id.ToString("N"))));
    }

    internal static int Index(ChatSession chat,Guid id)=>chat.Messages.FindIndex(m=>m.Id==id);
    internal static int Edit(ChatSession chat,Guid id,string text)
    {
        int i=Index(chat,id);
        if(i<0||chat.Messages[i].role!="user"||string.IsNullOrWhiteSpace(text))throw new InvalidOperationException("Invalid user message.");
        int removed=chat.Messages.Count-i-1;
        chat.Messages[i]=chat.Messages[i] with {content=text};
        RemoveSuffix(chat,i+1);
        return removed;
    }
    internal static void Delete(ChatSession chat,Guid id)
    {
        int i=Index(chat,id);
        if(i<0)throw new InvalidOperationException("Message not found.");
        RemoveSuffix(chat,i);
    }
    internal static ChatMessage PrepareRegeneration(ChatSession chat,Guid id)
    {
        int i=Index(chat,id);
        if(i<1||chat.Messages[i].role!="assistant"||chat.Messages[i-1].role!="user")
            throw new InvalidOperationException("Response has no preceding user message.");
        var prompt=chat.Messages[i-1];
        RemoveSuffix(chat,i);
        return prompt;
    }
    static void RemoveSuffix(ChatSession chat,int start)
    {
        var ids=chat.Messages.Skip(start).Select(m=>m.Id).ToHashSet();
        chat.Messages.RemoveRange(start,chat.Messages.Count-start);
        chat.Measurements.RemoveAll(m=>ids.Contains(m.MessageId));
    }
    internal static IReadOnlyList<ChatMessage> Search(ChatSession chat,string query)=>string.IsNullOrWhiteSpace(query)
        ?Array.Empty<ChatMessage>():chat.Messages.Where(m=>m.role is "user" or "assistant"&&
            m.content.Contains(query.Trim(),StringComparison.CurrentCultureIgnoreCase)).ToArray();
    internal static string ExportMarkdown(ChatSession chat)
    {
        var result=new System.Text.StringBuilder();
        result.Append("# ").AppendLine(chat.Title.Replace('\r',' ').Replace('\n',' ')).AppendLine();
        foreach(var m in chat.Messages.Where(m=>m.role is "user" or "assistant" or "activity"))
        {
            string author=m.role=="user"?AppText.UserSender:m.role=="activity"?"Activity":ChatAttribution.Label(m);
            result.Append("## ").AppendLine(author.Replace('\r',' ').Replace('\n',' ')).AppendLine();
            result.AppendLine(m.content).AppendLine();
        }
        return result.ToString();
    }

    internal static string FormatConversation(ChatSession chat,string? activeResponse=null,string? activeAuthor=null)
    {
        var result=new System.Text.StringBuilder();
        foreach(var message in chat.Messages)
        {
            if(result.Length>0)result.AppendLine().AppendLine();
            string author=message.role switch
            {
                "user"=>AppText.UserSender,
                "activity"=>AppText.Pick("Активность","Activity"),
                "assistant"=>ChatAttribution.Label(message),
                _=>message.role
            };
            result.AppendLine(author).Append(message.content);
        }
        if(!string.IsNullOrWhiteSpace(activeResponse))
        {
            if(result.Length>0)result.AppendLine().AppendLine();
            result.AppendLine(string.IsNullOrWhiteSpace(activeAuthor)?AppText.ModelSender:activeAuthor).Append(activeResponse);
        }
        var statistics=ChatStatisticsFormatter.Format(chat.Measurements);
        if(!string.IsNullOrWhiteSpace(statistics))
        {
            if(result.Length>0)result.AppendLine().AppendLine();
            result.Append(statistics);
        }
        return result.ToString();
    }
}
