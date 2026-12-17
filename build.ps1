$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$source = Get-ChildItem (Join-Path $PSScriptRoot 'src') -Recurse -File -Filter '*.cs' | Sort-Object FullName
$destination = Join-Path $PSScriptRoot 'dist\RobRunDesk.exe'
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($destination)) | Out-Null
& $compiler /nologo /target:winexe /codepage:65001 "/win32icon:$PSScriptRoot\RobRunDesk.ico" "/out:$destination" /r:System.Windows.Forms.dll /r:System.Drawing.dll $source.FullName
if ($LASTEXITCODE -ne 0) { throw "Compilation failed with exit code $LASTEXITCODE." }
$check = Start-Process -FilePath $destination -ArgumentList '--self-test' -PassThru -Wait
if ($check.ExitCode -ne 0) { throw "Self-test failed with exit code $($check.ExitCode)." }
Write-Output $destination
