# Isolated watchdog and tray-policy unit tests (no live service or desktop changes).
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$outDir = Join-Path $root 'artifacts\watchdog-test'
[void][IO.Directory]::CreateDirectory($outDir)
$exe = Join-Path $outDir 'WatchdogTest.exe'

$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$srcFiles = Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object { $_.FullName }
& $csc /nologo /unsafe /optimize+ /target:exe /platform:x64 /langversion:5 "/out:$exe" /main:WorkBridge.WatchdogTest `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    /r:System.Management.dll /r:System.ServiceProcess.dll /r:System.Security.dll `
    /r:System.Web.Extensions.dll /r:System.IO.Compression.dll `
    (Join-Path $PSScriptRoot 'WatchdogTest.cs') $srcFiles
if ($LASTEXITCODE -ne 0) { throw 'WatchdogTest compilation failed' }

& $exe
if ($LASTEXITCODE -ne 0) { throw 'WatchdogTest failed' }
