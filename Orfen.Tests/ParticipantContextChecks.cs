using System.Text;
using System.Text.Json;
using Orfen;

internal static class ParticipantContextChecks
{
    static void Check(bool condition,string message)
    {
        if(!condition)throw new Exception(message);
    }

    static ModelExecutionTarget Api(string id,string model)
        =>new(id,ModelSourceKind.OpenAiApi,model,"openai:"+model,"openai:"+model);

    static ModelExecutionTarget Gguf(string id,string path)
        =>new(id,ModelSourceKind.LocalGguf,path,path,ModelIdentity.FromPath(path).Key);

    internal static void Unit()
    {
        var preferences=new AppPreferences();
        var firstId=ModelParticipantCatalog.ApiParticipantId;
        var second=preferences.AddOpenAiParticipant();
        var secondId=second.ParticipantId;
        const string model="gpt-6-luna";
        preferences.SetOpenAiModelReference(firstId,model);
        preferences.SetOpenAiModelReference(secondId,model);
        preferences.SetParticipantDisplayName(firstId,"Luna Blue");
        var targets=new[]{Api(firstId,model),Api(secondId,model)};
        var identities=preferences.ResolveParticipantIdentities(targets);
        var firstContext=ModelParticipantPromptContext.Create(identities,0);
        var secondContext=ModelParticipantPromptContext.Create(identities,1);
        var singleIdentity=preferences.ResolveParticipantIdentities([targets[0]]);
        var singleContext=ModelParticipantPromptContext.Create(singleIdentity,0);
        Check(singleContext.CurrentParticipantId==firstId&&singleContext.Position==1&&singleContext.Participants.Count==1&&
              singleContext.ToIdentityPromptText().Contains("\"position\":1",StringComparison.Ordinal),
            "A single participant must receive its own identity as the only active sequence entry at position one.");
        string firstBlock=firstContext.ToIdentityPromptText(),secondBlock=secondContext.ToIdentityPromptText();
        string developmentBlock=firstContext.ToPromptText();
        Check(firstBlock.Contains(firstId,StringComparison.Ordinal)&&firstBlock.Contains(secondId,StringComparison.Ordinal)&&
              firstBlock.Contains("Luna Blue",StringComparison.Ordinal)&&firstBlock.Contains("gpt-6-luna",StringComparison.Ordinal)&&
              firstBlock.Contains("\"position\":1",StringComparison.Ordinal)&&secondBlock.Contains("\"position\":2",StringComparison.Ordinal),
            "Both same-model participants must receive their own identity and the complete ordered roster.");
        Check(firstContext.CurrentParticipantId==firstId&&secondContext.CurrentParticipantId==secondId&&
              firstContext.Participants.Select(x=>x.ParticipantId).SequenceEqual(secondContext.Participants.Select(x=>x.ParticipantId)),
            "The current identity must change per request while the sequence stays shared.");
        Check(developmentBlock.Contains(firstBlock[(firstBlock.IndexOf('{'))..],StringComparison.Ordinal),
            "Development must reuse the same identity JSON as ordinary chat.");
        var inspected=ContextComponents.Read(new ContextComponentInputs(Participants:identities,CurrentParticipantId:firstId));
        Check(inspected["hybrid"].Text==firstBlock,
            "The context inspector must report the unified identity block for the selected participant.");
        var customizedTemplates=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase){{"hybrid","User-customized hybrid instruction."}};
        string customizedIdentity=ModelParticipantPromptContext.AddExplicitHybridInstruction(firstBlock,customizedTemplates);
        var customizedInspection=ContextComponents.Read(new ContextComponentInputs(Participants:identities,CurrentParticipantId:firstId,
            ParticipantInstructionTemplates:customizedTemplates));
        Check(customizedIdentity.EndsWith("User-customized hybrid instruction.",StringComparison.Ordinal)&&
              customizedInspection["hybrid"].Text==customizedIdentity,
            "An explicit non-default hybrid instruction must be preserved in the actual context and Context Inspector.");
        Console.WriteLine("PARTICIPANT_CONTEXT_SAMPLE first="+firstBlock);
        Console.WriteLine("PARTICIPANT_CONTEXT_SAMPLE second="+secondBlock);

        var user=new ChatMessage("user","Compare the two proposals.");
        var firstReply=new ChatMessage("assistant","Proposal from A."){ParticipantId=firstId,ModelKey="openai:"+model,ModelName=model};
        var secondReply=new ChatMessage("assistant","Proposal from B."){ParticipantId=secondId,ModelKey="openai:"+model,ModelName=model};
        var history=new[]{user,firstReply,secondReply};
        var toFirst=ChatAttribution.ForParticipantRecipient(history,identities[0],identities);
        var toSecond=ChatAttribution.ForParticipantRecipient(history,identities[1],identities);
        Check(toFirst[0].role=="user"&&toFirst[1].role=="assistant"&&toFirst[1].content==firstReply.content&&
              toFirst[2].role=="user"&&toFirst[2].content.Contains(secondId,StringComparison.Ordinal)&&
              toFirst[2].content.Contains(identities[1].DisplayName,StringComparison.Ordinal),
            "The first same-model participant must retain its own assistant reply and see the second by exact ID and name.");
        Check(toSecond[0].role=="user"&&toSecond[0].content.Contains(firstId,StringComparison.Ordinal)&&
              toSecond[0].content.Contains("Luna Blue",StringComparison.Ordinal)&&toSecond[1].role=="assistant"&&
              toSecond[1].content==secondReply.content,
            "The second same-model participant must see the first as external and retain its own assistant role.");
        Console.WriteLine("PARTICIPANT_HISTORY_SAMPLE first="+JsonSerializer.Serialize(toFirst.Select(message=>new{message.role,message.content})));
        Console.WriteLine("PARTICIPANT_HISTORY_SAMPLE second="+JsonSerializer.Serialize(toSecond.Select(message=>new{message.role,message.content})));

        var ambiguousLegacy=new ChatMessage("assistant","Old response without participant metadata")
            {ModelKey="openai:"+model,ModelName=model};
        foreach(var identity in identities)
        {
            var view=ChatAttribution.ForParticipantRecipient([ambiguousLegacy],identity,identities);
            Check(view.Single().role=="user"&&view.Single().content.Contains("ambiguous legacy author",StringComparison.Ordinal)&&
                  !view.Single().content.Contains(firstId,StringComparison.Ordinal)&&!view.Single().content.Contains(secondId,StringComparison.Ordinal),
                "A legacy same-model response without ParticipantId must stay explicitly unattributed.");
        }
        string legacyArchiveRoot=Path.Combine(Path.GetTempPath(),"Orfen-ParticipantContext-legacy-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(legacyArchiveRoot);
        try
        {
            var legacyDevelopment=AgentHistoryArchive.RestoreDialogue(legacyArchiveRoot,Guid.NewGuid(),[ambiguousLegacy],"openai:"+model,true,secondId,
                firstContext.Participants);
            using var legacyDocument=JsonDocument.Parse(JsonSerializer.Serialize(legacyDevelopment.Messages));
            string legacyProjection=string.Join("\n",legacyDocument.RootElement.EnumerateArray().Select(item=>item.GetProperty("content").GetString()));
            Check(legacyProjection.Contains("ambiguous_legacy_author",StringComparison.Ordinal)&&
                  !legacyProjection.Contains(firstId,StringComparison.Ordinal)&&!legacyProjection.Contains(secondId,StringComparison.Ordinal),
                "Development must not assign a legacy same-model message to either participant without its ParticipantId.");
        }
        finally{if(Directory.Exists(legacyArchiveRoot))Directory.Delete(legacyArchiveRoot,true);}

        preferences.SetParticipantDisplayName(secondId,"Luna Green");
        var renamed=preferences.ResolveParticipantIdentities(targets);
        Check(renamed.Single(x=>x.ParticipantId==secondId).DisplayName=="Luna Green"&&
              renamed.Single(x=>x.ParticipantId==firstId).DisplayName=="Luna Blue",
            "Participant name changes must affect only the targeted identity.");
        var reordered=preferences.ResolveParticipantIdentities(targets.Reverse().ToArray());
        Check(reordered.Select(x=>x.Position).SequenceEqual(new[]{1,2})&&
              reordered.Single(x=>x.ParticipantId==firstId).DisplayName=="Luna Blue"&&
              reordered.Single(x=>x.ParticipantId==secondId).DisplayName=="Luna Green",
            "Reordering changes computed positions without changing names or ParticipantIds.");
        string localPath=Path.Combine(Path.GetTempPath(),"participant-context-sample.gguf");
        var mixed=preferences.ResolveParticipantIdentities([Gguf(ModelParticipantCatalog.LocalParticipantId,localPath),targets[0]]);
        string mixedBlock=ModelParticipantPromptContext.Create(mixed,0).ToIdentityPromptText();
        Check(mixedBlock.Contains("GGUF",StringComparison.Ordinal)&&mixedBlock.Contains("API",StringComparison.Ordinal)&&
              mixed.Select(x=>x.Target.Source).Distinct(StringComparer.OrdinalIgnoreCase).Count()==2,
            "The same identity block must cover mixed API and GGUF execution plans.");
        var localReply=new ChatMessage("assistant","GGUF answer."){ParticipantId=mixed[0].ParticipantId,ModelKey=mixed[0].ModelKey,ModelName=ModelIdentity.FromPath(localPath).Name};
        var apiReply=new ChatMessage("assistant","API answer."){ParticipantId=mixed[1].ParticipantId,ModelKey=mixed[1].ModelKey,ModelName=model};
        var mixedToLocal=ChatAttribution.ForParticipantRecipient([user,localReply,apiReply],mixed[0],mixed);
        var mixedToApi=ChatAttribution.ForParticipantRecipient([user,localReply,apiReply],mixed[1],mixed);
        Check(mixedToLocal.Any(message=>message.role=="assistant"&&message.content=="GGUF answer.")&&
              mixedToLocal.Any(message=>message.role=="user"&&message.content.Contains(mixed[1].ParticipantId,StringComparison.Ordinal))&&
              mixedToApi.Any(message=>message.role=="user"&&message.content.Contains(mixed[0].ParticipantId,StringComparison.Ordinal))&&
              mixedToApi.Any(message=>message.role=="assistant"&&message.content=="API answer."),
            "Mixed API/GGUF history must use the same ParticipantId-based self/external attribution.");

        string oldBlock=ChatAttribution.HybridInstructions(model,[model]);
        int oldBytes=Encoding.UTF8.GetByteCount(oldBlock),newBytes=Encoding.UTF8.GetByteCount(firstBlock);
        Console.WriteLine($"Participant identity block: prior_utf8={oldBytes}, unified_utf8={newBytes}, delta_utf8={newBytes-oldBytes}, prior_estimated_tokens={TextTokenEstimate.Count(oldBlock)}, unified_estimated_tokens={TextTokenEstimate.Count(firstBlock)}.");
        for(int index=0;index<identities.Count;index++)
        {
            var oldHistory=ChatAttribution.ForHybridRecipient(history,identities[index].ModelKey,identities[index].ParticipantId);
            var newHistory=ChatAttribution.ForParticipantRecipient(history,identities[index],identities);
            string oldContent=oldBlock+"\n"+string.Join("\n",oldHistory.Select(message=>message.role+":"+message.content));
            string newContent=(index==0?firstBlock:secondBlock)+"\n"+string.Join("\n",newHistory.Select(message=>message.role+":"+message.content));
            int priorEstimate=TextTokenEstimate.Count(oldContent),unifiedEstimate=TextTokenEstimate.Count(newContent);
            Console.WriteLine($"Participant request {index+1} content: prior_utf8={Encoding.UTF8.GetByteCount(oldContent)}, unified_utf8={Encoding.UTF8.GetByteCount(newContent)}, delta_utf8={Encoding.UTF8.GetByteCount(newContent)-Encoding.UTF8.GetByteCount(oldContent)}, prior_estimated_tokens={priorEstimate}, unified_estimated_tokens={unifiedEstimate}.");
        }

        string archiveRoot=Path.Combine(Path.GetTempPath(),"Orfen-ParticipantContext-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(archiveRoot);
        try
        {
            var actionMessage=new ChatMessage("assistant","Created the file.")
                {ParticipantId=firstId,ModelKey="openai:"+model,ModelName=model};
            Guid chatId=Guid.NewGuid(),operationId=Guid.NewGuid();
            var archive=new AgentHistoryArchive(archiveRoot,actionMessage.Id);
            archive.Record("dialogue-link",new{chatId,messageId=actionMessage.Id,modelKey=actionMessage.ModelKey,
                participantId=firstId,participantPosition=1,modelSource=ModelSourceKind.OpenAiApi,modelName=model});
            archive.Record("dialogue-assistant",new{role="assistant",tool_calls=new[]{new
            {id="call-1",type="function",function=new{name="write_file",arguments="{\"path\":\"note.txt\"}"}}}});
            archive.Record("dialogue-tool",new{id="call-1",operation_id=operationId,
                message=new{role="tool",tool_call_id="call-1",content="Created note.txt"},success=true,status="Succeeded"});
            var restored=AgentHistoryArchive.RestoreDialogue(archiveRoot,chatId,[actionMessage],"openai:"+model,true,secondId,
                firstContext.Participants);
            using var handoffDocument=JsonDocument.Parse(JsonSerializer.Serialize(restored.Messages));
            string handoff=string.Join("\n",handoffDocument.RootElement.EnumerateArray().Select(item=>item.GetProperty("content").GetString()));
            Console.WriteLine("PARTICIPANT_HANDOFF_SAMPLE="+handoff);
            Check(handoff.Contains(firstId,StringComparison.Ordinal)&&handoff.Contains("Luna Blue",StringComparison.Ordinal)&&
                  handoff.Contains("prior_participant_actions",StringComparison.Ordinal)&&handoff.Contains(operationId.ToString(),StringComparison.Ordinal)&&
                  handoff.Contains("\"position\":1",StringComparison.Ordinal),
                "Development handoff must carry the action author identity, position and operation reference: "+handoff);
            int actionBlockStart=handoff.IndexOf("prior_participant_actions",StringComparison.Ordinal);
            string actionBlock=handoff[actionBlockStart..];
            Check(actionBlock.Split(firstId,StringSplitOptions.None).Length==2&&
                  !actionBlock.Contains("absolute",StringComparison.OrdinalIgnoreCase),
                "Action authorship should be represented once per action block without duplicating participant metadata.");
        }
        finally
        {
            if(Directory.Exists(archiveRoot))Directory.Delete(archiveRoot,true);
        }
    }
}
