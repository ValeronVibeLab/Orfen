param([string]$Root,[switch]$VerifyManifest)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'OrfenPackaging.ps1')

function Assert-OrfenPublicSource([string]$Directory) {
    $files=@(Get-OrfenFiles $Directory)
    if($files | Where-Object { $_.Name -eq 'ButtonsGallery.cs' -or $_.FullName -match '(?i)Orfen-UI-Gallery' }){throw 'Internal UI Gallery source is forbidden in Public export.'}
    $uiSmokeProgram=Join-Path $Directory 'Orfen.UiSmoke.Tests/Program.cs'
    if(Test-Path -LiteralPath $uiSmokeProgram){
        $text=[IO.File]::ReadAllText($uiSmokeProgram)
        if($text -match 'ButtonsGallery|--buttons-gallery'){throw 'Internal UI Gallery entry point is forbidden in Public export.'}
    }
    $uiSmokeProject=Join-Path $Directory 'Orfen.UiSmoke.Tests/Orfen.UiSmoke.Tests.csproj'
    if((Test-Path -LiteralPath $uiSmokeProject) -and [IO.File]::ReadAllText($uiSmokeProject) -match 'ORFEN_UI_GALLERY'){
        throw 'Internal UI Gallery compilation is forbidden in Public export.'
    }
    foreach($dir in Get-ChildItem -LiteralPath $Directory -Recurse -Directory -Force){
        if($dir.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Source directory reparse point rejected.'}
        if($dir.Name -match '^(?i:\.git|VoiceRuntime|WhisperRuntime|VoiceExtras|Experiments|obj|bin|Profile|__pycache__)$'){throw "Forbidden source directory: $($dir.Name)"}
    }
    foreach($file in $files){
        if($file.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Source reparse point rejected.'}
        $relative=[IO.Path]::GetRelativePath($Directory,$file.FullName).Replace('\','/')
        if($relative -match '(?i)(^|/)(\.git|VoiceRuntime|WhisperRuntime|VoiceExtras|Experiments|obj|bin|Profile|__pycache__)(/|$)' -or
           $relative -match '(?i)(^|/)(Voice[^/]*|Whisper[^/]*|Tts[^/]*|Speech[^/]*|Audio[^/]*|MicrosoftRuntime[^/]*|MainWindow\.Voice|ruaccent[^/]*|piper[^/]*|espeak[^/]*|NAudio[^/]*)(/|\.|$)' -or
           $relative -match '(?i)\.(onnx|gguf|bin|dll|exe|wav|pyc|log|zip|jsonl|key|pfx)$'){
            throw "Forbidden source export path: $relative"
        }
        if($file.Extension -in @('.cs','.xaml','.csproj','.props','.ps1','.md','.txt','.json','.sha256')){
            $text=[IO.File]::ReadAllText($file.FullName)
            if($text -match '(?i)[a-z]:[\\/](Users|Documents and Settings)[\\/][^\\/\s"]+[\\/]|sk-(?:proj-[A-Za-z0-9_-]{30,}|[A-Za-z0-9]{40,})|gh[pousr]_[A-Za-z0-9]{30,}|github_pat_[A-Za-z0-9_]{30,}|-----BEGIN (?:RSA |EC |OPENSSH )?PRIVATE KEY-----|@?"[a-z]:[\\/](?![\\/])[^"\r\n]+"'){
                throw "Possible local path or secret: $relative"
            }
        }
    }
}

if($Root){
    $directory=(Resolve-Path -LiteralPath $Root).Path
    Assert-OrfenPublicSource $directory
    if($VerifyManifest){
        $manifest=Join-Path $directory 'PUBLIC-SOURCE.sha256'
        $listed=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        foreach($line in Get-Content -LiteralPath $manifest){
            if($line -notmatch '^([a-f0-9]{64}) \*(.+)$'){throw 'Invalid source manifest.'}
            $hash=$Matches[1];$relative=$Matches[2]
            $file=Join-Path $directory $relative
            if(!$listed.Add($relative) -or !(Test-OrfenWithinPath $file $directory) -or !(Test-Path -LiteralPath $file -PathType Leaf)){throw 'Invalid source manifest path.'}
            if((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $hash){throw "Source hash mismatch: $relative"}
        }
        $actual=@(Get-OrfenFiles $directory | Where-Object Name -ne 'PUBLIC-SOURCE.sha256').Count
        if($actual -ne $listed.Count){throw 'Source file count differs from manifest.'}
    }
    Write-Host 'Public source validation passed.'
}
