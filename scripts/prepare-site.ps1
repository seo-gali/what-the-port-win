param([switch]$AllowUnsigned, [string]$AntivirusRecord, [string]$StandalonePath, [string]$PackagePath)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
& (Join-Path $PSScriptRoot 'verify-resources.ps1') -RootDirectory $projectRoot
$siteRoot = Join-Path $projectRoot 'docs'
$package = if ($PackagePath) { $PackagePath } else { Join-Path $projectRoot 'artifacts\WhatThePort-Windows-x64.zip' }
if (-not (Test-Path -LiteralPath $package)) { throw 'Run scripts/package.ps1 before preparing the download site.' }
# Validate before changing any public site files.
$report = Join-Path $projectRoot 'artifacts\package-verification.json'
& (Join-Path $PSScriptRoot 'verify-package.ps1') -PackagePath $package -ReportPath $report -RequireSignature:(-not $AllowUnsigned)
$standalone = $StandalonePath
if (-not $standalone) {
    & (Join-Path $PSScriptRoot 'build-single-file.ps1')
    $standalone = Join-Path $projectRoot 'artifacts\single-file\WhatThePort.exe'
}
$standaloneReport = Join-Path $projectRoot 'artifacts\single-file-verification.json'
$signatureArg = @()
if (-not $AllowUnsigned) { $signatureArg = @('-RequireSignature') }
# Reflection-only assembly metadata stays loaded for the lifetime of a PowerShell process.
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'verify-single-file.ps1') -ExecutablePath $standalone -ReportPath $standaloneReport @signatureArg
if ($LASTEXITCODE -ne 0) { throw 'Standalone EXE verification failed.' }
$exeInfo = [IO.File]::ReadAllText($standaloneReport) | ConvertFrom-Json
$packageInfo = [IO.File]::ReadAllText($report) | ConvertFrom-Json
$version = [string]$exeInfo.executable.version
if ($version -notmatch '^\d+\.\d+\.\d+(?:\.\d+)?$' -or @($packageInfo.binaries | Where-Object { $_.version -ne $version }).Count) { throw 'Standalone EXE and ZIP must have the same release version.' }
$publicRecord = Join-Path $siteRoot 'downloads\ANTIVIRUS-INFO.json'
if (-not $AntivirusRecord) { $AntivirusRecord = $publicRecord }
if (-not (Test-Path -LiteralPath $AntivirusRecord -PathType Leaf)) { throw 'Provide an antivirus record for the final build with -AntivirusRecord.' }
$antivirusJson = [IO.File]::ReadAllText((Get-Item -LiteralPath $AntivirusRecord).FullName)
$antivirus = $antivirusJson | ConvertFrom-Json
if ($antivirus.releaseVersion -cne $version -or [string]::IsNullOrWhiteSpace($antivirus.status)) { throw 'Antivirus record version or status does not match the release.' }
$expected = @{
    'WhatThePort.exe' = $exeInfo.executable.sha256
    'WhatThePort-Windows-x64.zip' = $packageInfo.archive.sha256
}
foreach ($binary in $packageInfo.binaries) { $expected['zip/' + $binary.name] = $binary.sha256 }
foreach ($file in $antivirus.files) {
    if (-not $file.name -or -not $expected.ContainsKey($file.name) -or $file.sha256 -notmatch '^[0-9a-f]{64}$' -or $expected[$file.name] -ne $file.sha256) {
        throw "Antivirus record does not match the final file: $($file.name)"
    }
    $expected.Remove($file.name)
}
if ($expected.Count) { throw 'Antivirus record is missing release files.' }
& (Join-Path $PSScriptRoot 'update-sitemap.ps1')
$exeDownloadName = "WhatThePort-v${version}.exe"
$zipDownloadName = "WhatThePort-v${version}-Windows-x64.zip"
foreach ($folder in @('assets\images','assets\fonts','downloads')) { New-Item -ItemType Directory -Force -Path (Join-Path $siteRoot $folder) | Out-Null }
Copy-Item -Path (Join-Path $projectRoot 'docs\images\*.png') -Destination (Join-Path $siteRoot 'assets\images') -Force
foreach ($font in @('Geist-Regular.ttf','Geist-Medium.ttf','OFL.txt')) { Copy-Item -LiteralPath (Join-Path $projectRoot ('assets\fonts\' + $font)) -Destination (Join-Path $siteRoot 'assets\fonts') -Force }
Copy-Item -LiteralPath (Join-Path $projectRoot 'LICENSE') -Destination (Join-Path $siteRoot 'LICENSE.txt') -Force
Copy-Item -LiteralPath $package -Destination (Join-Path $siteRoot 'downloads\WhatThePort-Windows-x64.zip') -Force
Copy-Item -LiteralPath $report -Destination (Join-Path $siteRoot 'downloads\PACKAGE-INFO.json') -Force
Copy-Item -LiteralPath $standalone -Destination (Join-Path $siteRoot 'downloads\WhatThePort.exe') -Force
Copy-Item -LiteralPath $standaloneReport -Destination (Join-Path $siteRoot 'downloads\EXE-INFO.json') -Force
[IO.File]::WriteAllText($publicRecord, $antivirusJson, (New-Object Text.UTF8Encoding($false)))
$exeHash = (Get-FileHash -LiteralPath $standalone -Algorithm SHA256).Hash.ToLowerInvariant()
$hash = (Get-FileHash -LiteralPath $package -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText((Join-Path $siteRoot 'downloads\SHA256SUMS.txt'), ($hash + '  ' + $zipDownloadName + [Environment]::NewLine + $exeHash + '  ' + $exeDownloadName + [Environment]::NewLine), [Text.Encoding]::ASCII)
$index = Join-Path $siteRoot 'index.html'
$html = [IO.File]::ReadAllText($index)
$size = ((Get-Item -LiteralPath $package).Length / 1MB).ToString('0.0', [Globalization.CultureInfo]::InvariantCulture) + ' MB'
$html = [regex]::Replace($html, '<span data-package-size>.*?</span>', ('<span data-package-size>' + $size + '</span>'))
$exeSize = ((Get-Item -LiteralPath $standalone).Length / 1KB).ToString('0', [Globalization.CultureInfo]::InvariantCulture) + ' KB'
$html = [regex]::Replace($html, '<span data-exe-size>.*?</span>', ('<span data-exe-size>' + $exeSize + '</span>'))
$summary = '파일별 백신 검사 결과를 확인하세요.'
if ($antivirus.status -eq 'NotScanned') {
    $summary = '백신 검사 전입니다.'
} else {
    $exeScan = ($antivirus.files | Where-Object name -eq 'WhatThePort.exe').virusTotal
    $zipScan = ($antivirus.files | Where-Object name -eq 'WhatThePort-Windows-x64.zip').virusTotal
    $counts = @($exeScan.detections, $exeScan.engines, $zipScan.detections, $zipScan.engines)
    $invalidCounts = @($counts | Where-Object { $_ -isnot [int] -and $_ -isnot [long] })
    if (-not $invalidCounts.Count -and $exeScan.engines -gt 0 -and $zipScan.engines -gt 0 -and
        $exeScan.detections -ge 0 -and $exeScan.detections -le $exeScan.engines -and
        $zipScan.detections -ge 0 -and $zipScan.detections -le $zipScan.engines) {
        $summary = "VirusTotal EXE $($exeScan.detections)/$($exeScan.engines), ZIP $($zipScan.detections)/$($zipScan.engines) 탐지."
    }
}
$buildSummary = if ($exeInfo.executable.signature -eq 'NotSigned') { '미서명 시험 빌드' } else { '코드 서명 확인' }
foreach ($pageName in @('index.html','guide.html')) {
    $pagePath = Join-Path $siteRoot $pageName
    $pageHtml = if ($pageName -eq 'index.html') { $html } else { [IO.File]::ReadAllText($pagePath) }
    $pageHtml = [regex]::Replace($pageHtml, '(href="downloads/WhatThePort\.exe"\s+download)(?:="[^"]*")?', ('$1="' + $exeDownloadName + '"'))
    $pageHtml = [regex]::Replace($pageHtml, '(href="downloads/WhatThePort-Windows-x64\.zip"\s+download)(?:="[^"]*")?', ('$1="' + $zipDownloadName + '"'))
    $pageHtml = [regex]::Replace($pageHtml, '<span data-release-version>[^<]*</span>', "<span data-release-version>v$version</span>")
    $pageHtml = [regex]::Replace($pageHtml, '<span data-antivirus-summary>[^<]*</span>', "<span data-antivirus-summary>$summary</span>")
    $pageHtml = [regex]::Replace($pageHtml, '<p class="build-note" data-build-summary>[^<]*</p>', "<p class=""build-note"" data-build-summary>$buildSummary</p>")
    [IO.File]::WriteAllText($pagePath, $pageHtml, (New-Object Text.UTF8Encoding($false)))
}
if ($AllowUnsigned) { Write-Warning 'Unsigned test distribution: Chrome reputation warnings may remain. This does not disable browser protection.' }
Write-Output "Prepared static site: $siteRoot"
Write-Output "Optional ZIP: $size; SHA-256 $hash"
Write-Output "Standalone EXE: $exeSize; SHA-256 $exeHash"

& (Join-Path $PSScriptRoot 'prepare-web-resources.ps1')
