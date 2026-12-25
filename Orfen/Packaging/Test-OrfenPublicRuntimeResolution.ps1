$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'OrfenPackaging.ps1')
$scratch=Join-Path ([IO.Path]::GetTempPath()) ('Orfen-runtime-resolution-test-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $scratch | Out-Null
function Assert-Fails([scriptblock]$Action,[string]$Pattern,[string]$Name){
    try {& $Action;throw "Expected failure did not occur: $Name"}
    catch {if($_.Exception.Message -notmatch $Pattern){throw "Unexpected failure for ${Name}: $($_.Exception.Message)"}}
}
function Write-TestManifest([string]$Root,[string[]]$Names){
    $lines=foreach($name in $Names){$file=Join-Path $Root $name;"$((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant()) *$($name.Replace('\','/'))"}
    Set-Content -LiteralPath (Join-Path $Root 'MANIFEST.sha256') -Value $lines -Encoding utf8
}
try {
    $combined=Join-Path $scratch 'combined'
    $llama=Join-Path $combined 'llama'
    New-Item -ItemType Directory -Path $llama -Force | Out-Null
    $names=@('llama-server.exe','llama-fit-params.exe','ggml-base.dll')
    foreach($name in $names){[IO.File]::WriteAllText((Join-Path $llama $name),"test-$name")}
    $pinned=Join-Path $scratch 'PUBLIC-LLAMA.sha256'
    $pinLines=foreach($name in $names){$file=Join-Path $llama $name;"$((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant()) *llama/$name"}
    Set-Content -LiteralPath $pinned -Value $pinLines -Encoding utf8
    $voice=Join-Path $combined 'VoiceRuntime';New-Item -ItemType Directory -Path $voice | Out-Null
    [IO.File]::WriteAllText((Join-Path $voice 'private.dat'),'not-public')
    Write-TestManifest $combined (@($names | ForEach-Object {"llama/$_"})+@('VoiceRuntime/private.dat'))
    $sourceHash=(Get-FileHash -LiteralPath (Join-Path $combined 'MANIFEST.sha256') -Algorithm SHA256).Hash

    $selection=Test-OrfenPublicRuntimeSource $combined $pinned
    if(!$selection.RequiresIsolation){throw 'Combined Personal dependency root was not classified for Public isolation.'}
    $stage=New-OrfenPublicRuntimeStage $combined $pinned (Join-Path $scratch 'stage')
    if((Get-FileHash -LiteralPath (Join-Path $stage 'MANIFEST.sha256') -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath $pinned -Algorithm SHA256).Hash){throw 'Staged runtime manifest differs from the pinned manifest.'}
    $stagedFiles=@(Get-ChildItem -LiteralPath (Join-Path $stage 'llama') -File | Select-Object -ExpandProperty Name)
    if($stagedFiles.Count -ne $names.Count -or @($stagedFiles | Where-Object {$_ -notin $names}).Count){throw 'Staged runtime contains missing or extra files.'}
    $direct=Test-OrfenPublicRuntimeSource $stage $pinned
    if($direct.RequiresIsolation){throw 'Exact Public dependency root was not accepted directly.'}

    $missing=Join-Path $scratch 'missing'
    New-Item -ItemType Directory -Path $missing | Out-Null
    Copy-Item -Path (Join-Path $combined '*') -Destination $missing -Recurse -Force
    Remove-Item -LiteralPath (Join-Path $missing 'llama/ggml-base.dll')
    Assert-Fails {Test-OrfenPublicRuntimeSource $missing $pinned} 'missing|Missing' 'missing pinned file'

    $badHash=Join-Path $scratch 'bad-hash'
    New-Item -ItemType Directory -Path $badHash | Out-Null
    Copy-Item -Path (Join-Path $combined '*') -Destination $badHash -Recurse -Force
    [IO.File]::WriteAllText((Join-Path $badHash 'llama/llama-server.exe'),'tampered')
    Assert-Fails {Test-OrfenPublicRuntimeSource $badHash $pinned} 'hash mismatch|SHA-256 mismatch' 'pinned hash mismatch'

    $incompatible=Join-Path $scratch 'incompatible'
    New-Item -ItemType Directory -Path $incompatible | Out-Null
    Set-Content -LiteralPath (Join-Path $incompatible 'MANIFEST.sha256') -Value 'test' -Encoding utf8
    Assert-Fails {Test-OrfenPublicRuntimeSource $incompatible $pinned} 'Incompatible Public dependency root' 'explicit incompatible root'
    if((Get-FileHash -LiteralPath (Join-Path $combined 'MANIFEST.sha256') -Algorithm SHA256).Hash -ne $sourceHash){throw 'Combined dependency manifest was modified.'}
    Write-Host 'Public runtime selection checks passed: combined source, exact Public root, missing file, SHA-256 mismatch, incompatible root, and source immutability.'
} finally {
    if(!(Test-OrfenWithinPath $scratch ([IO.Path]::GetTempPath()))){throw 'Invalid test scratch path.'}
    Remove-Item -LiteralPath $scratch -Recurse -Force
}
