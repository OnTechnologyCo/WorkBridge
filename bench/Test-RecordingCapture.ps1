$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$work = Join-Path $root ('artifacts\recording-capture-test-' + [guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($work)

# Test-Control의 SendInput/Desktops/DesktopDup 대역을 사용해 운영 화면·입력을 건드리지 않는다.
$native = Join-Path $root 'artifacts\control-test\Native.cs'
if (-not (Test-Path -LiteralPath $native)) { & (Join-Path $PSScriptRoot 'Test-Control.ps1') }

$exe = Join-Path $work 'RecordingCaptureTest.exe'
$src = Get-ChildItem (Join-Path $root 'src') -Filter *.cs |
    Where-Object { $_.Name -notin @('Native.cs', 'DesktopDup.cs', 'Desktops.cs') } |
    ForEach-Object FullName

$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /unsafe /target:exe /platform:x64 /langversion:5 "/out:$exe" /main:WorkBridge.RecordingCaptureTest `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    /r:System.ServiceProcess.dll /r:System.Security.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll `
    $native (Join-Path $PSScriptRoot 'ControlTest.cs') (Join-Path $PSScriptRoot 'RecordingCaptureTest.cs') $src
if ($LASTEXITCODE -ne 0) { throw 'RecordingCaptureTest compilation failed' }

$ffmpeg = Get-ChildItem (Join-Path $root 'artifacts\video-deps') -Recurse -Filter ffmpeg.exe -ErrorAction SilentlyContinue |
    Select-Object -First 1 -ExpandProperty FullName

if ($ffmpeg) {
    & $exe $work $ffmpeg
} else {
    & $exe $work
}
if ($LASTEXITCODE -ne 0) { throw 'RecordingCaptureTest failed' }

# 웹 뷰어 UI / 스크립트 검사
$html = Get-Content -LiteralPath (Join-Path $root 'web\viewer.html') -Raw -Encoding UTF8
$js   = Get-Content -LiteralPath (Join-Path $root 'web\viewer.js')   -Raw -Encoding UTF8
function Check([bool]$cond, [string]$msg) {
    if (-not $cond) { throw "FAIL $msg" }
    "PASS $msg"
}

Check ($html -match 'id="bRec"' -and $html -match 'id="bCap"' -and $html -match 'id="bMedia"') 'Viewer toolbar exposes Record, Capture, and Media Library buttons'
Check ($html -match 'id="recSysAudio"' -and $html -match 'id="recMic"') 'Viewer settings expose system audio and microphone toggles'
Check ($html -match 'id="recDurMin"' -and $html -match 'id="recContinuous"') 'Viewer settings expose timed duration and continuous recording'
Check ($html -match 'id="recMaxMb"' -and $html -match 'id="recOverflow"') 'Viewer settings expose recording storage quota and ring policy'
Check ($html -match 'id="capMaxCount"' -and $html -match 'id="capPolicy"') 'Viewer settings expose capture max count and ring/FIFO policy'
Check ($js.Contains("X-RC-Rec") -and $js.Contains("/rec/start") -and $js.Contains("/rec/stop") -and $js.Contains("/rec/capture")) 'Viewer sends authenticated X-RC-Rec requests'

& node --check (Join-Path $root 'web\viewer.js')
if ($LASTEXITCODE -ne 0) { throw 'viewer.js syntax check failed' }
& node (Join-Path $PSScriptRoot 'ViewerLint.js')
if ($LASTEXITCODE -ne 0) { throw 'ViewerLint failed' }

Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
'ALL RECORDING & CAPTURE CHECKS PASSED'
