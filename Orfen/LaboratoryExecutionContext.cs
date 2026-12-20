using System.IO;

namespace Orfen;

public enum LaboratoryToolOutcome
{
    Success,
    SuccessChanged,
    SuccessUnchanged,
    Running,
    Failed,
    Cancelled,
    TimedOut,
    Blocked,
    Denied,
    NotFound,
    AlreadyExists,
    InvalidArguments
}

/// <summary>Stable execution coordinates shared by filesystem and process tools.</summary>
public sealed record LaboratoryExecutionContext(
    string WorkspaceRoot,
    string ProjectRoot,
    string WorkingDirectory,
    string? EnvironmentRoot,
    bool RestrictToWorkspace,
    bool FullAccessEnabled)
{
    public LaboratoryExecutionContext Normalize()
    {
        var workspace=Path.GetFullPath(WorkspaceRoot);
        var project=Path.GetFullPath(ProjectRoot);
        var cwd=Path.GetFullPath(WorkingDirectory);
        var environment=string.IsNullOrWhiteSpace(EnvironmentRoot)?null:Path.GetFullPath(EnvironmentRoot);
        return this with { WorkspaceRoot=workspace, ProjectRoot=project, WorkingDirectory=cwd, EnvironmentRoot=environment };
    }
}

/// <summary>Canonical path policy used by file and process execution.</summary>
public static class LaboratoryPathResolver
{
    public static string DescribeDirectoryFailure(string input,string baseDirectory,Exception error)
    {
        string resolved;
        try{resolved=Path.GetFullPath(Path.IsPathRooted(input)?input:Path.Combine(baseDirectory,input));}catch{resolved="unavailable";}
        return $"ERROR: working_directory could not be resolved. argument={input}; base={baseDirectory}; resolved={resolved}; reason={error.Message}. Use an existing workspace-relative directory (or an allowed absolute path); use '.' for the workspace root.";
    }
    public static string Resolve(string input,string baseDirectory,string workspaceRoot,bool restrictToWorkspace,bool allowWorkspaceRoot=false)
    {
        if(string.IsNullOrWhiteSpace(input))throw new InvalidOperationException("path is required");
        var root=Path.GetFullPath(workspaceRoot);
        var full=Path.GetFullPath(Path.IsPathRooted(input)?input:Path.Combine(baseDirectory,input));
        var comparison=OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal;
        if(restrictToWorkspace&&!IsWithin(full,root,comparison))throw new InvalidOperationException("path outside laboratory workspace");
        if(!allowWorkspaceRoot&&full.Equals(root,comparison))throw new InvalidOperationException("operation on the workspace root is not allowed");
        if(restrictToWorkspace)EnsureNoReparsePoints(full,root,comparison);else EnsureNoReparseAncestors(full);
        return full;
    }

    public static bool IsWithin(string path,string root,StringComparison comparison)
    {
        var normalizedRoot=Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var normalizedPath=Path.GetFullPath(path);
        var prefix=normalizedRoot.EndsWith(Path.DirectorySeparatorChar)?normalizedRoot:normalizedRoot+Path.DirectorySeparatorChar;
        return normalizedPath.Equals(normalizedRoot,comparison)||normalizedPath.StartsWith(prefix,comparison);
    }

    public static string ResolveDirectory(string input,string baseDirectory,LaboratoryExecutionContext context,bool mustExist=true)
    {
        var normalized=context.Normalize();
        var full=Resolve(input,baseDirectory,normalized.WorkspaceRoot,normalized.RestrictToWorkspace,allowWorkspaceRoot:true);
        if(mustExist&&!Directory.Exists(full))throw new DirectoryNotFoundException($"directory not found: {full}");
        return full;
    }

    static void EnsureNoReparsePoints(string path,string root,StringComparison comparison)
    {
        var current=Path.GetFullPath(root);
        if((File.Exists(current)||Directory.Exists(current))&&(File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)
            throw new InvalidOperationException("laboratory root cannot be a symbolic link or junction");
        var relative=Path.GetRelativePath(current,path);
        foreach(var part in relative.Split(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar,StringSplitOptions.RemoveEmptyEntries))
        {
            current=Path.Combine(current,part);
            if((File.Exists(current)||Directory.Exists(current))&&(File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)
                throw new InvalidOperationException("symbolic links and junctions are not allowed");
        }
    }

    static void EnsureNoReparseAncestors(string path)
    {
        var current=Path.GetFullPath(path);
        while(true)
        {
            if((File.Exists(current)||Directory.Exists(current))&&(File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)
                throw new InvalidOperationException("symbolic links and junctions are not allowed");
            var parent=Path.GetDirectoryName(current);
            if(string.IsNullOrEmpty(parent)||parent.Equals(current,OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal))break;
            current=parent;
        }
    }
}

public sealed record LaboratoryToolResult(string Text,string Target,string? Before=null,string? After=null,bool IsError=false,string? Status=null)
{
    public LaboratoryToolOutcome? ExplicitOutcome { get; init; }
    public string? SourcePath { get; init; }
    public string? DestinationPath { get; init; }
    public string? PythonVersion { get; init; }
    public string? PythonInterpreter { get; init; }
    public IReadOnlyDictionary<string,string>? PythonPackages { get; init; }
    public TestRunSummary? TestSummary { get; init; }
    public int? ExitCode { get; init; }
    public string? ResolvedPath { get; init; }
    public string? WorkingDirectory { get; init; }
    public string? StandardOutput { get; init; }
    public string? StandardError { get; init; }
    public string? StandardOutputReference { get; init; }
    public string? StandardErrorReference { get; init; }
    public string? ErrorKind { get; init; }
    public bool? StateChanged { get; init; }
    public long? ExecutionDurationMilliseconds { get; init; }
    public string? PermissionDecision { get; init; }
    public string? FailurePhase { get; init; }
    public string? ExceptionType { get; init; }
    public int? ExceptionHResult { get; init; }
    public string? DiagnosticDetail { get; init; }
    public LaboratoryToolOutcome Outcome => ExplicitOutcome ?? DeriveOutcome();

    LaboratoryToolOutcome DeriveOutcome()
    {
        if(!string.IsNullOrWhiteSpace(Status))
        {
            if(Enum.TryParse<LaboratoryToolOutcome>(Status,true,out var parsed))return parsed;
            if(Status.Equals("Succeeded",StringComparison.OrdinalIgnoreCase))
                return KnownSuccessOutcome();
            if(Status.Equals("Running",StringComparison.OrdinalIgnoreCase))return LaboratoryToolOutcome.Running;
            if(Status.Equals("TimedOut",StringComparison.OrdinalIgnoreCase))return LaboratoryToolOutcome.TimedOut;
            if(Status.Equals("Cancelled",StringComparison.OrdinalIgnoreCase))return LaboratoryToolOutcome.Cancelled;
            if(Status.Equals("Denied",StringComparison.OrdinalIgnoreCase))return LaboratoryToolOutcome.Denied;
            if(Status.Equals("Blocked",StringComparison.OrdinalIgnoreCase))return LaboratoryToolOutcome.Blocked;
            if(Status.Equals("NotFound",StringComparison.OrdinalIgnoreCase))return LaboratoryToolOutcome.NotFound;
            if(Status.Equals("AlreadyExists",StringComparison.OrdinalIgnoreCase))return LaboratoryToolOutcome.AlreadyExists;
            if(Status.Equals("InvalidArguments",StringComparison.OrdinalIgnoreCase))return LaboratoryToolOutcome.InvalidArguments;
        }
        if(IsError)return LaboratoryToolOutcome.Failed;
        return KnownSuccessOutcome();
    }

    LaboratoryToolOutcome KnownSuccessOutcome()
    {
        if(StateChanged is bool changed)return changed?LaboratoryToolOutcome.SuccessChanged:LaboratoryToolOutcome.SuccessUnchanged;
        if(Before is not null&&After is not null)return Before==After?LaboratoryToolOutcome.SuccessUnchanged:LaboratoryToolOutcome.SuccessChanged;
        return LaboratoryToolOutcome.Success;
    }

    internal LaboratoryToolResult WithKnownState()
    {
        if(StateChanged.HasValue||IsError)return this;
        return Outcome switch
        {
            LaboratoryToolOutcome.SuccessChanged=>this with{StateChanged=true},
            LaboratoryToolOutcome.SuccessUnchanged=>this with{StateChanged=false},
            _=>this
        };
    }
}
