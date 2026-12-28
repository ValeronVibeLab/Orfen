param(
    [ValidateSet('Public')][string]$OrfenEdition='Public',
    [Parameter(Mandatory)][string]$BuildPath,
    [Parameter(Mandatory)][string]$ArchivePath,
    [switch]$LocalTestPackage,
    [switch]$ReleasePackage
)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'OrfenPackaging.ps1')
$build=(Resolve-Path -LiteralPath $BuildPath).Path
$archive=[IO.Path]::GetFullPath($ArchivePath)
if($LocalTestPackage -and $ReleasePackage){throw 'Local test and release packaging modes are mutually exclusive.'}
if($OrfenEdition -eq 'Public' -and !$LocalTestPackage -and !$ReleasePackage){throw 'Public packaging requires an explicit local-test or release mode.'}
if($ReleasePackage -and $OrfenEdition -ne 'Public'){throw 'Release packaging mode is reserved for the Public edition.'}
if($LocalTestPackage -and (!(Test-OrfenWithinPath $build ([IO.Path]::GetTempPath())) -or !(Test-OrfenWithinPath $archive ([IO.Path]::GetTempPath())))){throw 'Test packages must stay in the temporary directory.'}
if($ReleasePackage){
    $projectRoot=(Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
    [xml]$projectXml=Get-Content -LiteralPath (Join-Path $projectRoot 'Orfen\Orfen.csproj')
    $releaseVersion=([string]$projectXml.Project.PropertyGroup.Version).Trim()
    if(!$releaseVersion){throw 'Project version missing.'}
    $releaseRoot=[IO.Path]::GetFullPath((Join-Path $projectRoot "..\..\Releases\Orfen-$releaseVersion-SYNTAX"))
    $expectedBuild=Join-Path $releaseRoot 'Public'
    $expectedArchive=Join-Path $releaseRoot "Orfen-$releaseVersion-SYNTAX-Public-win-x64.zip"
    if(![string]::Equals($build,$expectedBuild,[StringComparison]::OrdinalIgnoreCase)){throw "Release Public build must be the Public directory in the Orfen-$releaseVersion-SYNTAX release folder."}
    if(![string]::Equals($archive,$expectedArchive,[StringComparison]::OrdinalIgnoreCase)){throw 'Release Public archive must use the approved Windows x64 release path and name.'}
}
if(Test-Path -LiteralPath $archive){throw 'Archive already exists.'}
if([IO.Path]::GetExtension($archive) -ne '.zip'){throw 'Archive must be a ZIP file.'}
if(Test-OrfenWithinPath $archive $build){throw 'Archive must be outside the build directory.'}
$info=Get-Content -LiteralPath (Join-Path $build 'BUILD-INFO.txt') -Raw
if($info -notmatch "(?m)^Edition: $OrfenEdition\r?$"){throw 'Build edition does not match.'}
if($ReleasePackage){
    $projectRoot=(Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
    [xml]$projectXml=Get-Content -LiteralPath (Join-Path $projectRoot 'Orfen\Orfen.csproj')
    $releaseVersion=([string]$projectXml.Project.PropertyGroup.Version).Trim()
    if($info -notmatch ('(?m)^Version: '+[regex]::Escape($releaseVersion)+'\r?$')){throw "Release Public build version does not match $releaseVersion."}
}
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
