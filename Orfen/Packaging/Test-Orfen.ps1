param([string]$BuildPath,[switch]$TestStartup,[ValidateSet('Public')][string]$OrfenEdition='Public')
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'OrfenPackaging.ps1')
$root=(Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
if($BuildPath){
    $build=(Resolve-Path -LiteralPath $BuildPath).Path
    Assert-OrfenPayload $build Public
    Assert-OrfenPayloadManifest $build
    & (Join-Path $build 'llama-server.exe') --version
    if($LASTEXITCODE -ne 0){throw 'Runtime failed.'}
    if($TestStartup){
        if(!(Test-OrfenWithinPath $build ([IO.Path]::GetTempPath()))){throw 'Startup checks require a temporary build.'}
        $marker=Join-Path $build 'portable-profile.enabled';$profile=Join-Path $build 'Profile'
        if((Test-Path $marker) -or (Test-Path $profile)){throw 'Profile already exists.'}
        New-Item -ItemType File -Path $marker | Out-Null
        $process=$null
        try {
            # Seed the empty Public destination so startup verification never imports the user's legacy LocalAppData profile.
            New-Item -ItemType Directory -Path (Join-Path $profile 'Orfen.Public') -Force | Out-Null
            $process=Start-Process -FilePath (Join-Path $build 'Orfen.exe') -WindowStyle Hidden -PassThru
            $ready=Join-Path $profile 'Orfen.Public\startup-verification.json'
            for($i=0;$i -lt 60 -and !(Test-Path $ready) -and !$process.HasExited;$i++){Start-Sleep -Milliseconds 500;$process.Refresh()}
            if(!(Test-Path $ready)){$process.Refresh();$state=if($process.HasExited){"process exited with code $($process.ExitCode)"}else{'process remained running'};throw "Startup verification failed: $state; isolated profile marker was not written."}
            Write-Host 'Public startup passed.'
        } finally {
            if($process -and !$process.HasExited){Stop-Process -Id $process.Id;$process.WaitForExit()}
            if(Test-Path $profile){Remove-Item -LiteralPath $profile -Recurse -Force}
            Remove-Item -LiteralPath $marker -Force
        }
        Assert-OrfenPayloadManifest $build
    }
    return
}
& (Join-Path $PSScriptRoot 'Test-OrfenPublicRuntimeResolution.ps1')
$scratch=Join-Path ([IO.Path]::GetTempPath()) ('Orfen-tests-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $scratch | Out-Null
try {
    foreach($project in @('Orfen\Tests\Orfen.Statistics.Tests.csproj','Orfen\Tests\ContextInspector\Orfen.ContextInspector.Tests.csproj','Orfen.Tests\Orfen.Tests.csproj','Orfen.UiSmoke.Tests\Orfen.UiSmoke.Tests.csproj','Orfen\Tests\SharedPreferences\SharedPreferences.csproj')){
        $name=[IO.Path]::GetFileNameWithoutExtension($project)
        $out=Join-Path $scratch $name
        & dotnet build (Join-Path $root $project) -c Release --artifacts-path (Join-Path $scratch 'artifacts') -o $out -p:OrfenEdition=Public -p:ExcludeLlamaRuntime=true
        if($LASTEXITCODE -ne 0){throw "Test build failed: $name"}
        New-Item -ItemType File -Path (Join-Path $out 'portable-profile.enabled') | Out-Null
        & dotnet (Join-Path $out "$name.dll")
        if($LASTEXITCODE -ne 0){throw "Test failed: $name"}
        if($name -eq 'Orfen.Tests'){
            & dotnet (Join-Path $out "$name.dll") '--model-panel-ui'
            if($LASTEXITCODE -ne 0){
                $failureFile=Join-Path $out 'model-panel-ui-error.txt'
                if(Test-Path -LiteralPath $failureFile){Get-Content -LiteralPath $failureFile}
                throw 'MODEL-STATE model-panel UI check failed.'
            }
            & dotnet (Join-Path $out "$name.dll") '--participant-ui'
            if($LASTEXITCODE -ne 0){
                $failureFile=Join-Path $out 'participant-ui-error.txt'
                if(Test-Path -LiteralPath $failureFile){Get-Content -LiteralPath $failureFile}
                throw 'Participant UI check failed.'
            }
        }
    }
} finally {
    if(!(Test-OrfenWithinPath $scratch ([IO.Path]::GetTempPath()))){throw 'Invalid scratch path.'}
    Remove-Item -LiteralPath $scratch -Recurse -Force
}
