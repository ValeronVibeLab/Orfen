namespace Orfen;

public static class ToolModelPresentation
{
    public static string Format(string tool,LaboratoryToolResult result)
    {
        if(tool=="python_environment")
        {
            var environmentLines=result.Text.Split('\n');int output=Array.FindIndex(environmentLines,line=>line.TrimEnd('\r')=="STDOUT:");
            if(output<0)return result.Text;
            return string.Join("\n",environmentLines.Take(output).Where(line=>!line.StartsWith("STDOUT_FILE:",StringComparison.Ordinal)&&!line.StartsWith("STDERR_FILE:",StringComparison.Ordinal)&&!line.StartsWith("COMMAND:",StringComparison.Ordinal)&&!line.StartsWith("DURATION_MS:",StringComparison.Ordinal)).Concat(environmentLines.Skip(output)));
        }
        if(tool is "list_files" or "find_files" or "search_text")
        {
            try
            {
                if(System.Text.Json.Nodes.JsonNode.Parse(result.Text) is System.Text.Json.Nodes.JsonObject page&&page["items"] is not null)
                {
                    // Counts of traversal work are retained in the original result, outside the model view.
                    page.Remove("inspected");page.Remove("excluded");page.Remove("returned");
                    if(page["note"] is null)page.Remove("note");
                    if(page["next_offset"] is null)page.Remove("next_offset");
                    return page.ToJsonString(ToolResultDelivery.TextJson);
                }
            }
            catch(System.Text.Json.JsonException){}
        }
        // Keep file contents and JSON pages byte-for-byte as delivered by their tools.
        if(tool is not ("run_process" or "python_environment") || result.StandardOutput==null&&result.StandardError==null)
            return result.Text;
        var lines=new List<string>{"STATUS: "+(result.Status??result.Outcome.ToString())};
        if(result.StateChanged is { } changed)lines.Add("STATE_CHANGED: "+changed.ToString().ToLowerInvariant());
        if(result.ResolvedPath is { } executable)lines.Add("EXECUTABLE: "+executable);
        if(result.WorkingDirectory is { } cwd)lines.Add("CWD: "+cwd);
        if(result.ExitCode is { } code)lines.Add("EXIT_CODE: "+code);
        if(result.TestSummary is { Status: not TestRunStatus.Unknown } tests)
            lines.Add($"TESTS: {tests.Status}; total={tests.Total}; passed={tests.Passed}; failed={tests.Failed}"+(result.ExitCode==0&&tests.Status==TestRunStatus.Failed?"; WARNING: exit code 0 contradicts failed tests":""));
        if(!string.IsNullOrEmpty(result.StandardOutput))lines.Add("STDOUT:\n"+result.StandardOutput);
        if(!string.IsNullOrEmpty(result.StandardError))lines.Add("STDERR:\n"+result.StandardError);
        if(result.IsError)lines.Add("ERROR: "+result.Status);
        return string.Join("\n",lines);
    }
}

