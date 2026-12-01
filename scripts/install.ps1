param([switch]$StartWithWindows)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$source = Join-Path $projectRoot 'dist'
if (-not (Test-Path -LiteralPath (Join-Path $source 'WhatThePort.exe'))) { & (Join-Path $PSScriptRoot 'build.ps1') }
& (Join-Path $PSScriptRoot 'verify-resources.ps1')
$manifest=Get-Content -LiteralPath (Join-Path $projectRoot 'assets/resource-integrity.json') -Encoding UTF8 -Raw|ConvertFrom-Json
$fontPins=@($manifest.files|Where-Object {$_.path.StartsWith('assets/fonts/')})
$fontFolder=Join-Path $source 'fonts'
if(@(Get-ChildItem -LiteralPath $fontFolder -Force).Count -ne $fontPins.Count){throw 'Missing or unrecorded installation font.'}
foreach($pin in $fontPins){
    $file=Join-Path $fontFolder ([IO.Path]::GetFileName($pin.path))
    $item=Get-Item -LiteralPath $file -Force
    if($item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -or $item.Length -ne $pin.bytes -or (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant() -ne $pin.sha256){throw 'Installation font integrity check failed.'}
}
$installRoot = Join-Path $env:LOCALAPPDATA 'Programs\WhatThePort'
New-Item -ItemType Directory -Path $installRoot -Force | Out-Null
foreach ($name in @('WhatThePort.exe', 'WhatThePort.exe.config', 'WhatThePort.Core.dll', 'wtp.exe', 'LICENSE', 'README.md', 'fonts', 'docs')) {
    Copy-Item -LiteralPath (Join-Path $source $name) -Destination $installRoot -Recurse -Force
}
$shell = New-Object -ComObject WScript.Shell
$shortcut = $shell.CreateShortcut((Join-Path ([Environment]::GetFolderPath('Programs')) 'What the Port.lnk'))
$shortcut.TargetPath = Join-Path $installRoot 'WhatThePort.exe'
$shortcut.WorkingDirectory = $installRoot
$shortcut.Save()
if ($StartWithWindows) {
    Add-Type -Path (Join-Path $installRoot 'WhatThePort.Core.dll')
    [WhatThePort.StartupRegistration]::Set($true,(Join-Path $installRoot 'WhatThePort.exe'),[Environment]::GetFolderPath('Startup'))
}
Write-Output "Installed: $installRoot"
Write-Output 'Open What the Port from the Start menu. The installer does not modify PATH.'
