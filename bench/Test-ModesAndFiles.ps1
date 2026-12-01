$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$work = Join-Path $root ('artifacts\modes-files-test-' + [guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($work)

$native = Join-Path $root 'artifacts\control-test\Native.cs'
if (-not (Test-Path -LiteralPath $native)) { & (Join-Path $PSScriptRoot 'Test-Control.ps1') }

$exe = Join-Path $work 'ModesAndFilesTest.exe'
$src = Get-ChildItem (Join-Path $root 'src') -Filter *.cs |
    Where-Object { $_.Name -notin @('Native.cs', 'DesktopDup.cs', 'Desktops.cs') } |
    ForEach-Object FullName

$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /unsafe /target:exe /platform:x64 /langversion:5 "/out:$exe" /main:WorkBridge.ModesAndFilesTest `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    /r:System.ServiceProcess.dll /r:System.Security.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll `
    $native (Join-Path $PSScriptRoot 'ControlTest.cs') (Join-Path $PSScriptRoot 'ModesAndFilesTest.cs') $src
if ($LASTEXITCODE -ne 0) { throw 'ModesAndFilesTest compilation failed' }

try {
    & $exe $work $root
    if ($LASTEXITCODE -ne 0) { throw 'ModesAndFilesTest failed' }
} finally {
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}

& node --check (Join-Path $root 'web\viewer.js')
if ($LASTEXITCODE -ne 0) { throw 'viewer.js syntax check failed' }
& node (Join-Path $PSScriptRoot 'ViewerLint.js')
if ($LASTEXITCODE -ne 0) { throw 'ViewerLint failed' }
& node (Join-Path $PSScriptRoot 'ViewerModesTest.js')
if ($LASTEXITCODE -ne 0) { throw 'ViewerModesTest failed' }
& node (Join-Path $PSScriptRoot 'ViewerControlTest.js')
if ($LASTEXITCODE -ne 0) { throw 'ViewerControlTest failed' }
& node (Join-Path $PSScriptRoot 'ViewerUploadTest.js')
if ($LASTEXITCODE -ne 0) { throw 'ViewerUploadTest failed' }

'ALL MODES & FILES CHECKS PASSED'
