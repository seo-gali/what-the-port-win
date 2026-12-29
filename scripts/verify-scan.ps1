param(
    [Parameter(Mandatory)]$Antivirus,
    [Parameter(Mandatory)]$ExeInfo,
    [Parameter(Mandatory)]$PackageInfo
)
$ErrorActionPreference = 'Stop'
$version = $ExeInfo.executable.version
foreach ($field in 'virusTotalAnalysisComplete','virusTotalAnalysisPerformed') {
    if ($null -ne $antivirus.$field -and $antivirus.$field -isnot [bool]) { throw "Expected a boolean for $field." }
}
if ($antivirus.releaseVersion -cne $version -or [string]::IsNullOrWhiteSpace($antivirus.status)) { throw 'Antivirus record version or status does not match the release.' }
$expected = @{
    'WhatThePort.exe' = $exeInfo.executable.sha256
    'WhatThePort-Windows-x64.zip' = $packageInfo.archive.sha256
}
foreach ($binary in $packageInfo.binaries) { $expected['zip/' + $binary.name] = $binary.sha256 }
if ($antivirus.status -eq 'NotScanned' -and ($antivirus.virusTotalAnalysisComplete -eq $true -or $antivirus.virusTotalAnalysisPerformed -eq $true)) {
    throw 'Unscanned record claims an analysis.'
}
foreach ($file in $antivirus.files) {
    if (-not $file.name -or -not $expected.ContainsKey($file.name) -or $file.sha256 -notmatch '^[0-9a-f]{64}$' -or $expected[$file.name] -ne $file.sha256) {
        Write-Error -ErrorId ScanFileMismatch -Message "Antivirus record does not match the final file: $($file.name)"
    }
    $expected.Remove($file.name)
    $result = $file.virusTotal
    if ($antivirus.status -eq 'NotScanned') {
        if ($null -ne $result -and ($result.status -ne 'NotScanned' -or $null -ne $result.detections -or $null -ne $result.engines)) {
            throw "Unscanned file carries analysis results: $($file.name)"
        }
        continue
    }
    if ($null -eq $result -or $result.status -eq 'NotScanned') {
        if ($antivirus.virusTotalAnalysisComplete -eq $true -or $null -ne $result.detections -or $null -ne $result.engines -or
            ($null -eq $result -and $antivirus.status -eq 'DetectionsReported')) {
            throw "Missing analysis for $($file.name)"
        }
        continue
    }
    if ($antivirus.virusTotalAnalysisPerformed -eq $false -or
        ($result.status -and $result.status -notin 'Completed','Analysed','Analyzed') -or
        ($result.engines -isnot [int] -and $result.engines -isnot [long]) -or
        ($result.detections -isnot [int] -and $result.detections -isnot [long]) -or
        $result.engines -le 0 -or $result.detections -lt 0 -or $result.detections -gt $result.engines) {
        Write-Error -ErrorId ScanInvalidCounts -Message "Invalid or failed analysis for $($file.name)"
    }
    $url = 'https://www.virustotal.com/gui/file/' + $file.sha256.ToLowerInvariant() + '/detection'
    $observed = [DateTimeOffset]::MinValue
    if ($result.reportURL -cne $url -or ![DateTimeOffset]::TryParse($result.observedAtUtc, [ref]$observed)) {
        Write-Error -ErrorId ScanInvalidSource -Message "Analysis URL or observation time does not match $($file.name)"
    }
    if ($null -ne $result.detectedVendors) {
        $vendors = @($result.detectedVendors | ForEach-Object { ([string]$_.vendor).Trim() })
        if ($vendors.Count -ne $result.detections -or $vendors -contains '' -or
            @($vendors | Sort-Object -Unique).Count -ne $vendors.Count) {
            Write-Error -ErrorId ScanInvalidVendors -Message "Detection count disagrees with vendor list for $($file.name)"
        }
    }
}
if ($expected.Count) { throw 'Antivirus record is missing release files.' }
