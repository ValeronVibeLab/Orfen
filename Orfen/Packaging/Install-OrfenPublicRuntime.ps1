param(
    [string]$DependencyRoot=(Join-Path $env:LOCALAPPDATA 'Orfen\BuildDependencies'),
    [string]$ArchivePath
)
$ErrorActionPreference='Stop'
$manifest=Join-Path $PSScriptRoot 'PUBLIC-LLAMA.sha256'
. (Join-Path $PSScriptRoot 'OrfenPackaging.ps1')
$root=[IO.Path]::GetFullPath($DependencyRoot)
if(Test-Path -LiteralPath $root){throw 'DependencyRoot must be a new directory.'}
$scratch=Join-Path ([IO.Path]::GetTempPath()) ('Orfen-runtime-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $scratch | Out-Null
try {
    if(!$ArchivePath){
        $ArchivePath=Join-Path $scratch 'runtime.zip'
        Invoke-WebRequest 'https://github.com/ggml-org/llama.cpp/releases/download/b13548/llama-b13548-bin-win-cpu-x64.zip' -OutFile $ArchivePath
    }
    if((Get-FileHash -LiteralPath $ArchivePath -Algorithm SHA256).Hash -ne '1513a0fd44d607b42828b6499f56ff6b3c7a94bd91770e8305c90d408f44cbc6'){throw 'Runtime archive hash mismatch.'}
    $stage=Join-Path $scratch 'dependencies'
    $llama=Join-Path $stage 'llama'
    New-Item -ItemType Directory -Path $llama -Force | Out-Null
    $zip=[IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $ArchivePath).Path)
    try {
        foreach($line in Get-Content -LiteralPath $manifest){
            if($line -notmatch '^([a-f0-9]{64}) \*llama/([A-Za-z0-9_.-]+)$'){throw 'Invalid runtime manifest.'}
            $hash=$Matches[1];$name=$Matches[2]
            $entries=@($zip.Entries | Where-Object FullName -eq $name)
            if($entries.Count -ne 1){throw "Missing or duplicate runtime entry: $name"}
            $source=$entries[0].Open()
            $destination=[IO.File]::Create((Join-Path $llama $name))
            try {$source.CopyTo($destination)} finally {$destination.Dispose();$source.Dispose()}
            if((Get-FileHash -LiteralPath (Join-Path $llama $name) -Algorithm SHA256).Hash -ne $hash){throw "Runtime file hash mismatch: $name"}
        }
    } finally {$zip.Dispose()}
    Copy-Item -LiteralPath $manifest -Destination (Join-Path $stage 'MANIFEST.sha256')
    Assert-OrfenDependencyManifest $stage (Join-Path $stage 'MANIFEST.sha256') @('llama/')
    New-Item -ItemType Directory -Path (Split-Path $root -Parent) -Force | Out-Null
    Move-Item -LiteralPath $stage -Destination $root
    Write-Host "Runtime installed: $root"
} finally {
    if(!(Test-OrfenWithinPath $scratch ([IO.Path]::GetTempPath()))){throw 'Invalid scratch path.'}
    Remove-Item -LiteralPath $scratch -Recurse -Force
}
