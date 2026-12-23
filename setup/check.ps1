# Tries CueSetup.exe on a real Windows, as an owner would:  setup/check.ps1 -Setup out/setup/CueSetup.exe -Version 0.2.7 -Loose out/Cue
# -Loose is the folder of a Cue that runs from somewhere else. The installer has to take over from that one too.
param([Parameter(Mandatory)][string]$Setup, [Parameter(Mandatory)][string]$Version, [Parameter(Mandatory)][string]$Loose)
$ErrorActionPreference = "Stop"
$there = Join-Path $env:LOCALAPPDATA "Programs\Cue"
$exe = Join-Path $there "Cue.exe"
$link = Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs\Cue.lnk"
$run = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"
$mine = Join-Path $env:APPDATA "Cue\of-the-owner.txt"
$wrong = [Collections.Generic.List[string]]::new()
function Check([bool]$ok, [string]$otherwise) { if (-not $ok) { $wrong.Add($otherwise); "  WRONG: $otherwise" } }
function Cues { Get-Process Cue -ErrorAction SilentlyContinue }
function Listed { Get-ItemProperty "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*" -ErrorAction SilentlyContinue | Where-Object DisplayName -eq "Cue" }
function Until([scriptblock]$what, [int]$seconds) { for ($i = 0; $i -lt $seconds * 5; $i++) { if (& $what) { return $true }; Start-Sleep -Milliseconds 200 }; return $false }
# Without -Wait: that would wait for the Cue it starts as well.
function Go([string]$program) {
  $clock = [Diagnostics.Stopwatch]::StartNew()
  $p = Start-Process $program "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART" -PassThru
  $null = $p.Handle
  if (-not $p.WaitForExit(180000)) { $p.Kill(); throw "$program did not end" }
  "  {0}: exit {1} after {2:0.0} s" -f (Split-Path -Leaf $program), $p.ExitCode, $clock.Elapsed.TotalSeconds
  Check ($p.ExitCode -eq 0) "$program ended with $($p.ExitCode)"
}

$Setup = (Resolve-Path $Setup).Path
Cues | Stop-Process -Force
New-Item -ItemType Directory -Force (Split-Path $mine) | Out-Null
Set-Content $mine "scenes"

"Over a Cue that runs from another folder"
$older = Start-Process (Join-Path (Resolve-Path $Loose).Path "Cue.exe") -PassThru
Start-Sleep 8
Check (-not $older.HasExited) "the Cue from the other folder did not start"
Go $Setup
Check (Until { @(Cues).Count -eq 1 -and @(Cues)[0].Path -eq $exe } 20) "running now: $(@(Cues).Path -join ', ')"
Check $older.HasExited "the Cue from the other folder still runs"
Check ((Get-Item $exe).VersionInfo.ProductVersion -like "$Version*") "Cue.exe says it is $((Get-Item $exe).VersionInfo.ProductVersion)"
Check ((New-Object -ComObject WScript.Shell).CreateShortcut($link).TargetPath -eq $exe) "the Start menu does not lead there"
Check (@(Listed).Count -eq 1 -and @(Listed)[0].DisplayVersion -eq $Version) "Windows lists $(@(Listed).Count) Cue, version $(@(Listed).DisplayVersion)"

"An update over itself"
Start-Sleep 5
$before = @(Cues)[0].Id
Set-Content (Join-Path $there "Gone.dll") "of an older version"
Go $Setup
Check (Until { @(Cues).Count -eq 1 -and @(Cues)[0].Id -ne $before } 20) "Cue did not come back after the update"
Check (-not (Test-Path (Join-Path $there "Gone.dll"))) "a library of the older version is still there"
Start-Sleep 6
Check (@(Cues).Count -eq 1) "Cue did not stay after the update"

"And away again"
Set-ItemProperty $run Cue "`"$exe`" --startup"
Go (Join-Path $there "unins000.exe")
Check (Until { @(Cues).Count -eq 0 } 20) "Cue still runs"
Check (Until { -not (Test-Path $there) } 20) "left behind: $((Get-ChildItem $there -ErrorAction SilentlyContinue).Name -join ', ')"
Check (-not (Test-Path $link)) "the Start menu still has it"
Check ($null -eq (Get-ItemProperty $run).Cue) "it would still start with Windows"
Check (@(Listed).Count -eq 0) "Windows still lists it"
Check ((Get-Content $mine) -eq "scenes") "what belongs to the owner is gone"
Remove-Item $mine

if ($wrong.Count) { throw "The installer: $($wrong -join '; ')" }
"The installer does what it should."
