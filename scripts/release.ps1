# Ships a UniPlaySong release from dev: pre-flight checks, merge origin/main, clean/build/test/package, fast-forward
# main, tag, push (origin + gitea), publish the GitHub release with the .pext, then toolbox-verify the live manifest
# entry. Run it only after the owner has approved the release's manifest entry (the /release-ups skill).
#
#   powershell -ExecutionPolicy Bypass -File scripts/release.ps1 -DryRun   # checks + build only, nothing leaves the PC
#   powershell -ExecutionPolicy Bypass -File scripts/release.ps1           # the real release
#
# Every check runs before anything is pushed. A failure after publishing does not roll back: deleting a live release
# is its own decision, so the script stops and says what is live.
param([switch]$DryRun)
$ErrorActionPreference = 'Continue'   # native tools write progress to stderr; exit codes are checked instead

# Tuning
$Remotes = @('origin', 'gitea')       # never 'archive': a frozen pre-1.3.4 repo pinned at 4362cda
$Repo = 'aHuddini/UniPlaySong'
$Toolbox = 'C:\Projects\UniPSound\Playnite-master\source\Tools\Playnite.Toolbox\bin\x86\Release\toolbox.exe'
$MaxNotesWords = 300                  # house rule for the GitHub release body
$VerifyAttempts = 3                   # the asset can take a few seconds to be served after upload
$VerifyWaitSeconds = 10

$root = Split-Path $PSScriptRoot -Parent
Set-Location $root

function Fail([string]$message) { Write-Host "STOP: $message" -ForegroundColor Red; exit 1 }
function Step([string]$message) { Write-Host "`n== $message" -ForegroundColor Cyan }
function Run([string]$exe, [string[]]$arguments) {
    & $exe @arguments
    if ($LASTEXITCODE -ne 0) { Fail "$exe $($arguments -join ' ') exited $LASTEXITCODE" }
}

# ---------------------------------------------------------------- pre-flight
Step 'Pre-flight'
$version = (Get-Content version.txt -Raw).Trim()
$today = Get-Date -Format 'yyyy-MM-dd'
$underscored = $version -replace '\.', '_'
$pext = Join-Path $root "pext\UniPlaySong-$underscored.pext"
$notes = Join-Path $root "docs\release_notes\v$version.md"

$branch = (git rev-parse --abbrev-ref HEAD).Trim()
if ($branch -ne 'dev') { Fail "on '$branch', not dev" }
if (git status --porcelain --untracked-files=no) { Fail 'uncommitted changes; commit them first' }

$extensionVersion = (Select-String -Path extension.yaml -Pattern '^Version:\s*(\S+)').Matches[0].Groups[1].Value
if ($extensionVersion -ne $version) { Fail "extension.yaml says $extensionVersion, version.txt says $version" }
if (-not (Select-String -Path src\AssemblyInfo.cs -SimpleMatch "AssemblyVersion(`"$version`")" -Quiet)) {
    Fail "AssemblyInfo.cs is not $version"
}

# Parsing catches an un-doubled apostrophe, which Playnite's add-on browser would otherwise hit after publishing
$parse = @'
import sys, yaml
p = yaml.safe_load(open(sys.argv[1], encoding='utf-8-sig'))['Packages'][0]
print(p['Version'], p['ReleaseDate'], p['PackageUrl'], len(p['Changelog']), sep='|')
'@
$top = python -c $parse Manifest/installer.yaml
if ($LASTEXITCODE -ne 0) { Fail 'Manifest/installer.yaml does not parse (an apostrophe not doubled?)' }
$manifestVersion, $manifestDate, $manifestUrl, $manifestItems = $top.Trim() -split '\|'
$expectedUrl = "https://github.com/$Repo/releases/download/$version/UniPlaySong-$underscored.pext"
if ($manifestVersion -ne $version) { Fail "top manifest entry is $manifestVersion, not $version" }
if ($manifestDate -ne $today) { Fail "manifest ReleaseDate is $manifestDate, not today ($today)" }
if ($manifestUrl -ne $expectedUrl) { Fail "manifest PackageUrl is $manifestUrl, expected $expectedUrl" }
if ([int]$manifestItems -lt 1) { Fail 'manifest entry has no changelog items' }

if (-not (Select-String -Path CHANGELOG.md -SimpleMatch "## [$version] - $today" -Quiet)) {
    Fail "CHANGELOG.md has no '## [$version] - $today' section"
}
if (-not (Select-String -Path README.md -SimpleMatch $version -Quiet)) { Fail "README.md does not mention $version" }

if (-not (Test-Path $notes)) { Fail "no release notes at $notes" }
$words = ((Get-Content $notes -Raw) -replace '\(https?://[^)]*\)', '' -split '\s+' | Where-Object { $_ -match '\w' }).Count   # markdown bullets and '##' aren't words
if ($words -gt $MaxNotesWords) { Fail "release notes are $words words; the limit is $MaxNotesWords" }

git rev-parse -q --verify "refs/tags/$version" | Out-Null
if ($LASTEXITCODE -eq 0) { Fail "tag $version already exists locally" }
Run git @('fetch', 'origin')
if (git ls-remote --tags origin "refs/tags/$version") { Fail "tag $version already exists on origin" }
gh release view $version --repo $Repo 2>$null | Out-Null
if ($LASTEXITCODE -eq 0) { Fail "a GitHub release $version already exists" }
if (-not (Test-Path $Toolbox)) { Fail "toolbox not found at $Toolbox" }
Write-Host "OK: $version, $manifestItems manifest items, notes $words words"

# ---------------------------------------------------------------- merge main back in (real run only)
if (-not $DryRun) {
    Step 'Merge origin/main into dev'
    git merge origin/main --no-edit
    if ($LASTEXITCODE -ne 0) {
        $conflicts = @(git diff --name-only --diff-filter=U)
        # main's manifest lags dev's (the entry only reaches main at release), so dev's copy always wins
        if ($conflicts.Count -eq 1 -and $conflicts[0] -eq 'Manifest/installer.yaml') {
            Run git @('checkout', '--ours', '--', 'Manifest/installer.yaml')
            Run git @('add', 'Manifest/installer.yaml')
            Run git @('commit', '--no-edit')
        } else {
            git merge --abort
            Fail "merge conflicts beyond the manifest: $($conflicts -join ', ')"
        }
    }
}

# ---------------------------------------------------------------- build
Step 'Clean, build, test, package'
Run dotnet @('clean', '-c', 'Release', '-v', 'q')
Run dotnet @('build', '-c', 'Release', '-v', 'q')
Run dotnet @('test', 'tests/UniPlaySong.Tests.csproj', '-c', 'Release')
Run powershell @('-ExecutionPolicy', 'Bypass', '-File', 'scripts/package_extension.ps1')
if (-not (Test-Path $pext)) { Fail "package not found at $pext" }

if ($DryRun) {
    Write-Host "`nDRY RUN passed. Nothing was merged, pushed, tagged or published. Package: $pext" -ForegroundColor Green
    exit 0
}

# ---------------------------------------------------------------- ship
Step 'Fast-forward main, tag, push'
Run git @('fetch', '.', 'dev:main')                     # fast-forward only: refuses if main has diverged
Run git @('tag', '-a', $version, '-m', "UniPlaySong v$version")
foreach ($remote in $Remotes) {
    Run git @('push', $remote, 'dev', 'main', "refs/tags/$version")
}

Step 'Publish GitHub release'
Run gh @('release', 'create', $version, $pext, '--repo', $Repo, '--title', "UniPlaySong v$version",
         '--notes-file', $notes, '--target', 'main', '--latest')

# ---------------------------------------------------------------- verify
Step 'Toolbox verify (header + this entry only; verify fetches every PackageUrl it sees)'
$lines = Get-Content Manifest/installer.yaml -Encoding UTF8
$entryStarts = @(for ($i = 0; $i -lt $lines.Count; $i++) { if ($lines[$i] -match '^  - Version:') { $i } })
$trimmed = if ($entryStarts.Count -gt 1) { $lines[0..($entryStarts[1] - 1)] } else { $lines }
$verifyDir = Join-Path $env:TEMP 'ups-release-verify'
New-Item -ItemType Directory -Force -Path $verifyDir | Out-Null
$verifyFile = Join-Path $verifyDir 'installer.yaml'
$trimmed | Set-Content $verifyFile -Encoding UTF8

for ($attempt = 1; $attempt -le $VerifyAttempts; $attempt++) {
    & $Toolbox verify Installer $verifyFile
    if ($LASTEXITCODE -eq 0) {
        Write-Host "`nRELEASED $version and verified: https://github.com/$Repo/releases/tag/$version" -ForegroundColor Green
        exit 0
    }
    if ($attempt -lt $VerifyAttempts) { Start-Sleep -Seconds $VerifyWaitSeconds }
}
Fail "release $version is LIVE but toolbox verify failed $VerifyAttempts times; check the asset and manifest by hand"
