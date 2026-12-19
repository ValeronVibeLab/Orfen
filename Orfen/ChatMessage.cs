namespace Orfen; public record ChatMessage(string role,string content) { public Guid Id { get; init; } = Guid.NewGuid(); public long? AgentIteration {get;init;} }
