# WorkBridge GitHub Release 검증 및 업로드 도우미.
#
# 사용법:
#   .\tools\Publish-GitHubRelease.ps1 -Repo "owner/WorkBridge" -DryRun
#   .\tools\Publish-GitHubRelease.ps1 -Repo "owner/WorkBridge"
#   .\tools\Publish-GitHubRelease.ps1 -Repo "owner/WorkBridge" -Notes "버그 수정 및 성능 개선"
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$Repo,
    [string]$Tag,
    [string]$Title,
    [string]$Notes = "WorkBridge release",
    [switch]$Draft,
    [switch]$DryRun
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

if ($Repo -notmatch '^[A-Za-z0-9_.-]{1,100}/[A-Za-z0-9_.-]{1,100}$') {
    throw "GitHub 저장소 형식은 owner/repo 여야 합니다: $Repo"
}

$root = Split-Path -Parent $PSScriptRoot
$dist = Join-Path $root 'dist'
$app = Join-Path $dist 'WorkBridge.exe'
$setup = Join-Path $dist 'WorkBridge_Setup.exe'
$sums = Join-Path $dist 'SHA256SUMS.txt'
$manifestPath = Join-Path $dist 'WorkBridge.build.json'

foreach ($p in @($app, $setup, $sums, $manifestPath)) {
    if (-not (Test-Path -LiteralPath $p -PathType Leaf)) {
        throw "필수 배포 파일이 없습니다. 먼저 빌드_setup.ps1을 실행하세요: $p"
    }
}

$manifest = Get-Content -LiteralPath $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
if ($manifest.ContainsPreset) {
    throw "개인 Tailscale 키/알림 설정(preset.txt)이 포함된 빌드는 공개 릴리즈로 업로드할 수 없습니다. 기본 빌드_setup.ps1로 다시 빌드하세요."
}

$rawVersion = (Get-Item -LiteralPath $app).VersionInfo.FileVersion
$parts = $rawVersion.Split('.')
$shortVersion = if ($parts.Length -ge 3 -and $parts[$parts.Length - 1] -eq '0') { ($parts[0..2] -join '.') } else { $rawVersion }
if (-not $Tag) { $Tag = "v$shortVersion" }
if ($Tag -notmatch '^v?[0-9]+\.[0-9]+(\.[0-9]+){0,2}$') {
    throw "자동 업데이트 대상 릴리즈 태그는 숫자 시맨틱 버전(예: v1.10.0)이어야 합니다: $Tag"
}
if (-not $Title) { $Title = "WorkBridge $Tag" }

$actualHash = (Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash.ToLowerInvariant()
$manifestEntry = @($manifest.Outputs | Where-Object { $_.Name -eq 'WorkBridge_Setup.exe' })
if ($manifestEntry.Count -ne 1 -or $manifestEntry[0].SHA256.ToLowerInvariant() -ne $actualHash) {
    throw "WorkBridge_Setup.exe 해시가 WorkBridge.build.json과 일치하지 않습니다."
}

$sumLine = @(Get-Content -LiteralPath $sums -Encoding UTF8 | Where-Object { $_ -match '^([0-9a-fA-F]{64})\s+\*?WorkBridge_Setup\.exe$' })
if ($sumLine.Count -ne 1 -or ($sumLine[0] -split '\s+')[0].ToLowerInvariant() -ne $actualHash) {
    throw "WorkBridge_Setup.exe 해시가 SHA256SUMS.txt와 일치하지 않습니다."
}

Write-Host "릴리즈 검증 완료:"
Write-Host "  저장소   : $Repo"
Write-Host "  태그     : $Tag"
Write-Host "  설치파일 : $setup ($actualHash)"
Write-Host "  체크섬   : $sums"
Write-Host "  매니페스트: $manifestPath"

$ghArgs = @(
    'release', 'create', $Tag,
    $setup, $sums, $manifestPath,
    '--repo', $Repo,
    '--title', $Title,
    '--notes', $Notes
)
if ($Draft) { $ghArgs += '--draft' }

if ($DryRun) {
    Write-Host "[DryRun] 실행 예정 명령: gh $($ghArgs -join ' ')"
    return
}

$gh = Get-Command gh -ErrorAction SilentlyContinue
if (-not $gh) {
    throw "GitHub CLI(gh)를 찾을 수 없습니다. https://cli.github.com/ 설치 후 'gh auth login'을 실행하거나, 위 세 파일(WorkBridge_Setup.exe, SHA256SUMS.txt, WorkBridge.build.json)을 GitHub Releases에 직접 업로드하세요."
}

& $gh.Source @ghArgs
if ($LASTEXITCODE -ne 0) { throw "GitHub Release 업로드 실패 (종료 코드 $LASTEXITCODE)" }
Write-Host "GitHub Release 업로드 완료: https://github.com/$Repo/releases/tag/$Tag"
