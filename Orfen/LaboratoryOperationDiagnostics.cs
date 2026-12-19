using System.Text.RegularExpressions;

namespace Orfen;

internal static class LaboratoryOperationDiagnostics
{
    static readonly Regex Assignments=new("""(?i)(["']?\b(?:OPENAI_API_KEY|API[_-]?KEY|ACCESS[_-]?TOKEN|REFRESH[_-]?TOKEN|AUTHORIZATION|TOKEN|PASSWORD|PASSWD|CLIENT[_-]?SECRET|SECRET|PRIVATE[_-]?KEY)\b["']?\s*[:=]\s*)(?:"(?:\\.|[^"])*"|'[^']*'|[^\s,;}&]+)""",RegexOptions.Compiled|RegexOptions.CultureInvariant);
    static readonly Regex Bearer=new(@"(?i)\bBearer\s+[A-Za-z0-9._~+/-]+=*",RegexOptions.Compiled|RegexOptions.CultureInvariant);
    static readonly Regex CommonToken=new(@"\b(?:sk-(?:proj-)?[A-Za-z0-9_-]{16,}|gh[pousr]_[A-Za-z0-9_]{20,}|github_pat_[A-Za-z0-9_]{20,}|AIza[A-Za-z0-9_-]{30,})\b",RegexOptions.Compiled|RegexOptions.CultureInvariant);

    public static string? Redact(string? value)
    {
        if(value is null)return null;
        return CommonToken.Replace(Bearer.Replace(Assignments.Replace(value,"$1[REDACTED]"),"Bearer [REDACTED]"),"[REDACTED]");
    }

    public static void RedactSensitiveFields(LaboratoryOperation operation)
    {
        operation.Parameters=Redact(operation.Parameters)??string.Empty;
        operation.Result=Redact(operation.Result)??string.Empty;
        operation.Before=Redact(operation.Before);
        operation.After=Redact(operation.After);
        operation.DiagnosticDetail=Redact(operation.DiagnosticDetail);
        operation.ResultSentToModel=Redact(operation.ResultSentToModel);
    }
}
