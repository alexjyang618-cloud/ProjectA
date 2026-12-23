# Builds CueSetup.exe from a published Cue:  setup/build.ps1 -Version 0.2.7 -Files out/Cue -Out out/setup
param([Parameter(Mandatory)][string]$Version, [Parameter(Mandatory)][string]$Files, [Parameter(Mandatory)][string]$Out)
$ErrorActionPreference = "Stop"

# Always this very Inno Setup. The checksum is the one its author publishes and signs: https://files.jrsoftware.org/is/7/innosetup-7.1.1-x64.exe.issig
$inno = "7.1.1"
$sum = "8a5a6711c3766a6e5fb74f280ba0e3551e719ce94538d901fdbd1f8f9920b3f0"
$folder = Join-Path ([IO.Path]::GetTempPath()) "innosetup-$inno"
$compiler = Join-Path $folder "ISCC.exe"
if (-not (Test-Path $compiler)) {
  $exe = "$folder.exe"
  Invoke-WebRequest "https://github.com/jrsoftware/issrc/releases/download/is-$($inno -replace '\.', '_')/innosetup-$inno-x64.exe" -OutFile $exe
  if ((Get-FileHash $exe -Algorithm SHA256).Hash -ne $sum) { throw "Inno Setup is not the file it should be" }
  $p = Start-Process $exe "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CURRENTUSER /DIR=`"$folder`"" -PassThru -Wait
  if ($p.ExitCode -ne 0) { throw "Inno Setup could not be installed ($($p.ExitCode))" }
}

New-Item -ItemType Directory -Force $Out | Out-Null
& $compiler /Qp "/DVersion=$Version" "/DFiles=$((Resolve-Path $Files).Path)" "/O$((Resolve-Path $Out).Path)" (Join-Path $PSScriptRoot "Cue.iss")
if ($LASTEXITCODE -ne 0) { throw "CueSetup.exe was not built" }
# The release job reads it from here. With the names left out, PowerShell takes the version for the path and says nothing.
Set-Content -Path (Join-Path $Out "version.txt") -Value $Version -NoNewline
"CueSetup.exe $Version, {0:0} MB" -f ((Get-Item (Join-Path $Out "CueSetup.exe")).Length / 1MB)
