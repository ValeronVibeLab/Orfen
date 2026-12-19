namespace Orfen;

public static class LaboratoryGenerationBudget
{
    public const int PreferredMaxTokens=32_768;
    const int ContextReserve=1_024;

    public static int DeliveryGenerationReserve(int available)=>Math.Min(4096,Math.Max(0,available/4));

    public static int Calculate(int contextSize,int serializedRequestCharacters)
    {
        // JSON characters are not tokens.  Treating every character as one
        // token reduced the budget to 1 for normal tool schemas at ctx=8192.
        // A conservative 4 chars/token estimate leaves room for generation;
        // the server still enforces the real context limit.
        var estimatedInputTokens=(Math.Max(0,serializedRequestCharacters)+3)/4;
        var available=(long)contextSize-ContextReserve-estimatedInputTokens;
        return (int)Math.Clamp(available,0,PreferredMaxTokens);
    }
}
