namespace Orfen;

public enum OrfenInteractionFeature
{
    UserInstructions, Agent, Tools, MemoryRead, MemoryWrite,
    InitialAnalysis, PeriodicAnalysis, TaskObservation, EvidenceObservation, ToolRecovery
}

// One policy applies before selecting the existing chat or agent request path.
// Saved feature preferences remain untouched while Clean Mode is active.
public sealed record ModelInteractionPolicy
{
    public bool CleanMode { get; set; }
    public ModelInteractionPolicy(bool cleanMode = true) => CleanMode = cleanMode;
    public bool Allows(OrfenInteractionFeature feature)
        => Enum.IsDefined(feature) && !CleanMode;

    public bool UseAgent(bool requested) => requested && Allows(OrfenInteractionFeature.Agent);

    public IReadOnlyList<ChatMessage> ChatHistory(IReadOnlyList<ChatMessage> messages)
        => CleanMode ? messages.Where(m => m.role is "user" or "assistant").ToArray() : messages;

    public (string Common, string Chat) UserInstructions(string? common, string? chat)
        => Allows(OrfenInteractionFeature.UserInstructions) ? (common ?? "", chat ?? "") : ("", "");
}
