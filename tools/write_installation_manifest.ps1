param([Parameter(Mandatory=$true)][string]$Directory,[Parameter(Mandatory=$true)][string]$Version)
$ErrorActionPreference='Stop'
function Get-StudioFileDigest([string]$Path) {
    $stream=[IO.File]::OpenRead($Path)
    try {
        $sha=[Security.Cryptography.SHA256]::Create()
        try { return [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','') }
        finally { $sha.Dispose() }
    } finally { $stream.Dispose() }
}
$root=[IO.Path]::GetFullPath($Directory)
$assemblyVersion=[Reflection.AssemblyName]::GetAssemblyName((Join-Path $root 'WarbandStudio.dll')).Version
$expected=[version]$Version
if ($assemblyVersion.Major -ne $expected.Major -or $assemblyVersion.Minor -ne $expected.Minor -or
    $assemblyVersion.Build -ne [Math]::Max(0,$expected.Build)) {
    throw "WarbandStudio.dll version $assemblyVersion does not match manifest version $Version"
}
$repo=Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\GITHUB_REPO.txt') -Encoding UTF8 |
    ForEach-Object { $_.Trim() } | Where-Object { $_ -and !$_.StartsWith('#') } | Select-Object -First 1
if (!$repo) { throw 'Missing update repository in GITHUB_REPO.txt' }
Set-Content -LiteralPath (Join-Path $root 'update_repo.txt') -Value $repo -Encoding ASCII
$paths=@('WarbandStudio.exe','WarbandStudio.dll','WarbandStudio.deps.json','WarbandStudio.runtimeconfig.json',
    'WarbandStudio.Core.dll','WarbandStudio.Pack.dll','WarbandStudio.Packfile.dll','WarbandStudio.Rpfm.dll','WarbandStudio.Editors.dll',
    'Web/canvas.html','schemas/schema_wh3.ron','update_repo.txt')
$files=[ordered]@{}
foreach($path in $paths) {
    $full=Join-Path $root $path
    if(!(Test-Path -LiteralPath $full -PathType Leaf)){throw "Missing release file: $path"}
    $files[$path]=Get-StudioFileDigest $full
}
$components=[ordered]@{}
$references=[ordered]@{}
$other=@(Get-ChildItem -LiteralPath $root -File | Where-Object { $_.Extension -in @('.dll','.exe','.json') -and !$files.Contains($_.Name) })
foreach($folder in @('rpfm','bundled','runtimes')+@(Get-ChildItem -LiteralPath $root -Directory|Where-Object {$_.Name -match '^[a-z]{2}(-[A-Za-z]{2,4})?$'}|ForEach-Object {$_.Name})) {
    $path=Join-Path $root $folder
    if(Test-Path -LiteralPath $path){$other+=Get-ChildItem -LiteralPath $path -File -Recurse}
}
foreach($file in $other|Sort-Object FullName) {
    if($file.Attributes -band [IO.FileAttributes]::ReparsePoint){throw "Component path is a link: $($file.FullName)"}
    $relative=$file.FullName.Substring($root.TrimEnd('\','/').Length+1).Replace('\','/')
    $hash=Get-StudioFileDigest $file.FullName
    if ($relative.StartsWith('bundled/uilibrary/',[StringComparison]::OrdinalIgnoreCase)) { $references[$relative]=$hash }
    else { $components[$relative]=$hash }
}
if(!$components.Contains('rpfm/rpfm_cli.exe')){throw 'Missing bundled RPFM component'}
$manifest=[ordered]@{Format=2;Version=$Version;Files=$files;Components=$components;ReferenceFiles=$references}|ConvertTo-Json -Depth 4
[IO.File]::WriteAllText((Join-Path $root 'schemas/installation-manifest.json'),$manifest,[Text.UTF8Encoding]::new($false))
