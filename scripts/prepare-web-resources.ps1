$ErrorActionPreference='Stop'
& (Join-Path $PSScriptRoot 'verify-resources.ps1')
& node (Join-Path $PSScriptRoot 'prepare-web-resources.mjs')
if($LASTEXITCODE -ne 0){throw 'Web resource preparation failed.'}