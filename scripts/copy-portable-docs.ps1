$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$outputRoot = Join-Path $projectRoot 'dist'
$version = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $outputRoot 'WhatThePort.exe')).FileVersion
if ($version -notmatch '^\d+\.\d+\.\d+(?:\.\d+)?$') { throw 'Missing portable app version.' }
Copy-Item -LiteralPath (Join-Path $projectRoot 'LICENSE') -Destination $outputRoot -Force
Copy-Item -LiteralPath (Join-Path $projectRoot 'assets\portable-README.md') -Destination (Join-Path $outputRoot 'README.md') -Force
$packageDocs = [IO.Path]::GetFullPath((Join-Path $outputRoot 'docs'))
if ($packageDocs -ne [IO.Path]::GetFullPath((Join-Path $projectRoot 'dist\docs'))) { throw 'Unexpected package documentation path.' }
if (Test-Path -LiteralPath $packageDocs) { Remove-Item -LiteralPath $packageDocs -Recurse -Force }
New-Item -ItemType Directory -Path $packageDocs -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $projectRoot 'docs\usage.md') -Destination $packageDocs -Force
Copy-Item -LiteralPath (Join-Path $projectRoot 'CHANGELOG.md') -Destination $packageDocs -Force
Copy-Item -LiteralPath (Join-Path $projectRoot 'docs\images') -Destination $packageDocs -Recurse -Force
$template = [IO.File]::ReadAllText((Join-Path $projectRoot 'assets\portable-security.md'))
[IO.File]::WriteAllText((Join-Path $packageDocs 'download-security.md'), $template.Replace('{{VERSION}}', $version))
