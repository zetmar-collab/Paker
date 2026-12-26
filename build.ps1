$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
dotnet publish .\PakerApp\Paker.csproj -c Release -o .\wydanie
if ($LASTEXITCODE) {throw 'Build failed'}
Copy-Item .\Instrukcja.txt .\wydanie\Instrukcja.txt -Force
$compiler="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $compiler /nologo /target:winexe /platform:x64 /win32icon:PakerApp\Paker.ico /codepage:65001 /out:wydanie\Instalator-Paker.exe /resource:wydanie\Paker.exe,app /resource:wydanie\Instrukcja.txt,help /reference:Microsoft.CSharp.dll /reference:System.Windows.Forms.dll Setup.cs PakerApp\Associations.cs
if ($LASTEXITCODE) {throw 'Installer build failed'}
$p=Start-Process .\wydanie\Paker.exe -ArgumentList '--selftest' -WindowStyle Hidden -Wait -PassThru
Get-Content .\wydanie\checks.log
if ($p.ExitCode) {throw 'Tests failed'}
$p=Start-Process .\wydanie\Instalator-Paker.exe -ArgumentList '--verify' -WindowStyle Hidden -Wait -PassThru
if ($p.ExitCode) {throw 'Installer verification failed'}
Get-FileHash wydanie/Instalator-Paker.exe,wydanie/Paker.exe,wydanie/Instrukcja.txt,wydanie/checks.log -Algorithm SHA256 |
    ForEach-Object { "$($_.Hash.ToLowerInvariant())  $([IO.Path]::GetFileName($_.Path))" } |
    Set-Content -Encoding ascii wydanie/SHA256SUMS.txt
