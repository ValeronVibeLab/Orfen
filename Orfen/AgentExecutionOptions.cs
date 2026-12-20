namespace Orfen;

public sealed record AgentExecutionOptions(int MaxIterations=0,int MaxSeconds=0,int PreparationTimeoutSeconds=30)
{
    internal bool IterationLimitReached(int completed)=>MaxIterations>0&&completed>=MaxIterations;
}
