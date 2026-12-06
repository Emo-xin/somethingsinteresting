$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
New-Item -ItemType Directory -Force dist | Out-Null
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $compiler /nologo /codepage:65001 /target:winexe /platform:x64 /optimize+ /win32icon:snowdesk-icon.ico /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /out:dist/Snowdesk.exe Snowdesk.cs
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
