$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$work = Join-Path $root ('artifacts\uiscale-test-' + [guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($work)

$native = Join-Path $root 'artifacts\control-test\Native.cs'
if (-not (Test-Path -LiteralPath $native)) { & (Join-Path $PSScriptRoot 'Test-Control.ps1') }

$exe = Join-Path $work 'UiScaleTest.exe'
$src = Get-ChildItem (Join-Path $root 'src') -Filter *.cs |
    Where-Object { $_.Name -notin @('Native.cs', 'DesktopDup.cs', 'Desktops.cs') } |
    ForEach-Object FullName

$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /unsafe /target:exe /platform:x64 /langversion:5 "/out:$exe" /main:WorkBridge.UiScaleTest `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    /r:System.ServiceProcess.dll /r:System.Security.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll `
    $native (Join-Path $PSScriptRoot 'ControlTest.cs') (Join-Path $PSScriptRoot 'UiScaleTest.cs') $src
if ($LASTEXITCODE -ne 0) { throw 'UiScaleTest compilation failed' }

try {
    & $exe
    if ($LASTEXITCODE -ne 0) { throw 'UiScaleTest failed' }
} finally {
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
'ALL UI SCALE CHECKS PASSED'
