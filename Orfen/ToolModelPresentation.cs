using System.IO;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Orfen;

public static class ToolModelPresentation
{
    public static string Format(string tool,LaboratoryToolResult result,string? workspaceRoot=null)
    {
        string text=FormatCore(tool,result,workspaceRoot);
        bool mayChange=tool is "write_file" or "replace_text" or "replace_file" or "apply_patch" or
            "delete_file" or "delete_directory" or "create_directory" or "copy_path" or "move_path" or "move_file" or
            "run_process" or "tool_help" or "python_environment";
        if(!result.IsError||!mayChange)return text;
        // State is independent of success. In particular, a failed process
        // may already have modified files.
        string firstLine=text.Split('\n',2)[0];
        if(result.StateChanged==false && firstLine.Contains("file unchanged",StringComparison.OrdinalIgnoreCase))
            return text;
        return "STATE_CHANGED: "+(result.StateChanged?.ToString().ToLowerInvariant()??"unknown")+"\n"+text;
    }

    static string FormatCore(string tool,LaboratoryToolResult result,string? workspaceRoot)
    {
        if(tool is "write_file" or "replace_text" or "replace_file" or "create_directory" or "delete_file" or "delete_directory" or "copy_path" or "move_path")
        {
            // Only rewrite the suffix appended by LaboratoryWorkspace.Execute. The
            // operation's text may contain file content or diagnostic excerpts.
            string text=result.Text;
            if(result.IsError || string.IsNullOrWhiteSpace(workspaceRoot) || result.ResolvedPath is not { } resolved)
                return text;
            string suffix="\nPATH: "+resolved;
            if(!text.EndsWith(suffix,StringComparison.Ordinal))return text;
            try
            {
                string Display(string path)
                {
                    string full=Path.GetFullPath(path,workspaceRoot);
                    string relative=Path.GetRelativePath(workspaceRoot,full);
                    return Path.IsPathRooted(relative)||relative==".."||
                        relative.StartsWith(".."+Path.DirectorySeparatorChar,StringComparison.Ordinal)||
                        relative.StartsWith(".."+Path.AltDirectorySeparatorChar,StringComparison.Ordinal) ? full : relative;
                }
                string message=text[..^suffix.Length];
                if(tool is "copy_path" or "move_path" && result.SourcePath is { } source && result.DestinationPath is { } destination)
                    return message+"\nSOURCE: "+Display(source)+"\nDESTINATION: "+Display(destination);
                return message+"\nPATH: "+Display(resolved);
            }
            catch(Exception e) when(e is ArgumentException or IOException or NotSupportedException) { return text; }
        }
        if(tool is "list_files" or "find_files" or "search_text")
        {
            try
            {
                if(System.Text.Json.Nodes.JsonNode.Parse(result.Text) is System.Text.Json.Nodes.JsonObject page&&page["items"] is not null)
                {
                    if(!result.IsError && page["workspace_root"] is JsonValue workspaceValue &&
                       workspaceValue.TryGetValue<string>(out var workspace) && Path.IsPathFullyQualified(workspace) &&
                       page["base_directory"] is JsonValue baseValue && baseValue.TryGetValue<string>(out var directory))
                    {
                        // Only structured path fields and the search result's path prefix
                        // are changed. File contents and matched text remain untouched.
                        string root=Path.GetFullPath(workspace);
                        string DisplayPath(string path)
                        {
                            string full=Path.GetFullPath(path,root);
                            string relative=Path.GetRelativePath(root,full);
                            bool outside=Path.IsPathRooted(relative)||relative==".."||
                                relative.StartsWith(".."+Path.DirectorySeparatorChar,StringComparison.Ordinal)||
                                relative.StartsWith(".."+Path.AltDirectorySeparatorChar,StringComparison.Ordinal);
                            if(outside)
                            {
                                if(Path.EndsInDirectorySeparator(path)&&!Path.EndsInDirectorySeparator(full))
                                    full+=Path.DirectorySeparatorChar;
                                return full;
                            }
                            return Path.IsPathRooted(path)?relative:path;
                        }
                        try
                        {
                            string displayDirectory=DisplayPath(directory);
                            var items=page["items"]!.AsArray();
                            var paths=new List<string>();
                            foreach(var item in items)
                            {
                                string value=item!.GetValue<string>();
                                if(tool=="search_text")
                                {
                                    var match=Regex.Match(value,@"^(.+?):([0-9]+): ",RegexOptions.CultureInvariant);
                                    if(!match.Success)throw new FormatException("Invalid search result path.");
                                    paths.Add(DisplayPath(match.Groups[1].Value)+value[match.Groups[1].Length..]);
                                }
                                else paths.Add(DisplayPath(value));
                            }
                            page["base_directory"]=displayDirectory;
                            page.Remove("workspace_root");
                            for(int i=0;i<paths.Count;i++)items[i]=paths[i];
                        }
                        catch(Exception e) when(e is ArgumentException or IOException or NotSupportedException or FormatException or InvalidOperationException)
                        { return result.Text; }
                    }
                    // Counts of traversal work are retained in the original result, outside the model view.
                    page.Remove("inspected");page.Remove("excluded");page.Remove("returned");
                    if(page["note"] is null)page.Remove("note");
                    if(page["next_offset"] is null)page.Remove("next_offset");
                    return page.ToJsonString(ToolResultDelivery.TextJson);
                }
            }
            catch(System.Text.Json.JsonException){}
        }
        // Status/output/stdin/stop responses are already compact. Preserve them,
        // including stream contents and failure messages, verbatim.
        if(tool is not ("run_process" or "tool_help" or "python_environment") || result.StandardOutput==null&&result.StandardError==null)
            return result.Text;
        // The runner adds a header before stdout. Only inspect that header;
        // never parse or rewrite stdout/stderr (which may contain header-like text).
        int commandStart=result.Text.StartsWith("COMMAND: ",StringComparison.Ordinal)?0:
            result.Text.IndexOf("\nCOMMAND: ",StringComparison.Ordinal) is int marker && marker>=0?marker+1:-1;
        if(commandStart<0)return result.Text;
        int outputStart=result.Text.IndexOf("\nSTDOUT:",commandStart,StringComparison.Ordinal);
        if(outputStart<0)return result.Text;
        string header=result.Text[commandStart..outputStart];
        string? executable=header.Split('\n').FirstOrDefault(l=>l.StartsWith("RESOLVED_EXECUTABLE: ",StringComparison.Ordinal))?["RESOLVED_EXECUTABLE: ".Length..].TrimEnd('\r');
        string ProcessDisplayPath(string path)
        {
            if(string.IsNullOrWhiteSpace(workspaceRoot)||!Path.IsPathFullyQualified(path))return path;
            try
            {
                string full=Path.GetFullPath(path),relative=Path.GetRelativePath(workspaceRoot,full);
                return Path.IsPathRooted(relative)||relative==".."||
                    relative.StartsWith(".."+Path.DirectorySeparatorChar,StringComparison.Ordinal)||
                    relative.StartsWith(".."+Path.AltDirectorySeparatorChar,StringComparison.Ordinal)?full:relative;
            }
            catch(Exception e) when(e is ArgumentException or IOException or NotSupportedException){return path;}
        }
        var lines=new List<string>();
        string prefix=result.Text[..commandStart].TrimEnd('\r','\n');
        string? timeoutSeconds=null;
        if(result.Status=="TimedOut")
        {
            // Recognize only the runner's own timeout prefix. Other messages
            // can contain additional evidence and must remain intact.
            var timeout=Regex.Match(prefix,@"^TIMEOUT: процесс остановлен через ([0-9]+) с\.$",RegexOptions.CultureInvariant);
            if(timeout.Success){timeoutSeconds=timeout.Groups[1].Value;prefix="";}
        }
        if(prefix.Length>0)
        {
            foreach(string original in prefix.Split('\n'))
            {
                string line=original.TrimEnd('\r');
                if(tool=="python_environment" && result.WorkingDirectory is { } projectCwd &&
                    line=="PROJECT: "+projectCwd)continue;
                if(tool=="python_environment" && executable is not null && line=="INTERPRETER: "+executable)continue;
                if(tool=="tool_help" && executable is not null && line=="HELP_FOR: "+executable)continue;
                if(tool=="python_environment" && line.StartsWith("ENV_FOUND: ",StringComparison.Ordinal))
                {
                    var found=Regex.Match(line,@"^ENV_FOUND: (.*?); declared_version=(.*?); interpreter=(.*?); interpreter_exists=(.*)$");
                    if(found.Success)
                        line=$"ENV_FOUND: {ProcessDisplayPath(found.Groups[1].Value)}; declared_version={found.Groups[2].Value}; interpreter={ProcessDisplayPath(found.Groups[3].Value)}; interpreter_exists={found.Groups[4].Value}";
                }
                foreach(string label in new[]{"PROJECT: ","ENVIRONMENT: ","INTERPRETER: "})
                    if(line.StartsWith(label,StringComparison.Ordinal))
                    {line=label+ProcessDisplayPath(line[label.Length..]);break;}
                lines.Add(line);
            }
        }
        lines.Add("STATUS: "+(result.Status??result.Outcome.ToString()));
        if(timeoutSeconds is not null)
        {
            lines.Add("TIMEOUT_SECONDS: "+timeoutSeconds);
            if(result.ExecutionDurationMilliseconds is { } duration)lines.Add("DURATION_MS: "+duration);
            lines.Add("PROCESS_STATE: stopped");
            if(result.ExitCode is null)lines.Add("EXIT_CODE: not available");
        }
        if(!result.IsError&&result.StateChanged is { } changed)lines.Add("STATE_CHANGED: "+changed.ToString().ToLowerInvariant());
        if(!string.IsNullOrEmpty(executable))lines.Add("EXECUTABLE: "+ProcessDisplayPath(executable));
        if(result.WorkingDirectory is { } cwd)lines.Add("CWD: "+ProcessDisplayPath(cwd));
        if(result.ExitCode is { } code)lines.Add("EXIT_CODE: "+code);
        if(result.TestSummary is { Status: not TestRunStatus.Unknown } tests)
            lines.Add($"TESTS: {tests.Status}; total={tests.Total}; passed={tests.Passed}; failed={tests.Failed}"+(result.ExitCode==0&&tests.Status==TestRunStatus.Failed?"; WARNING: exit code 0 contradicts failed tests":""));
        if(!string.IsNullOrEmpty(result.StandardOutput))lines.Add("STDOUT:\n"+result.StandardOutput);
        if(!string.IsNullOrEmpty(result.StandardError))lines.Add("STDERR:\n"+result.StandardError);
        // ERROR with the same status adds no explanation. Any runner error
        // prefix was retained above; non-runner messages return unchanged.
        if(result.IsError&&string.IsNullOrEmpty(result.Status))lines.Add("ERROR: "+result.Status);
        return string.Join("\n",lines);
    }

    internal static string AddProcessDiagnostic(string modelText,ToolResultDelivery.Delivery delivery,
        LaboratoryToolResult result)
    {
        string delivered=delivery.Text;
        string? evidence=LaboratoryActionMonitor.FailureEvidence(result.StandardError??"",result.IsError,result.ExitCode);
        if(evidence is null)return delivered;
        // Only suppress evidence found in the actual delivered STDERR section.
        // Partial delivery may end before the relevant traceback line.
        string stderr=result.StandardError??"";
        string section="STDERR:\n"+stderr;
        int start=modelText.LastIndexOf(section,StringComparison.Ordinal);
        bool knownEnd=start>=0 && (start+section.Length==modelText.Length ||
            modelText[(start+section.Length)..]=="\nERROR: "+result.Status);
        if(knownEnd)
        {
            int visibleLength=delivery.Partial?delivered.Length-(delivered.IndexOf('\n')+1):delivered.Length;
            int stderrStart=start+"STDERR:\n".Length;
            int visibleStderr=Math.Clamp(visibleLength-stderrStart,0,stderr.Length);
            if(stderr.AsSpan(0,visibleStderr).Contains(evidence.AsSpan(),StringComparison.Ordinal))
                return delivered;
        }
        return "[Process diagnostic: "+evidence+"]\n"+delivered;
    }
}

