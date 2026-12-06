param(
    [Parameter(Mandatory=$true)][ValidateSet('Candidate', 'Finalize')][string]$Phase,
    [string]$CandidateDirectory,
    [string]$AntivirusRecord,
    [switch]$AllowUnsigned
)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$artifacts = Join-Path $projectRoot 'artifacts'
$downloads = Join-Path $projectRoot 'docs\downloads'
$source = Get-Content -LiteralPath (Join-Path $projectRoot 'src\Core\AppVersion.cs') -Raw
$version = [regex]::Match($source, 'Current\s*=\s*"(\d+\.\d+\.\d+(?:\.\d+)?)"').Groups[1].Value
if (-not $version) { throw 'Could not read the release version from AppVersion.cs.' }
$changelog = Get-Content -LiteralPath (Join-Path $projectRoot 'CHANGELOG.md') -Raw -Encoding UTF8
$releaseNotes = [regex]::Match($changelog, ('(?ms)^## ' + [regex]::Escape($version) + '(?:[ \t]|\r?$).*?(?=^## |\z)'))
if (-not $releaseNotes.Success) { throw "Add a CHANGELOG.md section for $version before preparing the release." }
$exeName = "WhatThePort-v${version}.exe"
$zipName = "WhatThePort-v${version}-Windows-x64.zip"
$functionalName = "FUNCTIONAL-TESTS-$version.json"
$scanName = "VIRUSTOTAL-$version.json"

function Sha256([string]$file) { (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant() }
function Read-Json([string]$file) { [IO.File]::ReadAllText($file) | ConvertFrom-Json }
function Write-Json([string]$file, $value) {
    [IO.File]::WriteAllText($file, ($value | ConvertTo-Json -Depth 8) + [Environment]::NewLine)
}

function Test-Gui([string]$executable, [string]$report) {
    $process = Start-Process -FilePath $executable -WorkingDirectory (Split-Path -Parent $executable) `
        -ArgumentList '--smoke-test', ('"' + $report + '"') -WindowStyle Hidden -PassThru
    try {
        $processHandle = $process.Handle
        if (-not $process.WaitForExit(20000)) { throw "GUI E2E timed out: $executable" }
        if ($process.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $report) -or
            [IO.File]::ReadAllText($report) -notmatch '(?m)^result=PASS\r?$') { throw "GUI E2E failed: $executable" }
        return [ordered]@{command=([IO.Path]::GetFileName($executable) + ' --smoke-test'); exitCode=$process.ExitCode; logSha256=(Sha256 $report)}
    } finally {
        if (-not $process.HasExited) { $process.Kill(); $process.WaitForExit(5000) | Out-Null }
        $process.Dispose()
    }
}

if ($Phase -eq 'Candidate') {
    if ($CandidateDirectory -or $AntivirusRecord) { throw 'CandidateDirectory and AntivirusRecord are for Finalize.' }
    & (Join-Path $PSScriptRoot 'build-single-file.ps1')
    & (Join-Path $PSScriptRoot 'package.ps1') -RequireSignature:(-not $AllowUnsigned)
    $folder = Join-Path $artifacts ('release-v' + $version + '-' + [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss-fff') + 'Z')
    $e2e = Join-Path $folder 'e2e'
    New-Item -ItemType Directory -Path $e2e | Out-Null
    Write-Output "Candidate evidence: $folder"
    $exe = Join-Path $folder $exeName
    $zip = Join-Path $folder $zipName
    Copy-Item -LiteralPath (Join-Path $artifacts 'single-file\WhatThePort.exe') -Destination $exe
    Copy-Item -LiteralPath (Join-Path $artifacts 'WhatThePort-Windows-x64.zip') -Destination $zip
    $exeReport = Join-Path $folder 'EXE-INFO.json'
    $zipReport = Join-Path $folder 'PACKAGE-INFO.json'
    & (Join-Path $PSScriptRoot 'verify-single-file.ps1') -ExecutablePath $exe -ReportPath $exeReport -RequireSignature:(-not $AllowUnsigned)
    & (Join-Path $PSScriptRoot 'verify-package.ps1') -PackagePath $zip -ReportPath $zipReport -RequireSignature:(-not $AllowUnsigned)
    $exeInfo = Read-Json $exeReport
    $zipInfo = Read-Json $zipReport
    if ($exeInfo.executable.version -ne $version -or @($zipInfo.binaries | Where-Object version -ne $version).Count) {
        throw 'Candidate binaries do not match AppVersion.cs.'
    }

    $runtime = Join-Path $e2e 'zip-runtime'
    [IO.Compression.ZipFile]::ExtractToDirectory($zip, $runtime)
    foreach ($binary in $zipInfo.binaries) {
        if ((Sha256 (Join-Path $runtime $binary.name)) -ne $binary.sha256) { throw "Extracted binary SHA-256 mismatch: $($binary.name)" }
    }
    $standaloneRun = Test-Gui $exe (Join-Path $e2e 'standalone-smoke.txt')
    $zipRun = Test-Gui (Join-Path $runtime 'WhatThePort.exe') (Join-Path $e2e 'zip-smoke.txt')
    $listener = New-Object Net.Sockets.TcpListener ([Net.IPAddress]::Loopback), 0
    $listener.Start()
    try {
        $port = $listener.LocalEndpoint.Port
        $json = & (Join-Path $runtime 'wtp.exe') list --json --all
        $cliExit = $LASTEXITCODE
        if ($cliExit -ne 0) { throw "ZIP CLI E2E failed with exit code $cliExit." }
        $snapshot = ($json -join [Environment]::NewLine) | ConvertFrom-Json
        if ($snapshot.Error -or $snapshot.TotalMemory -le 0 -or $snapshot.Servers.Port -notcontains $port) {
            throw 'ZIP CLI E2E did not report the loopback fixture.'
        }
    } finally {
        $listener.Stop()
    }

    $exeHash = $exeInfo.executable.sha256
    $zipHash = $zipInfo.archive.sha256
    $checksums = "$zipHash  $zipName`r`n$exeHash  $exeName`r`n"
    [IO.File]::WriteAllText((Join-Path $folder 'SHA256SUMS.txt'), $checksums, [Text.Encoding]::ASCII)
    $gitRoot = (Resolve-Path -LiteralPath $projectRoot).Path
    $sourceBase = & git -C $gitRoot rev-parse HEAD
    if ($LASTEXITCODE -ne 0) { throw 'Could not record the base Git commit.' }
    Write-Json (Join-Path $folder $functionalName) ([ordered]@{
        releaseVersion=$version; checkedAtUtc=[DateTime]::UtcNow.ToString('o'); sourceBaseCommit=$sourceBase
        artifacts=[ordered]@{standaloneSha256=$exeHash; zipSha256=$zipHash; zipBinaries=$zipInfo.binaries}
        runs=@($standaloneRun, $zipRun, [ordered]@{command='ZIP wtp.exe list --json --all'; exitCode=$cliExit; loopbackFixtureFound=$true})
    })
    $scanFiles = @(
        [ordered]@{name='WhatThePort.exe'; sha256=$exeHash; bytes=$exeInfo.executable.bytes}
        [ordered]@{name='WhatThePort-Windows-x64.zip'; sha256=$zipHash; bytes=$zipInfo.archive.bytes}
    )
    foreach ($binary in $zipInfo.binaries) {
        $scanFiles += [ordered]@{name=('zip/' + $binary.name); sha256=$binary.sha256; bytes=(Get-Item -LiteralPath (Join-Path $runtime $binary.name)).Length}
    }
    Write-Json (Join-Path $folder 'ANTIVIRUS-INPUT.json') ([ordered]@{releaseVersion=$version; status='NotScanned'; files=$scanFiles})
    Write-Output 'PASS candidate E2E: standalone GUI, ZIP GUI and ZIP CLI. Scan the standalone EXE, the ZIP and its three runtime binaries under e2e\zip-runtime.'
    return
}

if (-not $CandidateDirectory -or -not $AntivirusRecord) { throw 'Finalize requires CandidateDirectory and AntivirusRecord.' }
$folder = (Resolve-Path -LiteralPath $CandidateDirectory).Path
$scanPath = (Resolve-Path -LiteralPath $AntivirusRecord).Path
$exe = Join-Path $folder $exeName
$zip = Join-Path $folder $zipName
$functionalPath = Join-Path $folder $functionalName
$functional = Read-Json $functionalPath
if ($functional.releaseVersion -ne $version -or @($functional.runs).Count -ne 3 -or
    @($functional.runs | Where-Object { $_.exitCode -ne 0 }).Count -or
    $functional.artifacts.standaloneSha256 -ne (Sha256 $exe) -or $functional.artifacts.zipSha256 -ne (Sha256 $zip)) {
    throw 'Candidate files do not match their E2E evidence. Prepare and scan a new candidate.'
}
$scan = Read-Json $scanPath
$pairs = @(@{source=$scanPath; name=$scanName}, @{source=$functionalPath; name=$functionalName})
foreach ($pair in $pairs) {
    $target = Join-Path $downloads $pair.name
    if ((Test-Path -LiteralPath $target) -and (Sha256 $target) -ne (Sha256 $pair.source)) {
        throw "Release history already exists with different bytes: $($pair.name). Set a new version."
    }
}
$readmePath = Join-Path $projectRoot 'README.md'
$readme = [IO.File]::ReadAllText($readmePath)
$currentRelease = [regex]'(?m)^\*\*v\d+\.\d+\.\d+(?:\.\d+)?\*\*[^\r\n]*\(docs/downloads/FUNCTIONAL-TESTS-\d+\.\d+\.\d+(?:\.\d+)?\.json\)[^\r\n]*'
if ($currentRelease.Matches($readme).Count -ne 1) { throw 'Expected one current release summary in README.md.' }

& (Join-Path $PSScriptRoot 'prepare-site.ps1') -StandalonePath $exe -PackagePath $zip -AntivirusRecord $scanPath -AllowUnsigned:$AllowUnsigned
foreach ($pair in $pairs) {
    Copy-Item -LiteralPath $pair.source -Destination (Join-Path $downloads $pair.name) -Force
    $attachment = Join-Path $folder $pair.name
    if ($pair.source -ne $attachment) { Copy-Item -LiteralPath $pair.source -Destination $attachment -Force }
}
[IO.File]::WriteAllText($readmePath, $currentRelease.Replace($readme, "**v$version** · [파일별 검사 상태](docs/downloads/ANTIVIRUS-INFO.json) · [SHA-256 목록](docs/downloads/SHA256SUMS.txt) · [기능 테스트 기록](docs/downloads/$functionalName).", 1))
$publicBase = 'https://seo-gali.github.io/what-the-port-win/downloads/'
$notes = @(
    $releaseNotes.Value.Trim()
    ''
    "첨부 파일은 $exeName, $zipName, SHA256SUMS.txt입니다."
    ''
    "백신 검사 상태는 $($scan.status)입니다."
    "[파일별 백신 검사 기록](${publicBase}$scanName) · [기능 테스트 기록](${publicBase}$functionalName)"
)
$scanRows = foreach ($file in $scan.files) {
    $result = $file.virusTotal
    $observed = [DateTimeOffset]::MinValue
    if ($null -ne $result.detections -and $result.engines -gt 0 -and
        $result.detections -ge 0 -and $result.detections -le $result.engines -and
        [DateTimeOffset]::TryParse($result.observedAtUtc, [ref]$observed)) {
        $reportUrl = 'https://www.virustotal.com/gui/file/' + $file.sha256 + '/detection'
        "- $($file.name) · [$($result.detections)/$($result.engines)]($reportUrl) · $($observed.UtcDateTime.ToString('u'))"
    }
}
if ($scanRows) { $notes += @('', 'VirusTotal 관측 결과', '') + @($scanRows) }
[IO.File]::WriteAllLines((Join-Path $folder 'RELEASE-NOTES.md'), [string[]]$notes)
& node (Join-Path $PSScriptRoot 'test-site-e2e.mjs')
if ($LASTEXITCODE -ne 0) { throw 'Local Pages E2E failed. Inspect its evidence before pushing.' }
Write-Output "Release files prepared locally: $folder"
