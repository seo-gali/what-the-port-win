# Exercise packaging in a fresh copy; never replace a running user's app.
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$artifactRoot = [IO.Path]::GetFullPath((Join-Path $projectRoot 'artifacts'))
$testRoot = [IO.Path]::GetFullPath((Join-Path $artifactRoot ('package-tests-' + [Guid]::NewGuid().ToString('N'))))
if (-not $testRoot.StartsWith($artifactRoot + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Unexpected test path.' }
New-Item -ItemType Directory -Path $testRoot -Force | Out-Null
foreach ($folder in @('src','scripts','assets','docs','tests')) { Copy-Item -LiteralPath (Join-Path $projectRoot $folder) -Destination $testRoot -Recurse -Force }
Copy-Item -LiteralPath (Join-Path $projectRoot 'LICENSE') -Destination $testRoot
Copy-Item -LiteralPath (Join-Path $projectRoot 'CHANGELOG.md') -Destination $testRoot
$passed = 0
function Check($name, $condition) {
    if (-not $condition) { throw ('FAIL ' + $name) }
    $script:passed++
    Write-Output ('PASS ' + $name)
}
function Reject($name, [scriptblock]$action, [string]$expectedId) {
    $rejected = $false
    try { & $action | Out-Null } catch {
        if ($expectedId -and ($_.FullyQualifiedErrorId -split ',')[0] -ne $expectedId) { throw }
        $rejected = $true
    }
    Check $name $rejected
}
function Hash($file) { (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash }
function Package { & (Join-Path $testRoot 'scripts\package.ps1') }
$zipPath = Join-Path $testRoot 'artifacts\WhatThePort-Windows-x64.zip'
$binaryPaths = @('WhatThePort.exe','WhatThePort.Core.dll','wtp.exe') | ForEach-Object { Join-Path $testRoot ('dist\' + $_) }
$completed = $false
try {
    $sitemapUpdater = Join-Path $testRoot 'scripts\update-sitemap.ps1'
    $sitemapPath = Join-Path $testRoot 'docs\sitemap.xml'
    & $sitemapUpdater
    $sitemap = [xml][IO.File]::ReadAllText($sitemapPath)
    Check 'sitemap includes canonical pages and excludes errors and ownership files' (@($sitemap.urlset.url).Count -eq 3 -and $sitemap.OuterXml -notmatch '404\.html|google[0-9a-f]+\.html')
    $extraPage = Join-Path $testRoot 'docs\seo-fixture.html'
    [IO.File]::WriteAllText($extraPage, '<html><head><link rel="canonical" href="https://seo-gali.github.io/what-the-port-win/seo-fixture.html"></head><body><main>Fixture page</main></body></html>')
    & $sitemapUpdater
    Check 'sitemap discovers new public HTML pages automatically' ([IO.File]::ReadAllText($sitemapPath).Contains('/seo-fixture.html</loc>'))
    [IO.File]::WriteAllText($extraPage, '<html><head><meta name="robots" content="noindex"></head><body><main>Excluded fixture</main></body></html>')
    & $sitemapUpdater
    Check 'sitemap excludes noindex pages automatically' (-not [IO.File]::ReadAllText($sitemapPath).Contains('seo-fixture.html'))
    $beforeInvalidCanonical = Hash $sitemapPath
    [IO.File]::WriteAllText($extraPage, '<html><head><link rel="canonical" href="https://example.com/"></head><body><main>Invalid fixture</main></body></html>')
    Reject 'sitemap rejects a canonical URL outside the published route' { & $sitemapUpdater }
    Check 'invalid canonical preserves the existing sitemap' ((Hash $sitemapPath) -eq $beforeInvalidCanonical)
    Remove-Item -LiteralPath $extraPage -Force
    Package
    $firstZip = Hash $zipPath
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $verify = Join-Path $testRoot 'scripts\verify-package.ps1'
    foreach ($case in @(
        @{id='PackageDocLink'; entry='README.md'; text='[Missing guide](docs/missing-guide.md)'},
        @{id='PackageDocLink'; entry='README.md'; text='[Missing section](docs/usage.md#missing-section)'},
        @{id='PackageDocVersion'; entry='docs/CHANGELOG.md'; text='## 0.0.0'},
        @{id='PackageDocVersion'; entry='docs/download-security.md'; text='# Security v0.0.0'}
    )) {
        $fixture = Join-Path $testRoot 'artifacts\changed-doc.zip'
        Copy-Item -LiteralPath $zipPath -Destination $fixture -Force
        $archive = [IO.Compression.ZipFile]::Open($fixture,[IO.Compression.ZipArchiveMode]::Update)
        try {
            $entry = @($archive.Entries | Where-Object { $_.FullName.Replace('\','/') -eq $case.entry })[0]
            $reader = [IO.StreamReader]::new($entry.Open())
            try { $original = $reader.ReadToEnd() } finally { $reader.Dispose() }
            $entry.Delete()
            $writer = [IO.StreamWriter]::new($archive.CreateEntry($case.entry).Open())
            try { $writer.WriteLine($case.text); $writer.Write($original) } finally { $writer.Dispose() }
        } finally { $archive.Dispose() }
        Reject ('invalid offline document ' + $case.entry + ' ' + $case.text) { & $verify -PackagePath $fixture } $case.id
    }
    $firstBinaries = @($binaryPaths | ForEach-Object { Hash $_ })
    Package
    Check '[REPEAT] repeat package preserves ZIP bytes' ((Hash $zipPath) -eq $firstZip)
    Check 'repeat package preserves app binaries' ((@($binaryPaths | ForEach-Object { Hash $_ }) -join ',') -eq ($firstBinaries -join ','))
    [IO.File]::AppendAllText((Join-Path $testRoot 'assets\portable-README.md'), "\r\nPackage documentation fixture.\r\n")
    Package
    Check 'documentation update changes ZIP' ((Hash $zipPath) -ne $firstZip)
    Check 'documentation update preserves app binaries' ((@($binaryPaths | ForEach-Object { Hash $_ }) -join ',') -eq ($firstBinaries -join ','))
    $beforeTamper = Hash $zipPath
    $stream = [IO.File]::Open($zipPath, [IO.FileMode]::Append)
    try { $stream.WriteByte(1) } finally { $stream.Dispose() }
    $tampered = Hash $zipPath
    Package
    Check 'changed cached ZIP is regenerated' ((Hash $zipPath) -ne $tampered)
    $marker = Join-Path $testRoot 'src\Core\PackageMarker.cs'
    [IO.File]::WriteAllText($marker, 'namespace WhatThePort { internal static class PackageMarker { public const string Value = "fixture"; } }')
    Package
    Check 'source update rebuilds Core DLL' ((Hash $binaryPaths[1]) -ne $firstBinaries[1])
    Reject 'wrong expected checksum is rejected' { & $verify -PackagePath $zipPath -ExpectedHash ('0' * 64) }
    Reject '[SIGN] unsigned package fails signature requirement' { & $verify -PackagePath $zipPath -RequireSignature }
    $publicZip = Join-Path $testRoot 'docs\downloads\WhatThePort-Windows-x64.zip'
    $beforePublic = Hash $publicZip
    Reject 'default site preparation rejects unsigned package' { & (Join-Path $testRoot 'scripts\prepare-site.ps1') }
    Check 'rejected preparation preserves published ZIP' ((Hash $publicZip) -eq $beforePublic)
    foreach ($pageName in @('index.html','guide.html')) {
        $page = Join-Path $testRoot ('docs\' + $pageName)
        $stale = [regex]::Replace([IO.File]::ReadAllText($page), '\bdownload="[^"]*"', 'download="stale-download.bin"')
        [IO.File]::WriteAllText($page, $stale, (New-Object Text.UTF8Encoding($false)))
    }
    $prepare = Join-Path $testRoot 'scripts\prepare-site.ps1'
    $publicAntivirus = Join-Path $testRoot 'docs\downloads\ANTIVIRUS-INFO.json'
    $beforeAntivirus = Hash $publicAntivirus
    $beforeExe = Hash (Join-Path $testRoot 'docs\downloads\WhatThePort.exe')
    $beforePage = Hash (Join-Path $testRoot 'docs\index.html')
    Reject 'existing scan record is rejected for newly built bytes' { & $prepare -AllowUnsigned }
    $candidate = Get-Content -LiteralPath (Join-Path $testRoot 'artifacts\single-file-verification.json') -Raw | ConvertFrom-Json
    $candidateZip = Get-Content -LiteralPath (Join-Path $testRoot 'artifacts\package-verification.json') -Raw | ConvertFrom-Json
    $scan = [ordered]@{releaseVersion=$candidate.executable.version;status='NotScanned';files=@(
        @{name='WhatThePort.exe';sha256=$candidate.executable.sha256},
        @{name='WhatThePort-Windows-x64.zip';sha256=$candidateZip.archive.sha256}
    ) + @($candidateZip.binaries | ForEach-Object { @{name='zip/'+$_.name;sha256=$_.sha256} })}
    $scanPath = Join-Path $testRoot 'artifacts\candidate-antivirus.json'
    $validScan = $scan | ConvertTo-Json -Depth 4
    $scan.files[-1].sha256 = '0' * 64
    [IO.File]::WriteAllText($scanPath, ($scan | ConvertTo-Json -Depth 4))
    Reject '[RECORD] scan record with wrong internal binary hash is rejected' { & $prepare -AllowUnsigned -AntivirusRecord $scanPath } 'ScanFileMismatch'
    Check 'rejected scan records preserve public files and page' ((Hash $publicZip) -eq $beforePublic -and (Hash (Join-Path $testRoot 'docs\downloads\WhatThePort.exe')) -eq $beforeExe -and (Hash $publicAntivirus) -eq $beforeAntivirus -and (Hash (Join-Path $testRoot 'docs\index.html')) -eq $beforePage)
    [IO.File]::WriteAllText($scanPath, $validScan)
    & $prepare -AllowUnsigned -AntivirusRecord $scanPath
    Check 'matching candidate record is published unchanged' ((Hash $publicAntivirus) -eq (Hash $scanPath))
    Check 'explicit test distribution publishes verified ZIP' ((Hash $publicZip) -eq (Hash $zipPath))
    Check 'test distribution publishes integrity report' (Test-Path -LiteralPath (Join-Path $testRoot 'docs\downloads\PACKAGE-INFO.json'))
    $singleVerify = Join-Path $testRoot 'scripts\verify-single-file.ps1'
    $singleExecutable = Join-Path $testRoot 'artifacts\single-file\WhatThePort.exe'
    $publicExecutable = Join-Path $testRoot 'docs\downloads\WhatThePort.exe'
    Check 'test distribution publishes standalone EXE' ((Hash $singleExecutable) -eq (Hash $publicExecutable))
    $singleInfo = [IO.File]::ReadAllText((Join-Path $testRoot 'docs\downloads\EXE-INFO.json')) | ConvertFrom-Json
    Check 'standalone report matches published bytes and unsigned status' ($singleInfo.executable.sha256 -eq (Hash $publicExecutable).ToLowerInvariant() -and $singleInfo.executable.bytes -eq (Get-Item -LiteralPath $publicExecutable).Length -and $singleInfo.executable.signature -eq 'NotSigned')
    $releaseVersion = $singleInfo.executable.version
    $exeDownloadName = "WhatThePort-v${releaseVersion}.exe"
    $zipDownloadName = "WhatThePort-v${releaseVersion}-Windows-x64.zip"
    $namesUpdated = $true
    $scanNoticesUpdated = $true
    foreach ($pageName in @('index.html','guide.html')) {
        $prepared = [IO.File]::ReadAllText((Join-Path $testRoot ('docs\' + $pageName)))
        $scanNoticesUpdated = $scanNoticesUpdated -and $prepared.Contains('<span data-antivirus-summary>') -and -not $prepared.Contains('3/71') -and -not $prepared.Contains('4/66')
        $namesUpdated = $namesUpdated -and $prepared.Contains('download="' + $exeDownloadName + '"') -and $prepared.Contains('download="' + $zipDownloadName + '"') -and -not $prepared.Contains('stale-download.bin')
    }
    Check 'preparation removes stale detection counts from both pages' $scanNoticesUpdated
    Check 'preparation refreshes stale saved filenames from actual release metadata' $namesUpdated
    $checksums = [IO.File]::ReadAllText((Join-Path $testRoot 'docs\downloads\SHA256SUMS.txt'))
    # Recorded engine decisions for each artifact, including the CLI inside the ZIP.
    $reported = $validScan | ConvertFrom-Json
    $reported.status = 'DetectionsReported'
    $reported | Add-Member NoteProperty virusTotalAnalysisComplete $true
    foreach ($entry in $reported.files) {
        $entry | Add-Member NoteProperty virusTotal ([pscustomobject]@{
            engines=66; detections=0; detectedVendors=@()
            observedAtUtc=[DateTime]::UtcNow.ToString('o')
            reportURL="https://www.virustotal.com/gui/file/$($entry.sha256)/detection"
        })
    }
    $reported.files[0].virusTotal.engines=70
    $reported.files[0].virusTotal.detections=2
    $reported.files[0].virusTotal.detectedVendors=@(@{vendor='Example A'},@{vendor='Example B'})
    $reported.files[1].virusTotal.detections=1
    $reported.files[1].virusTotal.detectedVendors=@(@{vendor='Example A'})
    $completedScan = $reported | ConvertTo-Json -Depth 8
    $cli = ($reported.files | Where-Object name -eq 'zip/wtp.exe').virusTotal
    $beforeRejectedScan = Hash $publicAntivirus
    $cli.engines = 0
    [IO.File]::WriteAllText($scanPath, ($reported | ConvertTo-Json -Depth 8))
    Reject '[SCAN] incomplete CLI analysis cannot be reported as zero detections' { & $prepare -AllowUnsigned -AntivirusRecord $scanPath } 'ScanInvalidCounts'
    $cli.engines = 66
    $cli.reportURL = $reported.files[0].virusTotal.reportURL
    [IO.File]::WriteAllText($scanPath, ($reported | ConvertTo-Json -Depth 8))
    Reject '[SCANURL] an unrelated analysis URL is rejected before publication' { & $prepare -AllowUnsigned -AntivirusRecord $scanPath } 'ScanInvalidSource'
    $cli.reportURL = "https://www.virustotal.com/gui/file/$(($reported.files | Where-Object name -eq 'zip/wtp.exe').sha256)/detection"
    $cli.detectedVendors = @(@{vendor='Example C'})
    [IO.File]::WriteAllText($scanPath, ($reported | ConvertTo-Json -Depth 8))
    Reject '[SCANVENDORS] zero detections cannot list a detecting vendor' { & $prepare -AllowUnsigned -AntivirusRecord $scanPath } 'ScanInvalidVendors'
    Check 'rejected analysis preserves the previous publication' ((Hash $publicAntivirus) -eq $beforeRejectedScan)
    [IO.File]::WriteAllText($scanPath, $completedScan)
    & $prepare -AllowUnsigned -AntivirusRecord $scanPath
    Check 'both pages display the new record detection counts' (
        [IO.File]::ReadAllText((Join-Path $testRoot 'docs\index.html')).Contains('VirusTotal EXE 2/70, ZIP 1/66') -and
        [IO.File]::ReadAllText((Join-Path $testRoot 'docs\guide.html')).Contains('VirusTotal EXE 2/70, ZIP 1/66')
    )
    Check 'checksums use release filenames without changing their bytes' ($checksums.Contains((Hash $publicExecutable).ToLowerInvariant() + '  ' + $exeDownloadName) -and $checksums.Contains((Hash $publicZip).ToLowerInvariant() + '  ' + $zipDownloadName))
    Reject 'standalone wrong checksum is rejected' { & $singleVerify -ExecutablePath $singleExecutable -ExpectedHash ('0' * 64) }
    Reject 'unsigned standalone fails signature requirement' { & $singleVerify -ExecutablePath $singleExecutable -RequireSignature }
    Reject 'separate Core DLL app cannot be published as standalone' { & $singleVerify -ExecutablePath $binaryPaths[0] }
    foreach ($entryName in @('../escape.txt','hidden/run.cmd','WHATTHEPORT.EXE')) {
        $invalidZip = Join-Path $testRoot 'artifacts\invalid.zip'
        Copy-Item -LiteralPath $zipPath -Destination $invalidZip -Force
        $archive = [IO.Compression.ZipFile]::Open($invalidZip,[IO.Compression.ZipArchiveMode]::Update)
        try {
            $entry = $archive.CreateEntry($entryName)
            $writer = New-Object IO.StreamWriter($entry.Open())
            try { $writer.Write('harmless fixture') } finally { $writer.Dispose() }
        } finally { $archive.Dispose() }
        Reject ('invalid package entry ' + $entryName) { & $verify -PackagePath $invalidZip }
    }
    foreach($resourceName in @('fonts/Geist-Regular.ttf','docs/images/list.png')){
        $changedZip=Join-Path $testRoot 'artifacts/changed-resource.zip'
        Copy-Item -LiteralPath $zipPath -Destination $changedZip -Force
        $archive=[IO.Compression.ZipFile]::Open($changedZip,[IO.Compression.ZipArchiveMode]::Update)
        try{
            $entry=@($archive.Entries|Where-Object {$_.FullName.Replace('\','/') -eq $resourceName})[0]
            $reader=$entry.Open();$memory=New-Object IO.MemoryStream
            try{$reader.CopyTo($memory);$bytes=$memory.ToArray()}finally{$reader.Dispose();$memory.Dispose()}
            $bytes[$bytes.Length-1]=$bytes[$bytes.Length-1] -bxor 1
            $entry.Delete();$entry=$archive.CreateEntry($resourceName);$writer=$entry.Open()
            try{$writer.Write($bytes,0,$bytes.Length)}finally{$writer.Dispose()}
        }finally{$archive.Dispose()}
        Reject ('changed package resource '+$resourceName) {& $verify -PackagePath $changedZip}
    }
    $beforeMismatchExe = Hash $publicExecutable
    $beforeMismatchZip = Hash $publicZip
    $beforeMismatchPage = Hash (Join-Path $testRoot 'docs\index.html')
    $versionFile = Join-Path $testRoot 'src\Core\AppVersion.cs'
    $versionSource = [IO.File]::ReadAllText($versionFile)
    $parsedVersion = [Version]$releaseVersion
    $nextVersion = '{0}.{1}.{2}' -f $parsedVersion.Major, $parsedVersion.Minor, ($parsedVersion.Build + 1)
    $versionSource = $versionSource.Replace('Current="' + $releaseVersion + '"', 'Current="' + $nextVersion + '"')
    [IO.File]::WriteAllText($versionFile, $versionSource, (New-Object Text.UTF8Encoding($false)))
    $versionRejected = $false
    try { & (Join-Path $testRoot 'scripts\prepare-site.ps1') -AllowUnsigned | Out-Null }
    catch { if ($_.Exception.Message -ne 'Standalone EXE and ZIP must have the same release version.') { throw }; $versionRejected = $true }
    Check 'mixed EXE and ZIP versions fail before publication' $versionRejected
    Check 'version mismatch preserves existing downloads and page' ((Hash $publicExecutable) -eq $beforeMismatchExe -and (Hash $publicZip) -eq $beforeMismatchZip -and (Hash (Join-Path $testRoot 'docs\index.html')) -eq $beforeMismatchPage)
    [IO.File]::WriteAllText((Join-Path $projectRoot 'artifacts\package-test-results.txt'), ($passed.ToString() + ' package checks passed'))
    Write-Output ($passed.ToString() + ' package checks passed')
    $completed = $true
} catch {
    Write-Output ('Fixture retained for diagnosis: ' + $testRoot)
    throw
} finally {
    if ($completed) {
        $resolved = (Resolve-Path -LiteralPath $testRoot).ProviderPath
        if ($resolved -ne $testRoot -or -not $resolved.StartsWith($artifactRoot + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Unexpected fixture cleanup path.' }
        $items = @(Get-Item -LiteralPath $resolved -Force) + @(Get-ChildItem -LiteralPath $resolved -Recurse -Force)
        if (@($items | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }).Count) { throw 'Fixture cleanup refuses reparse points.' }
        Remove-Item -LiteralPath $resolved -Recurse -Force
        Write-Output 'Temporary package fixture removed.'
    }
}
