param([string]$RootDirectory)
$ErrorActionPreference='Stop'
if(-not $RootDirectory){$RootDirectory=Split-Path -Parent $PSScriptRoot}
$RootDirectory=[IO.Path]::GetFullPath($RootDirectory)
$manifest=Get-Content -LiteralPath (Join-Path $RootDirectory 'assets/resource-integrity.json') -Encoding UTF8 -Raw|ConvertFrom-Json
if($manifest.schema -ne 1 -or -not $manifest.files.Count){throw 'Invalid resource integrity manifest.'}
function ResourcePath([string]$relative){
    if([IO.Path]::IsPathRooted($relative) -or $relative -match '\\|(^|/)\.\.?(/|$)' -or [string]::IsNullOrWhiteSpace($relative)){throw 'Invalid resource path.'}
    $current=$RootDirectory
    foreach($part in $relative.Split('/')){
        if(-not $part){throw 'Invalid resource path.'}
        $current=Join-Path $current $part
        if((Get-Item -LiteralPath $current -Force).Attributes -band [IO.FileAttributes]::ReparsePoint){throw "Resource link is not allowed: $relative"}
    }
    return $current
}
$known=@{}
foreach($entry in $manifest.files){
    if($known.ContainsKey($entry.path) -or $entry.sha256 -cnotmatch '^[a-f0-9]{64}$' -or $entry.bytes -le 0 -or -not $entry.source -or -not $entry.revision){throw 'Invalid resource integrity record.'}
    $file=ResourcePath $entry.path
    if((Get-Item -LiteralPath $file).PSIsContainer -or (Get-Item -LiteralPath $file).Length -ne $entry.bytes -or (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant() -ne $entry.sha256){throw "Resource integrity check failed: $($entry.path)"}
    $known[$entry.path]=$true
}
foreach($directory in $manifest.managedDirectories){
    $folder=ResourcePath $directory
    foreach($item in Get-ChildItem -LiteralPath $folder -Force){
        $name=$directory+'/'+$item.Name
        if($item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -or -not $known.ContainsKey($name)){throw "Unrecorded resource: $name"}
    }
}
Write-Output ("Verified {0} pinned resources." -f $manifest.files.Count)