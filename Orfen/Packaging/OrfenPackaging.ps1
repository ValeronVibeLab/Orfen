$ErrorActionPreference='Stop'

function Test-OrfenWithinPath([string]$Path,[string]$Root) {
    $full=[IO.Path]::GetFullPath($Path)
    $parent=[IO.Path]::GetFullPath($Root).TrimEnd('\','/')+[IO.Path]::DirectorySeparatorChar
    return $full.StartsWith($parent,[StringComparison]::OrdinalIgnoreCase)
}

function Assert-OrfenDependencyManifest([string]$Root,[string]$Manifest,[string[]]$Prefixes=@()) {
    if(!(Test-Path -LiteralPath $Manifest -PathType Leaf)){throw "Missing dependency manifest: $Manifest"}
    $listed=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach($line in Get-Content -LiteralPath $Manifest) {
        if($line -notmatch '^([a-fA-F0-9]{64}) \*(.+)$'){throw "Invalid manifest entry in $Manifest"}
        $hash=$Matches[1];$relative=$Matches[2].Replace('\','/')
        if($Prefixes.Count -and !($Prefixes | Where-Object {$relative.StartsWith($_,[StringComparison]::OrdinalIgnoreCase)})){continue}
        if(!$listed.Add($relative)){throw "Duplicate manifest entry: $relative"}
        $file=Join-Path $Root $relative
        if(!(Test-OrfenWithinPath $file $Root) -or !(Test-Path -LiteralPath $file -PathType Leaf)){throw "Missing or invalid dependency: $relative"}
        if((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $hash){throw "Dependency hash mismatch: $relative"}
    }
    if(!$listed.Count){throw 'Dependency manifest has no matching entries.'}
    $directories=if($Prefixes.Count){@($Prefixes | ForEach-Object {Join-Path $Root $_})}else{@($Root)}
    foreach($directory in $directories){
        if((Get-Item -LiteralPath $directory -Force).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Dependency directory is a reparse point.'}
        if(Get-ChildItem -LiteralPath $directory -Recurse -Directory -Force | Where-Object {$_.Attributes -band [IO.FileAttributes]::ReparsePoint}){throw 'Dependency tree contains a reparse point.'}
        foreach($file in Get-ChildItem -LiteralPath $directory -Recurse -File -Force){
            $relative=[IO.Path]::GetRelativePath($Root,$file.FullName).Replace('\','/')
            if($file.Attributes -band [IO.FileAttributes]::ReparsePoint){throw "Dependency reparse point: $relative"}
            if(!$listed.Contains($relative) -and $relative -notin @('MANIFEST.sha256','PROVENANCE.txt','PAYLOAD.sha256')){throw "Unlisted dependency: $relative"}
        }
    }
}

function Get-OrfenPinnedPublicRuntimeEntries([string]$ManifestPath) {
    if(!(Test-Path -LiteralPath $ManifestPath -PathType Leaf)){throw "Missing pinned Public runtime manifest: $ManifestPath"}
    $entries=[Collections.Generic.List[object]]::new()
    $seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach($line in Get-Content -LiteralPath $ManifestPath){
        if($line -notmatch '^([a-fA-F0-9]{64}) \*llama/([A-Za-z0-9_.-]+)$'){throw "Invalid pinned Public runtime entry in $ManifestPath"}
        $relative="llama/$($Matches[2])"
        if(!$seen.Add($relative)){throw "Duplicate pinned Public runtime entry: $relative"}
        $entries.Add([pscustomobject]@{Hash=$Matches[1].ToLowerInvariant();Relative=$relative;Name=$Matches[2]})
    }
    if(!$entries.Count){throw "Pinned Public runtime manifest is empty: $ManifestPath"}
    return ,$entries.ToArray()
}

function Test-OrfenPublicRuntimeSource([string]$DependencyRoot,[string]$PinnedManifestPath) {
    $root=(Resolve-Path -LiteralPath $DependencyRoot).Path
    $entries=Get-OrfenPinnedPublicRuntimeEntries $PinnedManifestPath
    $manifest=Join-Path $root 'MANIFEST.sha256'
    if(!(Test-Path -LiteralPath $manifest -PathType Leaf)){throw "Incompatible Public dependency root '$root': MANIFEST.sha256 is missing. Use the installed 26-file Public runtime, or a combined dependency root containing llama/ and its manifest."}
    $isExact=((Get-FileHash -LiteralPath $manifest -Algorithm SHA256).Hash -eq (Get-FileHash -LiteralPath $PinnedManifestPath -Algorithm SHA256).Hash)
    if(!$isExact){
        $llama=Join-Path $root 'llama'
        if(!(Test-Path -LiteralPath $llama -PathType Container)){throw "Incompatible Public dependency root '$root': expected a Public runtime manifest or a combined root with llama/. Use Install-OrfenPublicRuntime.ps1 or pass a compatible -DependencyRoot."}
        Assert-OrfenDependencyManifest $root $manifest @('llama/')
    }
    $llamaRoot=Join-Path $root 'llama'
    foreach($entry in $entries){
        $file=Join-Path $llamaRoot $entry.Name
        if(!(Test-Path -LiteralPath $file -PathType Leaf)){throw "Public runtime is missing $($entry.Relative). Install the pinned runtime or repair the source dependency root."}
        if((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $entry.Hash){throw "Public runtime SHA-256 mismatch for $($entry.Relative). Restore the file matching PUBLIC-LLAMA.sha256; no runtime files were substituted."}
    }
    return [pscustomobject]@{Root=$root;LlamaRoot=$llamaRoot;Entries=$entries;RequiresIsolation=(!$isExact)}
}

function New-OrfenPublicRuntimeStage([string]$DependencyRoot,[string]$PinnedManifestPath,[string]$StagePath) {
    $stage=[IO.Path]::GetFullPath($StagePath)
    if(!(Test-OrfenWithinPath $stage ([IO.Path]::GetTempPath()))){throw 'Public runtime staging is restricted to the temporary directory.'}
    if(Test-Path -LiteralPath $stage){throw 'Public runtime staging path must be new.'}
    $source=Test-OrfenPublicRuntimeSource $DependencyRoot $PinnedManifestPath
    $llama=Join-Path $stage 'llama'
    New-Item -ItemType Directory -Path $llama -Force | Out-Null
    try {
        foreach($entry in $source.Entries){Copy-Item -LiteralPath (Join-Path $source.LlamaRoot $entry.Name) -Destination (Join-Path $llama $entry.Name)}
        Copy-Item -LiteralPath $PinnedManifestPath -Destination (Join-Path $stage 'MANIFEST.sha256')
        Assert-OrfenDependencyManifest $stage (Join-Path $stage 'MANIFEST.sha256') @('llama/')
        return $stage
    } catch {
        if(Test-Path -LiteralPath $stage){Remove-Item -LiteralPath $stage -Recurse -Force}
        throw
    }
}

function Get-OrfenFiles([string]$Root) {
    @(Get-ChildItem -LiteralPath $Root -Recurse -File -Force | Sort-Object FullName)
}

function Assert-OrfenAssemblyReferences([string]$Root) {
    $forbidden='(?i)^(NAudio(?:\.|$)|Piper(?:\.|$)|Whisper(?:\.|$)|stressonnx(?:\.|$)|RUAccent(?:\.|$)|System\.Speech$)'
    foreach($file in Get-ChildItem -LiteralPath $Root -Recurse -File -Filter '*.dll'){
        $stream=[IO.File]::OpenRead($file.FullName)
        try {
            $reader=[System.Reflection.PortableExecutable.PEReader]::new($stream)
            try {
                if(!$reader.HasMetadata){continue}
                $metadata=[System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($reader)
                foreach($handle in $metadata.AssemblyReferences){
                    $name=$metadata.GetString($metadata.GetAssemblyReference($handle).Name)
                    if($name -match $forbidden){throw "Forbidden assembly reference $name in $($file.Name)"}
                }
            } finally {$reader.Dispose()}
        } finally {$stream.Dispose()}
    }
}

function Assert-OrfenPublicLicenses([string]$Root) {
    $required=@('LICENSE','LICENSE-LLVM-OpenMP','THIRD_PARTY_NOTICES.md',
        'licenses/llama.cpp-MIT.txt','licenses/WTFPL-2.0.txt','licenses/JeremyAnsel-HLSL-Targets-MIT.txt',
        'licenses/TextMateSharp-MIT.txt','licenses/GregsEx-MIT.txt','licenses/TextMateSharp-Grammars-Notices.txt',
        'licenses/dotnet-LICENSE.txt','licenses/dotnet-ThirdPartyNotices.txt',
        'Assets/Fonts/Inter-LICENSE.txt','Assets/Fonts/SourceSans3-LICENSE.txt')
    foreach($name in $required){
        if(!(Test-Path -LiteralPath (Join-Path $Root $name) -PathType Leaf)){throw "Missing public license: $name"}
    }
    $omp=Join-Path $Root 'LICENSE-LLVM-OpenMP'
    if((Get-FileHash -LiteralPath $omp -Algorithm SHA256).Hash -ne 'FDAD1758A9E1F9D5A81E18879B3406772115EDC92C24BFA36B70C654F325E8E4'){throw 'LLVM OpenMP license hash mismatch.'}
    $notice=Get-Content -LiteralPath (Join-Path $Root 'THIRD_PARTY_NOTICES.md') -Raw
    foreach($match in [regex]::Matches($notice,'(?:licenses|Assets/Fonts)/[A-Za-z0-9._-]+|LICENSE-LLVM-OpenMP')){
        if(!(Test-Path -LiteralPath (Join-Path $Root $match.Value) -PathType Leaf)){throw "Broken public license reference: $($match.Value)"}
    }
    if(!$notice.Contains('LICENSE-LLVM-OpenMP')){throw 'Missing LLVM OpenMP notice reference.'}
}

function Assert-OrfenPayload([string]$Root,[ValidateSet('Public')][string]$Edition) {
    $rootPath=(Resolve-Path -LiteralPath $Root).Path
    foreach($directory in Get-ChildItem -LiteralPath $rootPath -Recurse -Directory -Force){
        if($directory.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Reparse directory in payload.'}
        if($Edition -eq 'Public' -and $directory.Name -match '(?i)^(VoiceRuntime|WhisperRuntime|ru_ruaccent|stressonnx|piper|espeak-ng-data)$'){throw "Forbidden public directory: $($directory.Name)"}
    }
    foreach($file in Get-OrfenFiles $rootPath){
        if($file.Attributes -band [IO.FileAttributes]::ReparsePoint){throw "Reparse point in payload: $($file.Name)"}
        $relative=[IO.Path]::GetRelativePath($rootPath,$file.FullName).Replace('\','/')
        if($relative -eq 'portable-profile.enabled' -and $Edition -eq 'Personal'){continue}
        if($relative -match '(?i)(^|/)(Profile|portable-profile\.enabled|\.git|__pycache__|\.env|secrets\.json|app-settings\.json|tts-settings\.json|chats\.json|model-profiles\.json|operations\.jsonl)(/|$)' -or
           $relative -match '(?i)\.(gguf|log|jsonl|pdb|pyc|tmp|sqlite|sqlite3|db|key|pfx)$'){
            throw "Private or temporary payload: $relative"
        }
        if($Edition -eq 'Public' -and (
            $relative -match '(?i)(^|/)(VoiceRuntime|WhisperRuntime|piper[^/]*|espeak[^/]*|ru_ruaccent|stressonnx[^/]*|ruaccent[^/]*|NAudio[^/]*|whisper[^/]*|VoiceExtras)(/|$)' -or
            $relative -match '(?i)(^|/)(VOICE[_-]|MODEL_CARD|.*\.onnx(?:\.json)?$|.*\.wav$|.*\.bin$|python(?:\d+|w|3)?\.(exe|dll)$)' -or
            $relative -match '(?i)llama-tts')){
            throw "Forbidden public voice payload: $relative"
        }
        if($file.Extension -in @('.json','.txt','.md','.config','.xml','.py','.ini','.cfg','.pem') -and $file.Length -lt 4194304){
            $text=[IO.File]::ReadAllText($file.FullName)
            $localUser=[regex]::Escape([string]$env:USERNAME)
            if($text -match "(?i)[a-z]:\\Users\\$localUser\\|file:///+[a-z]:/Users/$localUser/|sk-(?:proj-[A-Za-z0-9_-]{30,}|[A-Za-z0-9]{40,})|gh[pousr]_[A-Za-z0-9]{30,}|github_pat_[A-Za-z0-9_]{30,}|-----BEGIN (?:RSA |EC |OPENSSH )?PRIVATE KEY-----"){
                throw "Possible local path or secret in payload: $relative"
            }
        }
    }
    foreach($required in 'Orfen.exe','Orfen.dll','Orfen.deps.json','llama-server.exe','llama-fit-params.exe','ggml-base.dll','libomp.dll','LICENSE','README.txt'){
        if(!(Test-Path -LiteralPath (Join-Path $rootPath $required) -PathType Leaf)){throw "Missing payload file: $required"}
    }
    if ($Edition -eq 'Public') { Assert-OrfenPublicLicenses $rootPath }
    $deps=Get-Content -LiteralPath (Join-Path $rootPath 'Orfen.deps.json') -Raw | ConvertFrom-Json
    $audioDeps=@($deps.libraries.PSObject.Properties.Name | Where-Object {$_ -match '(?i)^(NAudio|piper|whisper|stressonnx|ruaccent|espeak)'})
    if($audioDeps.Count){throw "Forbidden public dependency: $($audioDeps -join ', ')"}
    Assert-OrfenAssemblyReferences $rootPath
}

function Write-OrfenPayloadManifest([string]$Root) {
    Get-OrfenFiles $Root | Where-Object Name -ne 'PAYLOAD.sha256' | ForEach-Object {
        $relative=[IO.Path]::GetRelativePath($Root,$_.FullName).Replace('\','/')
        "$((Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()) *$relative"
    } | Set-Content -LiteralPath (Join-Path $Root 'PAYLOAD.sha256') -Encoding utf8
}

function Find-OrfenDuplicateArchive([string]$Archive) {
    $file=Get-Item -LiteralPath $Archive
    $hash=(Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
    foreach($candidate in Get-ChildItem -LiteralPath $file.DirectoryName -File -Filter '*.zip'){
        if($candidate.FullName -eq $file.FullName -or $candidate.Length -ne $file.Length){continue}
        if((Get-FileHash -LiteralPath $candidate.FullName -Algorithm SHA256).Hash -eq $hash){return $candidate.FullName}
    }
    return $null
}

function Assert-OrfenPayloadManifest([string]$Root) {
    $manifest=Join-Path $Root 'PAYLOAD.sha256'
    Assert-OrfenDependencyManifest $Root $manifest
    $expected=@(Get-Content -LiteralPath $manifest).Count
    $actual=@(Get-OrfenFiles $Root | Where-Object Name -ne 'PAYLOAD.sha256').Count
    if($actual -ne $expected){throw 'Payload file count differs from manifest.'}
}
