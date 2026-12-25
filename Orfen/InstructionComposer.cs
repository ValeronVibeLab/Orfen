using System.Text.Json;
using System.Text.Json.Nodes;

namespace Orfen;

public static class InstructionComposer
{
    public static IReadOnlyList<ChatMessage> FullDevelopmentHistory(IReadOnlyList<ChatMessage> saved,bool includeHistory,string? common,string? chat)
    {
        var result=new List<ChatMessage>();
        var instructions=Compose(common,chat);
        if(!string.IsNullOrWhiteSpace(instructions))result.Add(new ChatMessage("system",instructions));
        if(includeHistory)result.AddRange(saved.Where(m=>m.role is not ("system" or "activity")));
        else if(saved.LastOrDefault(m=>m.role=="user") is { } last)result.Add(last);
        return result;
    }
    public static string Compose(string? commonInstructions,string? chatInstructions,string? participantInstructions=null)
    {
        string common=commonInstructions?.Trim()??"", chat=chatInstructions?.Trim()??"";
        if(string.Equals(common,chat,StringComparison.Ordinal))chat="";
        var parts=new List<string>();
        if(!string.IsNullOrWhiteSpace(participantInstructions))parts.Add(participantInstructions);
        if(common.Length>0)parts.Add("# Общие инструкции пользователя\n"+common);
        if(chat.Length>0)
        {
            string priority=common.Length>0?"\nПри противоречии общих инструкций и инструкций текущего чата приоритет имеют инструкции текущего чата.":"";
            parts.Add("# Инструкции текущего чата"+priority+"\n"+chat);
        }
        return string.Join("\n\n",parts);
    }

    // Some GGUF templates cannot represent system messages. Adapt only the
    // leading instruction, leaving assistant calls and tool results intact.
    public static IReadOnlyList<object> AdaptForTemplate(IReadOnlyList<object> messages,bool supportsSystemRole)
    {
        if(supportsSystemRole || messages.Count==0)return messages;
        static JsonObject Node(object message)=>JsonSerializer.SerializeToNode(message) as JsonObject
            ??throw new InvalidOperationException("Invalid conversation message.");
        var first=Node(messages[0]);
        if(first["role"]?.GetValue<string>()!="system")return messages;
        if(first["content"] is not JsonValue content || !content.TryGetValue<string>(out var instruction))
            throw new InvalidOperationException(AppText.Pick("Шаблон GGUF не поддерживает эти системные инструкции.","The GGUF template cannot adapt these system instructions."));
        var adapted=messages.ToList();
        string prefix="Инструкции для этого диалога:\n"+instruction;
        if(messages.Count>1)
        {
            var next=Node(messages[1]);
            if(next["role"]?.GetValue<string>()=="user" && next["content"] is JsonValue user &&
                user.TryGetValue<string>(out var text))
            {
                next["content"]=prefix+"\n\nЗапрос пользователя:\n"+text;
                adapted[1]=next;adapted.RemoveAt(0);return adapted;
            }
        }
        first["role"]="user";first["content"]=prefix;adapted[0]=first;
        return adapted;
    }
}
