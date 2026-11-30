# Isolated GitHub auto-update tests (no live GitHub requests, no service/install changes).
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$outDir = Join-Path $root 'artifacts\autoupdate-test'
[void][IO.Directory]::CreateDirectory($outDir)
$exe = Join-Path $outDir 'AutoUpdateTest.exe'

$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$srcFiles = Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object { $_.FullName }
& $csc /nologo /unsafe /optimize+ /target:exe /platform:x64 /langversion:5 "/out:$exe" /main:WorkBridge.AutoUpdateTest `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    /r:System.Management.dll /r:System.ServiceProcess.dll /r:System.Security.dll `
    /r:System.Web.Extensions.dll /r:System.IO.Compression.dll `
    (Join-Path $PSScriptRoot 'AutoUpdateTest.cs') $srcFiles
if ($LASTEXITCODE -ne 0) { throw 'AutoUpdateTest compilation failed' }

& $exe
if ($LASTEXITCODE -ne 0) { throw 'AutoUpdateTest failed' }
