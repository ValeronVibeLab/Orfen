param(
    [ValidateSet('Public')][string]$OrfenEdition='Public',
    [string]$DependencyRoot=(Join-Path $env:LOCALAPPDATA 'Orfen\BuildDependencies'),
    [ValidatePattern('^[0-9a-f]{40}$')][string]$SourceCommit,
    [switch]$DiscardAfterValidation,
    [Parameter(Mandatory)][string]$OutputPath
)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'OrfenPackaging.ps1')
$projectRoot=(Resolve-Path (Join-Path $PSScriptRoot '..')).Path
[xml]$projectXml=Get-Content -LiteralPath (Join-Path $projectRoot 'Orfen.csproj')
$version=([string]$projectXml.Project.PropertyGroup.Version).Trim()
if(!$version){throw 'Project version missing.'}
$sdk=(dotnet --version).Trim()
if($LASTEXITCODE -ne 0 -or $sdk -ne (Get-Content (Join-Path $PSScriptRoot 'SDK-VERSION.txt') -Raw).Trim()){throw 'Incorrect .NET SDK version.'}
if(!(Test-Path -LiteralPath $DependencyRoot -PathType Container)){throw "Incompatible Public dependency root '$DependencyRoot': directory is missing. Run Install-OrfenPublicRuntime.ps1 or pass a compatible -DependencyRoot."}
$dependencyRoot=(Resolve-Path -LiteralPath $DependencyRoot).Path
$pinned=Join-Path $PSScriptRoot 'PUBLIC-LLAMA.sha256'
$runtimeSource=Test-OrfenPublicRuntimeSource $dependencyRoot $pinned
$pinnedEntries=$runtimeSource.Entries
$llama=$runtimeSource.LlamaRoot
if($runtimeSource.RequiresIsolation){Write-Host "Public runtime verified; staging $($pinnedEntries.Count) pinned files in temporary build scratch."}
else{Write-Host "Using exact pinned Public runtime ($($pinnedEntries.Count) files)."}
$output=[IO.Path]::GetFullPath($OutputPath)
if(Test-Path -LiteralPath $output){throw 'Output directory must be new.'}
if(!(Test-OrfenWithinPath $output ([IO.Path]::GetTempPath()))){throw 'Local test output must be under the temporary directory.'}
$scratch=Join-Path ([IO.Path]::GetTempPath()) ('Orfen-build-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $scratch | Out-Null
$previous=$env:ORFEN_LLAMA_RUNTIME_DIR
$buildSucceeded=$false
try {
    if($runtimeSource.RequiresIsolation){
        $runtimeStage=New-OrfenPublicRuntimeStage $dependencyRoot $pinned (Join-Path $scratch 'public-runtime')
        $llama=Join-Path $runtimeStage 'llama'
    }
    $env:ORFEN_LLAMA_RUNTIME_DIR=$null
    & dotnet publish (Join-Path $projectRoot 'Orfen.csproj') -c Release -r win-x64 --self-contained true --artifacts-path $scratch -p:CoreBuild=true -p:OrfenPackagingBuild=true -p:RestoreLockedMode=true -p:OrfenEdition=Public -p:OrfenLocalTestPackaging=true -p:ExcludeLlamaRuntime=true -p:PublishSingleFile=false -p:DebugType=None -o $output 2>&1 | Tee-Object -FilePath (Join-Path $scratch 'publish.log')
    if($LASTEXITCODE -ne 0){throw 'Publish failed.'}
    foreach($entry in $pinnedEntries){
        Copy-Item -LiteralPath (Join-Path $llama $entry.Name) -Destination $output
    }
    Copy-Item (Join-Path $projectRoot '..\LICENSE') (Join-Path $output 'LICENSE')
    Copy-Item (Join-Path $PSScriptRoot 'PUBLIC-README.txt') (Join-Path $output 'README.txt')
    Copy-Item (Join-Path $PSScriptRoot 'PUBLIC-THIRD-PARTY-NOTICES.md') (Join-Path $output 'THIRD_PARTY_NOTICES.md')
    $licenses=Join-Path $output 'licenses'
    New-Item -ItemType Directory -Path $licenses | Out-Null
    foreach($name in 'llama.cpp-MIT.txt','WTFPL-2.0.txt','JeremyAnsel-HLSL-Targets-MIT.txt','Markdig-BSD-2-Clause.txt','TextMateSharp-MIT.txt','GregsEx-MIT.txt','TextMateSharp-Grammars-Notices.txt'){Copy-Item (Join-Path $PSScriptRoot "ThirdPartyLicenses\$name") $licenses}
    $dotnet=Split-Path (Get-Command dotnet).Source -Parent
    Copy-Item (Join-Path $dotnet 'LICENSE.txt') (Join-Path $licenses 'dotnet-LICENSE.txt')
    Copy-Item (Join-Path $dotnet 'ThirdPartyNotices.txt') (Join-Path $licenses 'dotnet-ThirdPartyNotices.txt')
    @("Version: $version","Commit: $(if($SourceCommit){$SourceCommit}else{'unrecorded'})",'Edition: Public',"SDK: $sdk",'Source: exported public tree') | Set-Content (Join-Path $output 'BUILD-INFO.txt') -Encoding utf8
    Assert-OrfenPayload $output Public
    Write-OrfenPayloadManifest $output
    Assert-OrfenPayloadManifest $output
    if($DiscardAfterValidation){
        $directory=Get-Item -LiteralPath $output -Force
        while($directory){
            if($directory.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Reparse point in temporary build path.'}
            $directory=$directory.Parent
        }
        Remove-Item -LiteralPath $output -Recurse -Force -ErrorAction Stop
        Write-Host "Validated and removed temporary build: $output"
    } else {Write-Host "Validated local Public build: $output"}
    $buildSucceeded=$true
} catch {
    $_ | Out-String | Add-Content -LiteralPath (Join-Path $scratch 'failure.txt')
    throw
} finally {
    $env:ORFEN_LLAMA_RUNTIME_DIR=$previous
    if(!(Test-OrfenWithinPath $scratch ([IO.Path]::GetTempPath()))){throw 'Invalid scratch path.'}
    $removeScratch=$buildSucceeded
    if(!$buildSucceeded){
        $diagnostics=Join-Path ([IO.Path]::GetTempPath()) ('Orfen-build-failure-'+[guid]::NewGuid().ToString('N'))
        try {
            New-Item -ItemType Directory -Path $diagnostics | Out-Null
            foreach($name in 'publish.log','failure.txt'){
                $file=Join-Path $scratch $name
                if(Test-Path -LiteralPath $file){Copy-Item -LiteralPath $file -Destination $diagnostics}
            }
            $removeScratch=$true
            Write-Warning "Build diagnostics retained: $diagnostics"
        } catch {Write-Warning "Could not preserve diagnostics; keeping scratch: $scratch"}
    }
    if($removeScratch){Remove-Item -LiteralPath $scratch -Recurse -Force}
}
