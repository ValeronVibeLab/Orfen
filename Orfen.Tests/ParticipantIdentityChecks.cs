using System.Text.Json;
using Orfen;

internal static class ParticipantIdentityChecks
{
    static void Check(bool condition,string message)
    {
        if(!condition)throw new Exception(message);
    }

    static ModelExecutionTarget ApiTarget(string participantId,string model)
        =>new(participantId,ModelSourceKind.OpenAiApi,model,model,"openai:"+model);

    static ModelExecutionTarget GgufTarget(string participantId,string model)
        =>new(participantId,ModelSourceKind.LocalGguf,model,model,ModelIdentity.FromPath(model).Key);

    internal static void Unit()
    {
        var preferences=new AppPreferences();
        var first=preferences.AddOpenAiParticipant();
        var second=preferences.AddOpenAiParticipant();
        preferences.SetOpenAiModelReference(ModelParticipantCatalog.ApiParticipantId,"gpt-6-luna");
        preferences.SetOpenAiModelReference(first.ParticipantId,"gpt-6-luna");
        preferences.SetOpenAiModelReference(second.ParticipantId,"gpt-6-luna");

        var apiTargets=new[]{
            ApiTarget(ModelParticipantCatalog.ApiParticipantId,"gpt-6-luna"),
            ApiTarget(first.ParticipantId,"gpt-6-luna"),
            ApiTarget(second.ParticipantId,"gpt-6-luna")
        };
        var initial=preferences.ResolveParticipantIdentities(apiTargets);
        Check(initial.Select(x=>x.DisplayName).Distinct(StringComparer.OrdinalIgnoreCase).Count()==3&&
              initial.Select(x=>preferences.Participants.Single(p=>p.ParticipantId==x.ParticipantId).AutomaticNameOrdinal).Distinct().Count()==3,
            "Same-model participants must get distinct automatic names backed by stable ordinals.");
        Check(initial.Select(x=>x.DisplayName).SequenceEqual(new[]{"gpt-6-luna","gpt-6-luna (2)","gpt-6-luna (3)"}),
            "Same-model participants must use the model name for the first label and stable numeric suffixes for later instances.");
        Check(initial.Select(x=>x.Position).SequenceEqual(new[]{1,2,3})&&
              initial.Select(x=>x.ModelKey).All(x=>x=="openai:gpt-6-luna"),
            "Resolved identity must reuse the model key and derive position from the execution order.");
        var originalNames=initial.ToDictionary(x=>x.ParticipantId,x=>x.DisplayName,StringComparer.OrdinalIgnoreCase);

        Check(preferences.SetParticipantDisplayName(first.ParticipantId,"  Reviewer  "),
            "A custom display name should be assignable to an existing participant.");
        Check(preferences.SetParticipantDisplayName(second.ParticipantId,"Reviewer"),
            "A matching custom display name should be retained for later disambiguation.");
        var custom=preferences.ResolveParticipantIdentities(apiTargets);
        Check(custom[1].DisplayName=="Reviewer"&&custom[2].DisplayName=="Reviewer (2)"&&
              custom.Select(x=>x.DisplayName).Distinct(StringComparer.OrdinalIgnoreCase).Count()==3&&
              preferences.Participants.Single(x=>x.ParticipantId==first.ParticipantId).DisplayNameOverride=="Reviewer"&&
              preferences.Participants.Single(x=>x.ParticipantId==second.ParticipantId).DisplayNameOverride=="Reviewer (2)",
            "Duplicate custom names must keep the first saved name and persist a unique suffix for the later one.");

        Check(preferences.SetParticipantDisplayName(first.ParticipantId,null),"Reset to automatic name failed.");
        var reset=preferences.ResolveParticipantIdentities(apiTargets);
        Check(reset.Single(x=>x.ParticipantId==first.ParticipantId).DisplayName==originalNames[first.ParticipantId],
            "Clearing the override must restore the automatic display name.");
        preferences.SetParticipantDisplayName(second.ParticipantId,null);

        Check(preferences.SetParticipantDisplayName(first.ParticipantId,"gpt-6-luna (3)"),"A custom name may match another model's automatic name.");
        var customTakesPriority=preferences.ResolveParticipantIdentities(apiTargets);
        Check(customTakesPriority.Single(x=>x.ParticipantId==first.ParticipantId).DisplayName=="gpt-6-luna (3)"&&
              customTakesPriority.Single(x=>x.ParticipantId==second.ParticipantId).DisplayName=="gpt-6-luna (4)",
            "A user name must keep priority while the conflicting automatic name moves to a free suffix.");
        preferences.SetParticipantDisplayName(first.ParticipantId,null);
        var afterCustomReset=preferences.ResolveParticipantIdentities(apiTargets);
        Check(afterCustomReset.Single(x=>x.ParticipantId==first.ParticipantId).DisplayName==originalNames[first.ParticipantId]&&
              afterCustomReset.Single(x=>x.ParticipantId==second.ParticipantId).DisplayName=="gpt-6-luna (4)",
            "Reset must restore the owner's automatic name without renumbering another participant.");

        preferences.SetOpenAiModelReference(first.ParticipantId,"gpt-6-next");
        var changedModel=preferences.ResolveParticipantIdentities(new[]{apiTargets[0],ApiTarget(first.ParticipantId,"gpt-6-next"),apiTargets[2]});
        Check(changedModel.Single(x=>x.ParticipantId==first.ParticipantId).DisplayName=="gpt-6-next",
            "An automatic name must follow a model change.");
        preferences.SetParticipantDisplayName(first.ParticipantId,"Code reviewer");
        preferences.SetOpenAiModelReference(first.ParticipantId,"gpt-6-luna");
        Check(preferences.ResolveParticipantIdentities(apiTargets).Single(x=>x.ParticipantId==first.ParticipantId).DisplayName=="Code reviewer",
            "A custom name must survive model changes.");

        var reversed=preferences.ResolveParticipantIdentities(apiTargets.Reverse().ToArray());
        Check(reversed.All(x=>x.DisplayName==preferences.ResolveParticipantIdentities(apiTargets)
                  .Single(original=>original.ParticipantId==x.ParticipantId).DisplayName)&&
              reversed.Select(x=>x.Position).SequenceEqual(new[]{1,2,3}),
            "Reordering must change only computed positions, not participant names.");

        var mixed=preferences.ResolveParticipantIdentities(new[]{
            GgufTarget(ModelParticipantCatalog.LocalParticipantId,"gpt-6-luna"),apiTargets[0]
        });
        Check(mixed.Select(x=>x.DisplayName).Distinct(StringComparer.OrdinalIgnoreCase).Count()==2,
            "Equal automatic names across API and GGUF must be disambiguated.");
        string prompt=ModelParticipantPromptContext.Create(preferences.ResolveParticipantIdentities(apiTargets),0).ToPromptText();
        Check(prompt.Contains("Code reviewer",StringComparison.Ordinal)&&prompt.Contains(first.ParticipantId,StringComparison.Ordinal)&&
              prompt.Contains(second.ParticipantId,StringComparison.Ordinal),
            "Development participant metadata must use the persisted display names and stable IDs.");

        var authored=new ChatMessage("assistant","Earlier response")
        {ParticipantId=first.ParticipantId,ModelKey="openai:gpt-6-luna",ModelName="gpt-6-luna",ParticipantDisplayName="Name at creation"};
        var authoredRoundTrip=JsonSerializer.Deserialize<ChatMessage>(JsonSerializer.Serialize(authored))??throw new Exception("Chat message attribution did not round-trip.");
        Check(authoredRoundTrip.ParticipantId==first.ParticipantId&&authoredRoundTrip.ParticipantDisplayName=="Name at creation"&&
              ChatAttribution.Label(authoredRoundTrip).Contains("Name at creation",StringComparison.Ordinal)&&
              ChatAttribution.Label(authoredRoundTrip).Contains("gpt-6-luna",StringComparison.Ordinal),
            "Historical chat authorship must preserve the display-name snapshot and actual model label.");
        var legacyAuthored=new ChatMessage("assistant","Legacy reply"){ParticipantId=first.ParticipantId,ModelKey="openai:gpt-6-luna",ModelName="gpt-6-luna"};
        Check(ChatAttribution.Label(legacyAuthored).Contains("gpt-6-luna",StringComparison.Ordinal)&&
              !ChatAttribution.Label(legacyAuthored).Contains("Code reviewer",StringComparison.Ordinal),
            "Legacy messages without a display-name snapshot must use their saved model name, not a guessed current name.");
        var measurement=new ModelResponseMeasurement{MessageId=authored.Id,ParticipantId=first.ParticipantId,ModelKey="openai:gpt-6-luna",
            ModelName="gpt-6-luna",ParticipantDisplayName="Name at creation",InputTokens=12,OutputTokens=3};
        Check(ChatStatisticsFormatter.FormatMessage(measurement)?.Contains("Name at creation · gpt-6-luna",StringComparison.Ordinal)==true&&
              ChatStatisticsFormatter.Format([measurement])?.Contains("Name at creation · gpt-6-luna",StringComparison.Ordinal)==true,
            "Statistics must show the display-name snapshot alongside the actual model while retaining participant grouping.");
        var action=new LaboratoryOperation{ParticipantId=first.ParticipantId,ParticipantDisplayName="Name at creation",ModelName="gpt-6-luna",Actor="Orfen",Tool="read_file"};
        var actionRoundTrip=JsonSerializer.Deserialize<LaboratoryOperation>(JsonSerializer.Serialize(action))!;
        Check(actionRoundTrip.ParticipantId==first.ParticipantId&&actionRoundTrip.ParticipantDisplayName=="Name at creation"&&
              actionRoundTrip.Summary.Contains("Name at creation · gpt-6-luna",StringComparison.Ordinal),
            "Development actions must persist their display-name snapshot and actual model separately from technical authorship.");
        var survivingNames=preferences.ResolveParticipantIdentities(new[]{apiTargets[0],apiTargets[2]})
            .ToDictionary(x=>x.ParticipantId,x=>x.DisplayName,StringComparer.OrdinalIgnoreCase);
        int retiredOrdinal=preferences.Participants.Single(x=>x.ParticipantId==first.ParticipantId).AutomaticNameOrdinal!.Value;
        Check(preferences.RemoveOpenAiParticipant(first.ParticipantId)&&authored.ParticipantId==first.ParticipantId&&
              ChatAttribution.Label(authored).Contains("Name at creation",StringComparison.Ordinal),
            "Removing or renaming a participant must not rewrite earlier message authorship or its saved display label.");
        var replacement=preferences.AddOpenAiParticipant();
        preferences.SetOpenAiModelReference(replacement.ParticipantId,"gpt-6-luna");
        var afterReplacement=preferences.ResolveParticipantIdentities(new[]{apiTargets[0],apiTargets[2],ApiTarget(replacement.ParticipantId,"gpt-6-luna")});
        Check(replacement.ParticipantId!=first.ParticipantId&&replacement.AutomaticNameOrdinal.GetValueOrDefault()>retiredOrdinal&&
              preferences.RetiredParticipantIds.Contains(first.ParticipantId,StringComparer.OrdinalIgnoreCase)&&
              afterReplacement.All(x=>x.DisplayName==survivingNames.GetValueOrDefault(x.ParticipantId)||x.ParticipantId==replacement.ParticipantId)&&
              afterReplacement.Select(x=>x.DisplayName).Distinct(StringComparer.OrdinalIgnoreCase).Count()==3,
            "Removal and re-add must use a new technical ID and a never-reused display ordinal.");
        var removedAuthorView=ChatAttribution.ForParticipantRecipient([authored],afterReplacement[0],afterReplacement);
        Check(removedAuthorView.Single().role=="user"&&removedAuthorView.Single().content.Contains(first.ParticipantId,StringComparison.Ordinal)&&
              !removedAuthorView.Single().content.Contains(replacement.ParticipantId,StringComparison.Ordinal),
            "A reply by a removed participant must retain its historical ID without being attributed to a replacement participant.");

        preferences.SetParticipantDisplayName(second.ParticipantId,"Persistent name");
        var serialized=JsonSerializer.Serialize(preferences);
        var restored=JsonSerializer.Deserialize<AppPreferences>(serialized)??throw new Exception("Participant preferences did not deserialize.");
        restored.NormalizeOpenAiProfiles();restored.NormalizeParticipantIdentity();
        Check(restored.Participants.Single(x=>x.ParticipantId==second.ParticipantId).DisplayNameOverride=="Persistent name"&&
              restored.Participants.Single(x=>x.ParticipantId==second.ParticipantId).AutomaticDisplayName==
                  preferences.Participants.Single(x=>x.ParticipantId==second.ParticipantId).AutomaticDisplayName&&
              restored.Participants.Single(x=>x.ParticipantId==second.ParticipantId).AutomaticNameOrdinal==
                  preferences.Participants.Single(x=>x.ParticipantId==second.ParticipantId).AutomaticNameOrdinal&&
              restored.NextAutomaticNameOrdinal==preferences.NextAutomaticNameOrdinal,
            "Custom names and ordinal allocation must persist through settings serialization.");

        var oldRoster=new[]{
            new ModelParticipantSettings{ParticipantId="openai-api:z-old",SourceKind=ModelSourceKind.OpenAiApi},
            new ModelParticipantSettings{ParticipantId=ModelParticipantCatalog.ApiParticipantId,SourceKind=ModelSourceKind.OpenAiApi},
            new ModelParticipantSettings{ParticipantId=ModelParticipantCatalog.LocalParticipantId,SourceKind=ModelSourceKind.LocalGguf},
            new ModelParticipantSettings{ParticipantId="openai-api:a-old",SourceKind=ModelSourceKind.OpenAiApi}
        };
        AppPreferences Migrate(IEnumerable<ModelParticipantSettings> roster)
        {
            var old=JsonSerializer.Deserialize<AppPreferences>(JsonSerializer.Serialize(new{Participants=roster}))
                ??throw new Exception("Legacy participant profile failed to deserialize.");
            old.NormalizeParticipantIdentity();
            return old;
        }
        var migrated=Migrate(oldRoster);
        var migratedReordered=Migrate(oldRoster.Reverse());
        var ordinals=migrated.Participants.ToDictionary(x=>x.ParticipantId,x=>x.AutomaticNameOrdinal,StringComparer.OrdinalIgnoreCase);
        Check(migrated.Participants.All(x=>x.AutomaticNameOrdinal>0)&&
              migratedReordered.Participants.All(x=>ordinals[x.ParticipantId]==x.AutomaticNameOrdinal)&&
              migrated.Participants.All(x=>!string.IsNullOrWhiteSpace(x.AutomaticDisplayName))&&
              migrated.Participants.ToDictionary(x=>x.ParticipantId,x=>x.AutomaticDisplayName,StringComparer.OrdinalIgnoreCase)
                  .All(pair=>migratedReordered.Participants.Single(x=>x.ParticipantId==pair.Key).AutomaticDisplayName==pair.Value),
            "Legacy profiles must gain deterministic ordinals and persisted automatic names independent of participant order.");

        var suffixCollision=new AppPreferences();
        var customSuffix=suffixCollision.AddOpenAiParticipant();
        suffixCollision.SetParticipantDisplayName(customSuffix.ParticipantId,"gpt-6-luna (2)");
        var firstModel=suffixCollision.AddOpenAiParticipant();
        suffixCollision.SetOpenAiModelReference(firstModel.ParticipantId,"gpt-6-luna");
        var secondModel=suffixCollision.AddOpenAiParticipant();
        suffixCollision.SetOpenAiModelReference(secondModel.ParticipantId,"gpt-6-luna");
        Check(suffixCollision.Participants.Single(x=>x.ParticipantId==firstModel.ParticipantId).AutomaticDisplayName=="gpt-6-luna"&&
              suffixCollision.Participants.Single(x=>x.ParticipantId==secondModel.ParticipantId).AutomaticDisplayName=="gpt-6-luna (3)",
            "A user name that resembles a numeric suffix must not displace the first automatic model name; later instances should take the next free suffix.");
    }
}
