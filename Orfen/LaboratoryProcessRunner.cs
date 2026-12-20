using System.Diagnostics;
using System.ComponentModel;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Collections.Concurrent;

namespace Orfen;

public sealed record LaboratoryExecutionRequest(string Executable,IReadOnlyList<string> Arguments,string WorkingDirectory,int TimeoutSeconds,string? ResolvedExecutable=null,bool Visible=false)
{
    public string DisplayCommand=>Arguments.Count==0?Executable:$"{Executable} {string.Join(' ',Arguments.Select(Quote))}";
    static string Quote(string value)=>value.Any(char.IsWhiteSpace)?$"\"{value.Replace("\"","\\\"")}\"":value;
}

public sealed class LaboratoryProcessRunner
{
    static readonly HashSet<string> TrustedCommands=new(StringComparer.OrdinalIgnoreCase){"python","python.exe","python3","python3.exe","py","py.exe","dotnet","dotnet.exe","node","node.exe","uv","uv.exe"};
    string rootPath;
    readonly ConcurrentDictionary<int,RunningProcess> running=new();
    sealed record RunningProcess(Process Process,BoundedTextBuffer Stdout,BoundedTextBuffer Stderr,DateTime Started,Task Pumps,bool Visible=false);
    public LaboratoryProcessRunner(string rootPath)=>this.rootPath=Path.GetFullPath(rootPath);
    public void SetRootPath(string path)=>rootPath=Path.GetFullPath(path);

    public async Task<LaboratoryToolResult> RunAsync(JsonElement arguments,Func<LaboratoryExecutionRequest,CancellationToken,Task<bool>>? approval,CancellationToken cancellationToken,bool fullAccess=false,bool restrictToRoot=true,LaboratoryExecutionContext? executionContext=null,string? projectPython=null)
    {
        string executable;IReadOnlyList<string> commandArguments;string workingDirectory;int timeoutSeconds;string resolvedExecutable;
        try{executable=Required(arguments,"executable").Trim();commandArguments=ReadArguments(arguments);workingDirectory=ResolveWorkingDirectory(Optional(arguments,"working_directory")??".",restrictToRoot,executionContext);timeoutSeconds=NormalizeTimeout(OptionalInt(arguments,"timeout_seconds"));resolvedExecutable=projectPython is not null?ResolveProjectPython(projectPython,executionContext,restrictToRoot):ResolveExecutable(executable,restrictToRoot,workingDirectory);}
        catch(DirectoryNotFoundException error){var input=Optional(arguments,"working_directory")??".";var basePath=executionContext?.WorkspaceRoot??rootPath;return new(LaboratoryPathResolver.DescribeDirectoryFailure(input,basePath,error),input,IsError:true,Status:"NotFound"){ExplicitOutcome=LaboratoryToolOutcome.NotFound,FailurePhase="working_directory",ErrorKind="directory_not_found",ExceptionType=error.GetType().FullName,StateChanged=false};}
        catch(InvalidOperationException error) when(error.Message.Contains("path outside",StringComparison.OrdinalIgnoreCase)||error.Message.Contains("symbolic",StringComparison.OrdinalIgnoreCase)||error.Message.Contains("junction",StringComparison.OrdinalIgnoreCase)){var input=Optional(arguments,"working_directory")??".";return new(LaboratoryPathResolver.DescribeDirectoryFailure(input,executionContext?.WorkspaceRoot??rootPath,error),input,IsError:true,Status:"Blocked"){ExplicitOutcome=LaboratoryToolOutcome.Blocked,FailurePhase="working_directory",ErrorKind="directory_blocked",StateChanged=false};}
        catch(InvalidOperationException error){var invalid=error.Message.Contains("required",StringComparison.OrdinalIgnoreCase)||error.Message.Contains("must be",StringComparison.OrdinalIgnoreCase);return new($"ERROR: {error.Message}",Optional(arguments,"executable")??".",IsError:true,Status:invalid?"InvalidArguments":"Blocked"){ExplicitOutcome=invalid?LaboratoryToolOutcome.InvalidArguments:LaboratoryToolOutcome.Blocked,StateChanged=false,FailurePhase="precondition"};}
        var visible=arguments.TryGetProperty("visible",out var visibleValue)&&visibleValue.ValueKind==JsonValueKind.True;
        var request=new LaboratoryExecutionRequest(executable,commandArguments,workingDirectory,timeoutSeconds,resolvedExecutable,visible);
        var permissionDecision=fullAccess?"BypassedFullAccess":"UserApprovalPending";
        if(!fullAccess)
        {
            if(approval==null)return new LaboratoryToolResult("EXECUTION_DENIED: confirmation handler is unavailable.",request.DisplayCommand,IsError:true,Status:"Denied"){PermissionDecision="DeniedNoApprovalHandler",StateChanged=false,FailurePhase="approval"};
            var approved=await approval(request,cancellationToken).ConfigureAwait(false);
            permissionDecision=approved?"ApprovedByUser":"DeniedByUser";
            if(!approved)return new LaboratoryToolResult("EXECUTION_DENIED: пользователь не разрешил запуск процесса.",request.DisplayCommand,IsError:true,Status:"Denied"){PermissionDecision=permissionDecision,ResolvedPath=resolvedExecutable,WorkingDirectory=workingDirectory,StateChanged=false,FailurePhase="approval"};
        }
        if(visible&&Optional(arguments,"stdin") is not null)
            return new("ERROR: stdin cannot be redirected for visible launches.",request.DisplayCommand,IsError:true,Status:"InvalidArguments"){ExplicitOutcome=LaboratoryToolOutcome.InvalidArguments,StateChanged=false,FailurePhase="precondition"};
        if(visible&&arguments.TryGetProperty("environment",out _))
            return new("ERROR: custom environment is unavailable for visible shell launches.",request.DisplayCommand,IsError:true,Status:"InvalidArguments"){ExplicitOutcome=LaboratoryToolOutcome.InvalidArguments,StateChanged=false,FailurePhase="precondition"};
        var startInfo=new ProcessStartInfo{FileName=resolvedExecutable,WorkingDirectory=workingDirectory,UseShellExecute=visible,RedirectStandardInput=!visible,RedirectStandardOutput=!visible,RedirectStandardError=!visible,CreateNoWindow=!visible};foreach(var argument in commandArguments)startInfo.ArgumentList.Add(argument);
        if(visible)startInfo.WindowStyle=ProcessWindowStyle.Normal;
        else
        {
            startInfo.Environment["PYTHONUTF8"]="1";startInfo.Environment["PYTHONIOENCODING"]="utf-8";
            RefreshPath(startInfo);
            if(arguments.TryGetProperty("environment",out var environment)&&environment.ValueKind==JsonValueKind.Object)foreach(var entry in environment.EnumerateObject())if(entry.Value.ValueKind==JsonValueKind.String)startInfo.Environment[entry.Name]=entry.Value.GetString();
        }
        Encoding encoding;
        try{encoding=ResolveEncoding(Optional(arguments,"output_encoding")??"utf-8");}
        catch(InvalidOperationException error){return new("ERROR: "+error.Message,request.DisplayCommand,IsError:true,Status:"InvalidArguments"){StateChanged=false,FailurePhase="precondition"};}
        var process=new Process{StartInfo=startInfo,EnableRaisingEvents=true};var stdout=new BoundedTextBuffer();var stderr=new BoundedTextBuffer();var clock=Stopwatch.StartNew();
        Task pumps=Task.CompletedTask;
        try
        {
            if(!process.Start()){stdout.Close();stderr.Close();process.Dispose();return new LaboratoryToolResult("ERROR: process did not start",request.DisplayCommand,IsError:true,Status:"Failed"){ExplicitOutcome=LaboratoryToolOutcome.Failed,ResolvedPath=resolvedExecutable,WorkingDirectory=workingDirectory,PermissionDecision=permissionDecision,ExecutionDurationMilliseconds=clock.ElapsedMilliseconds};}
            if(visible)
            {
                var exited=process.HasExited;
                running[process.Id]=new(process,stdout,stderr,DateTime.UtcNow,Task.CompletedTask,true);
                return new LaboratoryToolResult($"PID: {process.Id}\nSTATUS: {(exited?"Exited":"Running")}\nStandard streams are not captured for visible launches. Window visibility is not verified.",request.DisplayCommand,Status:exited?(process.ExitCode==0?"Succeeded":"Failed"):"Running")
                {ExplicitOutcome=exited?(process.ExitCode==0?LaboratoryToolOutcome.Success:LaboratoryToolOutcome.Failed):LaboratoryToolOutcome.Running,ExitCode=exited?process.ExitCode:null,WorkingDirectory=workingDirectory,ResolvedPath=resolvedExecutable,PermissionDecision=permissionDecision,ExecutionDurationMilliseconds=clock.ElapsedMilliseconds,IsError=exited&&process.ExitCode!=0};
            }
            pumps=Task.WhenAll(stdout.PumpAsync(process.StandardOutput.BaseStream,encoding),stderr.PumpAsync(process.StandardError.BaseStream,encoding));
            var background=arguments.TryGetProperty("background",out var bg)&&bg.ValueKind==JsonValueKind.True;
            if(Optional(arguments,"stdin") is { } input){await process.StandardInput.WriteAsync(input.AsMemory(),cancellationToken).ConfigureAwait(false);await process.StandardInput.FlushAsync(cancellationToken).ConfigureAwait(false);}
            if(background){running[process.Id]=new(process,stdout,stderr,DateTime.UtcNow,pumps);return new LaboratoryToolResult($"STARTED: pid={process.Id}",request.DisplayCommand,Status:"Running"){ExplicitOutcome=LaboratoryToolOutcome.Running,WorkingDirectory=workingDirectory,ResolvedPath=resolvedExecutable,PermissionDecision=permissionDecision,ExecutionDurationMilliseconds=clock.ElapsedMilliseconds};}
            process.StandardInput.Close();
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));using var linked=CancellationTokenSource.CreateLinkedTokenSource(cancellationToken,timeout.Token);
            try{await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);}
            catch(OperationCanceledException){KillTree(process);await DrainAfterKill(process).ConfigureAwait(false);await DrainPumps(pumps);stdout.Close();stderr.Close();var timedOut=timeout.IsCancellationRequested&&!cancellationToken.IsCancellationRequested;var stopped=Result(request,stdout,stderr,null,clock.Elapsed,timedOut?"TimedOut":"Cancelled",true,timedOut?$"TIMEOUT: процесс остановлен через {timeoutSeconds} с.":"CANCELLED: процесс остановлен пользователем.") with{PermissionDecision=permissionDecision};process.Dispose();return stopped;}
            process.WaitForExit();await pumps;stdout.Close();stderr.Close();var completed=Result(request,stdout,stderr,process.ExitCode,clock.Elapsed,process.ExitCode==0?"Succeeded":"Failed",process.ExitCode!=0,null) with{PermissionDecision=permissionDecision};process.Dispose();return completed;
        }
        catch(Win32Exception error){KillTree(process);stdout.Close();stderr.Close();process.Dispose();return Result(request,stdout,stderr,null,clock.Elapsed,"NotFound",true,$"LAUNCH_ERROR: {error.GetType().Name} (0x{error.HResult:X8}): {error.Message}") with{ExplicitOutcome=LaboratoryToolOutcome.NotFound,PermissionDecision=permissionDecision,ExceptionType=error.GetType().FullName,ExceptionHResult=error.HResult,DiagnosticDetail=error.ToString()};}
        catch(Exception error){KillTree(process);stdout.Close();stderr.Close();process.Dispose();return Result(request,stdout,stderr,null,clock.Elapsed,"Failed",true,$"ERROR: {error.GetType().Name} (0x{error.HResult:X8}): {error.Message}") with{PermissionDecision=permissionDecision,ExceptionType=error.GetType().FullName,ExceptionHResult=error.HResult,DiagnosticDetail=error.ToString()};}
    }
    public LaboratoryToolResult Status(JsonElement args)
    {
        var id=Pid(args);if(!running.TryGetValue(id,out var item))return new LaboratoryToolResult("ERROR: unknown process",id.ToString(),IsError:true,Status:"NotFound"){ExplicitOutcome=LaboratoryToolOutcome.NotFound};
        var exited=item.Process.HasExited;if(exited){item.Process.WaitForExit();item.Pumps.GetAwaiter().GetResult();item.Stdout.Close();item.Stderr.Close();}var failed=exited&&item.Process.ExitCode!=0;var code=exited?item.Process.ExitCode:(int?)null;return new LaboratoryToolResult($"PID: {id}\nSTATUS: {(exited?"Exited":"Running")}\nEXIT_CODE: {(exited?code!.Value.ToString():"pending")}",id.ToString(),IsError:failed,Status:exited?(failed?"Failed":"Succeeded"):"Running"){ExitCode=code,ExplicitOutcome=exited?(failed?LaboratoryToolOutcome.Failed:LaboratoryToolOutcome.Success):LaboratoryToolOutcome.Running,StateChanged=null};
    }
    public LaboratoryToolResult Output(JsonElement args)
    {
        var id=Pid(args);if(!running.TryGetValue(id,out var item))return new LaboratoryToolResult("ERROR: unknown process",id.ToString(),IsError:true,Status:"NotFound"){ExplicitOutcome=LaboratoryToolOutcome.NotFound};
        if(item.Visible)return new LaboratoryToolResult("Standard streams are not captured for visible launches.",id.ToString(),IsError:true,Status:"Unavailable"){ExplicitOutcome=LaboratoryToolOutcome.Blocked};
        var stdout=item.Stdout.TakeNew();var stderr=item.Stderr.TakeNew();return new LaboratoryToolResult($"PID: {id}\nSTDOUT:\n{stdout}\nSTDERR:\n{stderr}",id.ToString()){ExplicitOutcome=LaboratoryToolOutcome.SuccessUnchanged,StateChanged=false,StandardOutput=stdout,StandardError=stderr,StandardOutputReference=item.Stdout.FullOutputPath,StandardErrorReference=item.Stderr.FullOutputPath};
    }
    public async Task<LaboratoryToolResult> WriteStdinAsync(JsonElement args,CancellationToken token)
    {
        var id=Pid(args);if(!running.TryGetValue(id,out var item))return new LaboratoryToolResult("ERROR: unknown process",id.ToString(),IsError:true,Status:"NotFound"){ExplicitOutcome=LaboratoryToolOutcome.NotFound};if(item.Process.HasExited)return new LaboratoryToolResult("ERROR: process is not running",id.ToString(),IsError:true,Status:"Failed"){ExplicitOutcome=LaboratoryToolOutcome.Failed};
        if(item.Visible)return new LaboratoryToolResult("Standard input is not redirected for visible launches.",id.ToString(),IsError:true,Status:"Unavailable"){ExplicitOutcome=LaboratoryToolOutcome.Blocked};
        await item.Process.StandardInput.WriteAsync(Required(args,"text").AsMemory(),token);await item.Process.StandardInput.FlushAsync(token);return new LaboratoryToolResult("OK: stdin written",id.ToString(),Status:"Succeeded"){ExplicitOutcome=LaboratoryToolOutcome.Success,StateChanged=null};
    }
    public async Task<LaboratoryToolResult> StopAsync(JsonElement args)
    {
        var id=Pid(args);if(!running.TryRemove(id,out var item))return new LaboratoryToolResult("ERROR: unknown process",id.ToString(),IsError:true,Status:"NotFound"){ExplicitOutcome=LaboratoryToolOutcome.NotFound};
        KillTree(item.Process);await DrainAfterKill(item.Process);await DrainPumps(item.Pumps);item.Stdout.Close();item.Stderr.Close();item.Process.Dispose();return new LaboratoryToolResult("OK: process stopped",id.ToString(),Status:"Cancelled"){ExplicitOutcome=LaboratoryToolOutcome.Cancelled,StateChanged=null};
    }
    public void StopAll(){foreach(var id in running.Keys)if(running.TryRemove(id,out var item)){KillTree(item.Process);try{item.Process.WaitForExit(3000);item.Pumps.Wait(3000);}catch{}item.Stdout.Close();item.Stderr.Close();item.Process.Dispose();}}
    static int Pid(JsonElement args)=>args.TryGetProperty("pid",out var value)&&value.TryGetInt32(out var id)?id:throw new InvalidOperationException("pid is required");
    static void RefreshPath(ProcessStartInfo info)
    {
        // Installers update registry-backed PATH, while an already running Orfen
        // retains the environment from its own startup. Merge on every launch.
        var parts=new List<string>();var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var value in new[]{Environment.GetEnvironmentVariable("Path",EnvironmentVariableTarget.Machine),Environment.GetEnvironmentVariable("Path",EnvironmentVariableTarget.User),info.Environment.TryGetValue("PATH",out var inherited)?inherited:null})
            foreach(var part in (value??string.Empty).Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries))
                if(seen.Add(part))parts.Add(part);
        info.Environment["PATH"]=string.Join(';',parts);
    }

    string ResolveExecutable(string executable,bool restrictToRoot,string workingDirectory)
    {
        if(string.IsNullOrWhiteSpace(executable))throw new InvalidOperationException("executable is required");
        if(!restrictToRoot)
        {
            if(Path.IsPathRooted(executable))return executable;
            if(executable.Contains(Path.DirectorySeparatorChar)||executable.Contains(Path.AltDirectorySeparatorChar))return Path.GetFullPath(Path.Combine(workingDirectory,executable));
            foreach(var directory in LivePathDirectories())
                foreach(var extension in Path.HasExtension(executable)?new[]{string.Empty}:new[]{".exe",".cmd",".bat",".com",string.Empty})
                {
                    var candidate=Path.Combine(directory,executable+extension);
                    if(File.Exists(candidate))return candidate;
                }
            return executable;
        }
        if(!Path.IsPathRooted(executable)&&!executable.Contains(Path.DirectorySeparatorChar)&&!executable.Contains(Path.AltDirectorySeparatorChar))
        {
            if(!TrustedCommands.Contains(executable))throw new InvalidOperationException("разрешены python, py, dotnet, node, uv или относительный путь к .exe внутри проекта");
            foreach(var directory in LivePathDirectories())foreach(var extension in Path.HasExtension(executable)?new[]{string.Empty}:new[]{".exe",".cmd",".bat",".com",string.Empty}){var candidate=Path.Combine(directory,executable+extension);if(File.Exists(candidate))return candidate;}
            return executable;
        }
        if(Path.IsPathRooted(executable))throw new InvalidOperationException("absolute executable path is not allowed");var full=ResolveInsideRoot(executable);if(!string.Equals(Path.GetExtension(full),".exe",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("project executable must have .exe extension");if(!File.Exists(full))throw new FileNotFoundException("project executable not found",executable);return full;
    }
    string ResolveWorkingDirectory(string path,bool restrictToRoot,LaboratoryExecutionContext? executionContext)
    {
        var context=(executionContext??new LaboratoryExecutionContext(rootPath,rootPath,rootPath,null,restrictToRoot,false)).Normalize();
        // Public run_process paths are always workspace relative. Utility tools pass
        // an already resolved absolute cwd, so prior Python operations cannot rebase it.
        var basePath=context.WorkspaceRoot;
        return LaboratoryPathResolver.ResolveDirectory(path,basePath,context,true);
    }
    string ResolveInsideRoot(string relative)
    {
        if(string.IsNullOrWhiteSpace(relative)||Path.IsPathRooted(relative))throw new InvalidOperationException("relative project path required");
        return LaboratoryPathResolver.Resolve(relative,rootPath,rootPath,true);
    }
    static string ResolveProjectPython(string path,LaboratoryExecutionContext? context,bool restrictToRoot)
    {
        if(context is null||!Path.IsPathFullyQualified(path))throw new InvalidOperationException("absolute project Python path required");
        var full=LaboratoryPathResolver.Resolve(path,context.ProjectRoot,context.WorkspaceRoot,restrictToRoot);
        var comparison=OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal;
        var expected=context.EnvironmentRoot is null?null:Path.GetFullPath(Path.Combine(context.EnvironmentRoot,"Scripts","python.exe"));
        if(expected is null||!full.Equals(expected,comparison)||(restrictToRoot&&!LaboratoryPathResolver.IsWithin(full,context.ProjectRoot,comparison))||!File.Exists(full)||!Path.GetFileName(full).Equals("python.exe",comparison))
            throw new InvalidOperationException("project Python must exist inside the project");
        return full;
    }
    static IEnumerable<string> LivePathDirectories()
    {
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var value in new[]{Environment.GetEnvironmentVariable("Path",EnvironmentVariableTarget.Machine),Environment.GetEnvironmentVariable("Path",EnvironmentVariableTarget.User),Environment.GetEnvironmentVariable("Path",EnvironmentVariableTarget.Process)})
            foreach(var directory in (value??string.Empty).Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries))
                if(seen.Add(directory)&&Directory.Exists(directory))yield return directory;
    }
    static IReadOnlyList<string> ReadArguments(JsonElement root)
    {
        if(!root.TryGetProperty("arguments",out var value))return Array.Empty<string>();if(value.ValueKind!=JsonValueKind.Array)throw new InvalidOperationException("arguments must be an array of strings");var result=new List<string>();foreach(var item in value.EnumerateArray()){if(item.ValueKind!=JsonValueKind.String)throw new InvalidOperationException("every argument must be a string");result.Add(item.GetString()??string.Empty);if(result.Count>64)throw new InvalidOperationException("too many arguments");}return result;
    }
    static LaboratoryToolResult Result(LaboratoryExecutionRequest request,BoundedTextBuffer stdout,BoundedTextBuffer stderr,int? exitCode,TimeSpan elapsed,string status,bool error,string? prefix)
    {
        var outText=stdout.ToString();var errText=stderr.ToString();var text=new StringBuilder();if(prefix!=null)text.AppendLine(prefix);text.AppendLine($"COMMAND: {request.DisplayCommand}").AppendLine($"RESOLVED_EXECUTABLE: {request.ResolvedExecutable??request.Executable}").AppendLine($"WORKING_DIRECTORY: {request.WorkingDirectory}").AppendLine($"STATUS: {status}").AppendLine($"EXIT_CODE: {(exitCode?.ToString()??"not available")}").AppendLine($"DURATION_MS: {elapsed.TotalMilliseconds:0}").AppendLine($"STDOUT_FILE: {stdout.FullOutputPath}").AppendLine($"STDERR_FILE: {stderr.FullOutputPath}").AppendLine("STDOUT:").AppendLine(outText).AppendLine("STDERR:").Append(errText);return new LaboratoryToolResult(text.ToString().TrimEnd(),request.DisplayCommand,IsError:error,Status:status){TestSummary=TestOutputParser.Parse(outText+"\n"+errText),ExitCode=exitCode,ResolvedPath=request.ResolvedExecutable,WorkingDirectory=request.WorkingDirectory,StandardOutput=outText,StandardError=errText,StandardOutputReference=stdout.FullOutputPath,StandardErrorReference=stderr.FullOutputPath,ErrorKind=error?status.ToLowerInvariant():null,ExecutionDurationMilliseconds=(long)elapsed.TotalMilliseconds,ExplicitOutcome=status switch{"Succeeded"=>LaboratoryToolOutcome.Success,"TimedOut"=>LaboratoryToolOutcome.TimedOut,"Cancelled"=>LaboratoryToolOutcome.Cancelled,_=>LaboratoryToolOutcome.Failed}};
    }
    static Encoding ResolveEncoding(string name)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return name.ToLowerInvariant() switch {"utf-8" or "utf8"=>new UTF8Encoding(false,false),"windows-1251" or "cp1251"=>Encoding.GetEncoding(1251),"cp866" or "ibm866"=>Encoding.GetEncoding(866),_=>throw new InvalidOperationException("output_encoding must be utf-8, windows-1251 or cp866")};
    }
    static async Task DrainPumps(Task pumps){try{await pumps.WaitAsync(TimeSpan.FromSeconds(3));}catch{}}
    static void KillTree(Process process){try{if(!process.HasExited)process.Kill(true);}catch{}}
    static async Task DrainAfterKill(Process process){try{await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);}catch{}}
    static string Required(JsonElement root,string name)=>root.TryGetProperty(name,out var value)&&value.ValueKind==JsonValueKind.String?value.GetString()??string.Empty:throw new InvalidOperationException($"parameter '{name}' is required");
    static string? Optional(JsonElement root,string name)=>root.TryGetProperty(name,out var value)&&value.ValueKind==JsonValueKind.String?value.GetString():null;
    internal static int NormalizeTimeout(int? seconds)=>Math.Clamp(seconds??600,1,86400);
    static int? OptionalInt(JsonElement root,string name)=>root.TryGetProperty(name,out var value)&&value.TryGetInt32(out var result)?result:null;
    sealed class BoundedTextBuffer
    {
        readonly StringBuilder beginning=new();readonly StringBuilder tail=new();readonly object gate=new();readonly StreamWriter writer;readonly FileStream raw;long consumedBytes;bool closed;const int RawLimit=16*1024*1024;
        public string FullOutputPath {get;}
        public BoundedTextBuffer()
        {
            var folder=Path.Combine(OrfenData.ProfileRoot,"ProcessOutput");Directory.CreateDirectory(folder);
            FullOutputPath=Path.Combine(folder,$"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.log");
            raw=new FileStream(FullOutputPath+".raw",FileMode.CreateNew,FileAccess.Write,FileShare.Read);
            writer=new StreamWriter(new FileStream(FullOutputPath,FileMode.CreateNew,FileAccess.Write,FileShare.ReadWrite),new UTF8Encoding(false)){AutoFlush=true};
        }
        public async Task PumpAsync(Stream input,Encoding encoding)
        {
            var decoder=encoding.GetDecoder();var bytes=new byte[8192];var chars=new char[encoding.GetMaxCharCount(bytes.Length)];
            int count;
            while((count=await input.ReadAsync(bytes.AsMemory()))>0)
            {
                lock(gate){if(closed)return;int remaining=RawLimit-(int)raw.Length;if(remaining>0)raw.Write(bytes,0,Math.Min(remaining,count));}
                int n=decoder.GetChars(bytes,0,count,chars,0,false);AppendText(chars.AsSpan(0,n).ToString());
            }
            int final=decoder.GetChars(Array.Empty<byte>(),0,0,chars,0,true);AppendText(chars.AsSpan(0,final).ToString());
        }
        void AppendText(string value){lock(gate){if(!closed)writer.Write(value);}}
        public void AppendLine(string? value){if(value==null)return;lock(gate){if(closed)return;var addition=value+Environment.NewLine;writer.Write(addition);if(beginning.Length<32_000)beginning.Append(addition.AsSpan(0,Math.Min(32_000-beginning.Length,addition.Length)));tail.Append(addition);if(tail.Length>32_000)tail.Remove(0,tail.Length-32_000);}}
        public void Close(){lock(gate){if(closed)return;closed=true;writer.Dispose();raw.Dispose();}}
        public override string ToString(){lock(gate){return File.ReadAllText(FullOutputPath);}}
        public string TakeNew(){lock(gate){if(!closed)writer.Flush();using var stream=new FileStream(FullOutputPath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite);stream.Position=consumedBytes;var bytes=new byte[Math.Min(8_000,(int)Math.Min(int.MaxValue,stream.Length-consumedBytes))];var count=stream.Read(bytes,0,bytes.Length);while(count>0){try{var value=new UTF8Encoding(false,true).GetString(bytes,0,count);consumedBytes+=count;return value;}catch(DecoderFallbackException){count--;}}return string.Empty;}}
    }
}
