<#
.SYNOPSIS
  Build, self-test and publish a release of Transmopal.

.DESCRIPTION
  1. checks the page scripts (node --check of every <script> block)
  2. builds the CAD kernel if a kernel script changed (kernel\build_kernel.ps1, with parity test)
  3. publishes the app (self-contained, single file) with the given version
  4. SELF-TEST, in a throw-away data folder (never the user's own data):
       - health check: data migration, page load in WebView2, kernel answers
       - full agent run (MTD_AGENT=1): all mechanisms, every STEP export, re-import check
     Any failure stops here: nothing is tagged or published.
  5. builds the installer (Inno Setup) and SHA256SUMS.txt
  6. tags vX.Y.Z, pushes, and creates the GitHub release as the latest STABLE release
     (the app's auto-update only ever installs these). -Prerelease publishes a pre-release
     instead, which the auto-update ignores.

.EXAMPLE
  .\scripts\release.ps1 -Version 1.0.1 -Notes "Fixes the bevel back face."
  .\scripts\release.ps1 -Version 1.0.1 -NoPublish        # build + test only
#>
param(
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
    [string]$Notes = '',
    [switch]$NoPublish,
    [switch]$Prerelease,
    [switch]$SkipAgent,        # only with -NoPublish: quick local build
    [switch]$AllowDirty
)
$ErrorActionPreference = 'Continue'   # native tools print to stderr; every step checks its exit code
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root; [Environment]::CurrentDirectory = $root   # native tools use the process directory
function Fail($m) { Write-Host "RELEASE STOPPED: $m" -ForegroundColor Red; exit 1 }
function Step($m) { Write-Host "`n== $m" -ForegroundColor Cyan }
if ($SkipAgent -and -not $NoPublish) { Fail '-SkipAgent is only allowed with -NoPublish (a published release must pass the full self-test)' }

# ---- tools
$env:Path = [Environment]::GetEnvironmentVariable('Path', 'User') + ';' + [Environment]::GetEnvironmentVariable('Path', 'Machine') + ';' + $env:Path
$dotnet = @("$env:USERPROFILE\.dotnet\dotnet.exe", (Get-Command dotnet -ErrorAction SilentlyContinue).Source) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
$node = @((Get-Command node -ErrorAction SilentlyContinue).Source, "$root\..\mtd-patch\node-v20.18.1-win-x64\node.exe") | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if (-not $dotnet) { Fail '.NET 8 SDK not found' }
if (-not $iscc) { Fail 'Inno Setup 6 (ISCC.exe) not found: winget install JRSoftware.InnoSetup' }
if (-not $NoPublish -and -not (Get-Command gh -ErrorAction SilentlyContinue)) { Fail 'GitHub CLI not found: winget install GitHub.cli' }

$tag = "v$Version"
if (-not $NoPublish) {
    if (-not $AllowDirty -and (git status --porcelain)) { Fail 'uncommitted changes; commit first' }
    if (git tag -l $tag) { Fail "tag $tag already exists" }
}

$build = Join-Path $root 'build'
$stage = Join-Path $build 'stage'
$out = Join-Path $build 'installer'
$testData = Join-Path $build 'testdata'
Remove-Item -Recurse -Force $stage, $out, $testData -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $stage, $out, $testData | Out-Null

# ---- 1. page scripts
Step 'page scripts'
if ($node) {
    & $node page\check_blocks.js page\app.html
    if ($LASTEXITCODE -ne 0) { Fail 'a <script> block in page\app.html has a syntax error' }
} else { Write-Host 'node not found: page script check skipped' -ForegroundColor Yellow }

# ---- 2. kernel
Step 'CAD kernel'
& "$root\kernel\build_kernel.ps1"
$kcode = $LASTEXITCODE
Set-Location $root; [Environment]::CurrentDirectory = $root   # native tools use the process directory
if ($kcode -ne 0) { Fail 'kernel build or parity test failed' }

# ---- 2b. legal: third-party notices match what the kernel bundles, EULA has a version
Step 'license files'
$py = if ($env:MTD_PY) { $env:MTD_PY } else { Join-Path $env:USERPROFILE '.abacusai-bot\shell-python\Scripts\python.exe' }
if (Test-Path $py) {
    & $py scripts\gen_notices.py --check
    if ($LASTEXITCODE -ne 0) { Fail 'THIRD-PARTY-NOTICES.txt is out of date or misses a bundled package: run python scripts\gen_notices.py, review, commit' }
} else {
    # No CadQuery Python on this PC. The notices can only change with the bundled kernel or the license
    # inputs, so accept them if none of those changed since the last release.
    $last = git describe --tags --abbrev=0
    git diff --quiet $last -- kernel/*.py kernel/mtd-kernel.spec legal/third-party
    $changed = ($LASTEXITCODE -ne 0)
    # The notices file and its generator may differ from the last release only by the product name.
    foreach ($f in 'scripts/gen_notices.py', 'THIRD-PARTY-NOTICES.txt') {
        $tmp = Join-Path $env:TEMP ('mtd-old-' + [IO.Path]::GetFileName($f))
        cmd /c "git show ${last}:$f > `"$tmp`""
        $old = [IO.File]::ReadAllText($tmp, [Text.Encoding]::UTF8).Replace("`r`n", "`n")
        $old = $old.Replace('Mechanical Transmission Designer', 'Transmopal').Replace('MECHANICAL TRANSMISSION DESIGNER', 'TRANSMOPAL').Replace('MechanicalTransmissionDesigner', 'Transmopal').Replace('shvmsalunkhe/mechanical-transmission-designer', 'shvmsalunkhe/transmopal')
        $new = [IO.File]::ReadAllText((Join-Path $root $f), [Text.Encoding]::UTF8).Replace("`r`n", "`n")
        if ($old.TrimEnd() -ne $new.TrimEnd()) { $changed = $true }
        Remove-Item $tmp -ErrorAction SilentlyContinue
    }
    if ($changed) { Fail "kernel or license files changed since $last (beyond the product name); set MTD_PY to a Python with cadquery to rebuild and check them" }
    Write-Host "CadQuery Python not found: kernel and notices unchanged since $last, reusing them" -ForegroundColor Yellow
}
$eulaVersion = (Select-String -Path legal\EULA.txt -Pattern '^EULA version:\s*(\d+)' | Select-Object -First 1).Matches[0].Groups[1].Value
if (-not $eulaVersion) { Fail 'legal\EULA.txt has no "EULA version: N" line' }
Write-Host "EULA version $eulaVersion"

# ---- 3. app
Step "app $Version"
& $dotnet publish app\HtmlAppHost.csproj -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -p:GenerateDocumentationFile=false -p:Version=$Version -o $stage
if ($LASTEXITCODE -ne 0) { Fail 'dotnet publish failed' }
Get-ChildItem $stage -Exclude 'Transmopal.exe' | Remove-Item -Recurse -Force
Copy-Item -Recurse "$root\kernel\out\mtd-kernel" "$stage\kernel"
Remove-Item "$stage\kernel\kernel-src.sha256" -ErrorAction SilentlyContinue
$exe = Join-Path $stage 'Transmopal.exe'

# ---- 4. self-test (isolated data folder)
function Run-App([string]$arguments, [hashtable]$envs, [int]$minutes) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo $exe
    if ($arguments) { $psi.Arguments = $arguments }
    $psi.UseShellExecute = $false
    $psi.EnvironmentVariables['MTD_DATA_DIR'] = $testData
    $psi.EnvironmentVariables['MTD_NO_UPDATE'] = '1'
    foreach ($k in $envs.Keys) { $psi.EnvironmentVariables[$k] = $envs[$k] }
    $p = [System.Diagnostics.Process]::Start($psi)
    if (-not $p.WaitForExit($minutes * 60000)) { $p.Kill(); return -1 }
    return $p.ExitCode
}
Step 'self-test: health check'
$code = Run-App '--health-check' @{} 5
Get-Content "$testData\health.txt" -ErrorAction SilentlyContinue
if ($code -ne 0) { Fail "health check failed (exit $code)" }

if (-not $SkipAgent) {
    Step 'self-test: agent (all mechanisms, every export; takes 10-30 min)'
    $code = Run-App '' @{ MTD_AGENT = '1' } 60
    $report = "$testData\agent-report.txt"
    if (-not (Test-Path $report)) { Fail "agent wrote no report (exit $code)" }
    $result = Select-String -Path $report -Pattern '^RESULT: (\d+) passed, (\d+) failed' | Select-Object -Last 1
    Select-String -Path $report -Pattern '^\[FAIL\]' | ForEach-Object { Write-Host $_.Line -ForegroundColor Red }
    if (-not $result) { Fail 'agent report has no RESULT line' }
    Write-Host $result.Line
    if ([int]$result.Matches[0].Groups[2].Value -ne 0) { Fail "self-test failed: $($result.Line) (see $report)" }
    Copy-Item $report "$out\agent-report-$Version.txt"
}

# ---- 5. installer + checksums
Step 'installer'
& $iscc /Q "/DAppVersion=$Version" "/DEulaVersion=$eulaVersion" "/DStage=$stage" "/DOut=$out" installer\Transmopal.iss
if ($LASTEXITCODE -ne 0) { Fail 'Inno Setup failed' }
$setup = Get-Item "$out\Transmopal-Setup.exe"
$hash = (Get-FileHash $setup.FullName -Algorithm SHA256).Hash.ToLower()
[IO.File]::WriteAllText("$out\SHA256SUMS.txt", "$hash  $($setup.Name)`n")
Write-Host ("{0} {1:N0} MB  sha256 {2}" -f $setup.Name, ($setup.Length / 1MB), $hash)

if ($NoPublish) { Write-Host "`nBuilt and tested; not published. Output: $out" -ForegroundColor Green; exit 0 }

# ---- 6. tag + GitHub release
Step "publish $tag"
function Retry([scriptblock]$cmd, [string]$what) {
    for ($i = 1; $i -le 5; $i++) {
        & $cmd
        if ($LASTEXITCODE -eq 0) { return }
        Write-Host "$what failed (try $i of 5), retrying..." -ForegroundColor Yellow
        Start-Sleep (10 * $i)
    }
    Fail "$what failed; rerun the script's publish steps by hand (see docs/RELEASING.md)"
}
git tag -a $tag -m "Transmopal $Version"
Retry { git push origin HEAD } 'git push'
Retry { git push origin $tag } 'tag push'
$notesFile = Join-Path $build 'notes.md'
$body = if ($Notes) { $Notes } else { "Transmopal $Version" }
$body += "`n`n**Download:** https://github.com/shvmsalunkhe/transmopal/releases/latest/download/Transmopal-Setup.exe (always the newest version)`n`nSelf-test: $(if ($result) { $result.Line } else { 'health check passed' })"
[IO.File]::WriteAllText($notesFile, $body)
$flags = if ($Prerelease) { @('--prerelease') } else { @('--latest') }
# Draft first, upload with retries, check the uploaded digest, and only then make it public:
# the app never sees a release whose installer is missing or incomplete.
Retry { gh release create $tag --draft --verify-tag --title "Transmopal $Version" --notes-file $notesFile } 'create draft release'
Retry { gh release upload $tag $setup.FullName "$out\SHA256SUMS.txt" --clobber } 'upload'
$remote = (gh release view $tag --json assets | ConvertFrom-Json).assets | Where-Object name -eq $setup.Name
if ($remote.digest -ne "sha256:$hash") { Fail "uploaded installer digest $($remote.digest) does not match $hash (release left as draft)" }
$stableFlag = if ($Prerelease) { '--prerelease' } else { '--latest' }
Retry { gh release edit $tag '--draft=false' $stableFlag } 'publish release'
Write-Host "`nReleased $tag" -ForegroundColor Green
