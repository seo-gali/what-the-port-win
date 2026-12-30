$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
[void][Reflection.Assembly]::LoadFrom((Join-Path $projectRoot 'dist\WhatThePort.Core.dll'))
[void][Reflection.Assembly]::LoadFrom((Join-Path $projectRoot 'dist\wtp.exe'))
$profileRoot = Join-Path $projectRoot ('artifacts\cli-links-' + [Guid]::NewGuid().ToString('N'))
$folder = (New-Item -ItemType Directory -Path (Join-Path $profileRoot 'test app')).FullName
$file = Join-Path $profileRoot 'links.json'
$preview = 'https://app.vercel.app'

function Invoke-LinkCommand([string[]]$Options) {
    $command = @('link', '--port', '3000', '--folder', $folder) + $Options
    if ([WhatThePort.Cli.Program]::Run($command, $profileRoot) -ne 0) { throw 'CLI link command failed.' }
    $links = @(Get-Content -Raw -LiteralPath $file -Encoding UTF8 | ConvertFrom-Json)
    if ($links.Count -ne 1 -or $links[0].Port -ne 3000) { throw 'Expected one saved link.' }
    return $links[0]
}

$first = Invoke-LinkCommand @('--agent', 'codex', '--session', 'session-1')
$second = Invoke-LinkCommand @('--preview', $preview)
$third = Invoke-LinkCommand @('--agent', 'claude', '--session', 'session-2')
if ($first.Session -ne 'session-1' -or $second.Session -ne 'session-1' -or $second.Agent -ne 'Codex' -or
    $second.Preview -ne $preview -or $third.Preview -ne $preview -or $third.Agent -ne 'Claude Code' -or $third.Session -ne 'session-2') {
    Write-Output 'FAIL [CLILINK] CLI help examples must preserve omitted session and preview fields'
    exit 1
}
$cleared = Invoke-LinkCommand @('--session', '')
if ($cleared.Session -or $cleared.Agent -or $cleared.Preview -ne $preview) { throw 'Only the session should be cleared.' }
$cleared = Invoke-LinkCommand @('--agent', 'codex', '--session', 'session-3', '--preview', '')
if ($cleared.Preview -or $cleared.Session -ne 'session-3') { throw 'Only the preview should be cleared.' }
Write-Output 'PASS [CLILINK] CLI help examples preserve omitted fields and allow explicit clearing'
