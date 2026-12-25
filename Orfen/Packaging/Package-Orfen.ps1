param(
    [ValidateSet('Public')][string]$OrfenEdition='Public',
    [Parameter(Mandatory)][string]$BuildPath,
    [Parameter(Mandatory)][string]$ArchivePath,
    [switch]$LocalTestPackage
)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'OrfenPackaging.ps1')
$build=(Resolve-Path -LiteralPath $BuildPath).Path
$archive=[IO.Path]::GetFullPath($ArchivePath)
if($OrfenEdition -eq 'Public' -and !$LocalTestPackage){throw 'Public packaging is blocked except for local tests.'}
if($LocalTestPackage -and (!(Test-OrfenWithinPath $build ([IO.Path]::GetTempPath())) -or !(Test-OrfenWithinPath $archive ([IO.Path]::GetTempPath())))){throw 'Test packages must stay in the temporary directory.'}
if(Test-Path -LiteralPath $archive){throw 'Archive already exists.'}
if([IO.Path]::GetExtension($archive) -ne '.zip'){throw 'Archive must be a ZIP file.'}
if(Test-OrfenWithinPath $archive $build){throw 'Archive must be outside the build directory.'}
$info=Get-Content -LiteralPath (Join-Path $build 'BUILD-INFO.txt') -Raw
if($info -notmatch "(?m)^Edition: $OrfenEdition\r?$"){throw 'Build edition does not match.'}
Assert-OrfenPayload $build $OrfenEdition
Assert-OrfenPayloadManifest $build
$parent=Split-Path $archive -Parent
New-Item -ItemType Directory -Force -Path $parent | Out-Null
& tar.exe -a -c -f $archive -C $build .
if($LASTEXITCODE -ne 0){throw 'Archive creation failed.'}
& tar.exe -tf $archive | Out-Null
if($LASTEXITCODE -ne 0){throw 'Archive integrity check failed.'}
$check=Join-Path ([IO.Path]::GetTempPath()) ('Orfen-archive-check-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $check | Out-Null
try {
    & tar.exe -xf $archive -C $check
    if($LASTEXITCODE -ne 0){throw 'Archive extraction failed.'}
    Assert-OrfenPayloadManifest $check
} finally {
    if(!(Test-OrfenWithinPath $check ([IO.Path]::GetTempPath()))){throw 'Invalid archive check path.'}
    Remove-Item -LiteralPath $check -Recurse -Force
}
$duplicate=Find-OrfenDuplicateArchive $archive
if($duplicate){
    Remove-Item -LiteralPath $archive -Force -ErrorAction Stop
    Write-Host "Identical validated archive already exists: $duplicate"
    return
}
"$((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()) *$([IO.Path]::GetFileName($archive))" |
    Set-Content -LiteralPath "$archive.sha256" -Encoding ascii
Write-Host "Local archive validated: $archive"
