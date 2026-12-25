using System.IO;
using System.Text.Json;
using Orfen;

static class ChatMessageActionChecks
{
    static void Check(bool condition,string message){if(!condition)throw new Exception(message);}
    public static void Run()
    {
        string originalLanguage=AppText.Language;
        try
        {
            foreach(var language in new[]{"ru","en"})
            {
                AppText.Language=language;
                Check(ChatAttribution.ChatHeaderLabel(AppText.UserSender,true)==AppText.UserLabel,"chat user header should omit the colon");
                Check(ChatAttribution.ChatHeaderLabel($"{AppText.ModelSender} · gpt-example",false)=="gpt-example","chat model header should omit the generic model prefix");
                Check(ChatAttribution.ChatHeaderLabel(AppText.ModelSender,false)==AppText.DefaultModelLabel,"unknown model header should use the localized neutral model label");
            }
        }
        finally{AppText.Language=originalLanguage;}
        string root=Path.Combine(Path.GetTempPath(),"Orfen-chat-actions-check-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var user=new ChatMessage("user","Привет **мир**");
            var reply=new ChatMessage("assistant","Ответ `code`\n\n```py\n  pass\n```"){ModelKey="one",ModelName="One"};
            var next=new ChatMessage("user","Next");var last=new ChatMessage("assistant","Later"){ModelKey="one",ModelName="One"};
            ChatSession Make()=>new(){Title="Test",Messages=[user,reply,next,last],Measurements=[new(){MessageId=reply.Id},new(){MessageId=last.Id}]};
            var chat=Make();
            Check(ChatMessageActions.CanMutate(chat,false,false,false,root),"ordinary chat blocked");
            Check(!ChatMessageActions.CanMutate(chat,true,false,false,root)&&!ChatMessageActions.CanMutate(chat,false,true,false,root)&&!ChatMessageActions.CanMutate(chat,false,false,true,root),"busy/agent/hybrid guard");
            chat.Messages.Add(new("assistant","other"){ModelKey="two"});Check(!ChatMessageActions.CanMutate(chat,false,false,false,root),"mixed authors guard");
            chat=Make();Directory.CreateDirectory(Path.Combine(root,user.Id.ToString("N")));
            Check(!ChatMessageActions.CanMutate(chat,false,false,false,root),"archive guard");Directory.Delete(Path.Combine(root,user.Id.ToString("N")));
            Directory.CreateDirectory(Path.Combine(root,"Tasks",chat.Id.ToString("N")));
            Check(!ChatMessageActions.CanMutate(chat,false,false,false,root),"task memory guard");
            chat=Make();Check(ChatMessageActions.Search(chat,"МИР").Single().Id==user.Id,"case-insensitive search");
            Check(ChatMessageActions.Search(chat,"").Count==0,"empty search");
            string export=ChatMessageActions.ExportMarkdown(chat);Check(export.Contains(reply.content)&&export.Contains("One"),"export original Markdown and author");
            var other=new ChatMessage("assistant","Cloud reply"){ModelKey="openai:gpt-example",ModelName="gpt-example"};
            var unknown=new ChatMessage("assistant","Old reply");
            chat.Messages.Add(other);chat.Messages.Add(unknown);
            string copied=ChatMessageActions.FormatConversation(chat,"streaming","Модель · Current");
            Check(copied.Contains("One")&&copied.Contains("gpt-example")&&copied.Contains("Current"),"copy did not preserve saved and active model names");
            Check(copied.Contains(AppText.ModelSender)&&copied.Contains("Old reply")&&!copied.Contains("Current"+Environment.NewLine+"Old reply"),"unknown legacy author was assigned a model");
            string fullExport=ChatMessageActions.ExportMarkdown(chat);
            Check(fullExport.Contains("gpt-example")&&fullExport.Contains(AppText.ModelSender)&&fullExport.Contains("Old reply"),"export lost saved author or assigned one to an unattributed message");
            chat=Make();
            Check(ChatMessageActions.Edit(chat,user.Id,"Edited **text**")==3,"edit suffix count");
            Check(chat.Messages.Count==1&&chat.Messages[0].Id==user.Id&&chat.Measurements.Count==0,"edit removes dependent history and metrics");
            var restored=JsonSerializer.Deserialize<ChatSession>(JsonSerializer.Serialize(chat))!;
            Check(restored.Messages.Single().content=="Edited **text**"&&restored.Messages.Single().Id==user.Id,"round trip");
            Check(new ModelInteractionPolicy().ChatHistory(restored.Messages).Single().content=="Edited **text**","model history uses edited text");
            chat=Make();var prompt=ChatMessageActions.PrepareRegeneration(chat,reply.Id);
            Check(prompt.Id==user.Id&&chat.Messages.Count==1&&chat.Measurements.Count==0,"regeneration uses original prompt without duplicates");
            chat=Make();ChatMessageActions.Delete(chat,next.Id);Check(chat.Messages.Count==2&&chat.Measurements.Count==1&&chat.Messages.Last().Id==reply.Id,"delete suffix");
            bool rejected=false;try{ChatMessageActions.Edit(chat,reply.Id,"bad");}catch(InvalidOperationException){rejected=true;}Check(rejected,"assistant edit rejected");
        }
        finally{Directory.Delete(root,true);}
    }
}
