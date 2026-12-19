using System.Text.RegularExpressions;

namespace Orfen;

public enum TestRunStatus { Passed, Failed, Unknown, NotApplicable }
public sealed record TestRunSummary(TestRunStatus Status,int? Total=null,int? Passed=null,int? Failed=null);

public static class TestOutputParser
{
    static int Number(Match m,string group)=>int.Parse(m.Groups[group].Value,System.Globalization.CultureInfo.InvariantCulture);
    public static TestRunSummary Parse(string output,bool testsExpected=true)
    {
        // Only recognize complete summary lines, never isolated words in test output.
        var dot=Regex.Matches(output,@"(?im)^\s*(?:Passed!|Failed!|Skipped!)\s*-\s*Failed:\s*(?<failed>\d+),\s*Passed:\s*(?<passed>\d+),\s*Skipped:\s*(?<skipped>\d+),\s*Total:\s*(?<total>\d+)\b");
        if(dot.Count>0)
        {
            int total=0,passed=0,failed=0;
            foreach(Match m in dot){total+=Number(m,"total");passed+=Number(m,"passed");failed+=Number(m,"failed");}
            return new(failed>0?TestRunStatus.Failed:total>0&&passed>0?TestRunStatus.Passed:TestRunStatus.Unknown,total,passed,failed);
        }
        var pytest=Regex.Matches(output,@"(?im)^\s*(?:=+\s*)?(?<items>\d+\s+(?:passed|failed|skipped|errors?|xfailed|xpassed|deselected)(?:\s*,\s*\d+\s+(?:passed|failed|skipped|errors?|xfailed|xpassed|deselected))*)\s+in\s+\d+(?:\.\d+)?s(?:\s*\([^)]*\))?\s*(?:=+)?\s*$");
        if(pytest.Count>0)
        {
            var items=Regex.Matches(pytest[^1].Groups["items"].Value,@"(?i)(\d+)\s+(passed|failed|skipped|errors?|xfailed|xpassed|deselected)");
            int passed=0,failed=0,total=0;
            foreach(Match item in items){int n=int.Parse(item.Groups[1].Value);string k=item.Groups[2].Value.ToLowerInvariant();if(k=="deselected")continue;total+=n;if(k=="passed")passed+=n;if(k=="failed"||k.StartsWith("error"))failed+=n;}
            return new(failed>0?TestRunStatus.Failed:passed>0?TestRunStatus.Passed:TestRunStatus.Unknown,total,passed,failed);
        }
        var unit=Regex.Matches(output,@"(?m)^Ran (?<total>\d+) tests? in \d+(?:\.\d+)?s\s*\r?\n\s*(?<status>OK|FAILED)(?:\s*\((?<details>[^)]*)\))?\s*$");
        if(unit.Count>0)
        {
            var m=unit[^1];int total=Number(m,"total");var details=m.Groups["details"].Value;
            int Count(string key){var v=Regex.Match(details,@"\b"+key+@"=(\d+)");return v.Success?int.Parse(v.Groups[1].Value):0;}
            int failed=Count("failures")+Count("errors"),skipped=Count("skipped")+Count("expected failures")+Count("unexpected successes");
            return new(m.Groups["status"].Value=="FAILED"?TestRunStatus.Failed:total>skipped?TestRunStatus.Passed:TestRunStatus.Unknown,total,Math.Max(0,total-failed-skipped),failed);
        }
        return new(testsExpected?TestRunStatus.Unknown:TestRunStatus.NotApplicable);
    }
}

