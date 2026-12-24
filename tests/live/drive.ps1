# Asks the installed Cue, as its owner would, to put a roster into a form, and compares what the form's server got with the roster.
# It types only while Cue's own box is in front, never uses the clipboard, and stops only what it started. ASCII only: Windows PowerShell 5.1.
param([ValidateSet('edge','dia')][string]$Browser = 'edge', [int]$Size = 5, [string]$Words = 'put everyone on this list into the new hire form in the next tab',
  [string]$Name = '', [int]$LimitSeconds = 900, [int]$Port = 8765, [switch]$Probe)
$ErrorActionPreference = 'Stop'
if (-not $Name) { $Name = "$Browser-$Size" }
$live = $PSScriptRoot
$out = Join-Path $live "run-$Name"
if (Test-Path $out) { Write-Output "STOP: $out exists; choose another -Name"; exit 2 }
New-Item -ItemType Directory $out | Out-Null
$profileFolder = Join-Path $out 'profile'
$usageFile = Join-Path $env:LOCALAPPDATA 'Cue\usage.json'
Start-Transcript (Join-Path $out 'transcript.txt') | Out-Null

Add-Type -AssemblyName System.Windows.Forms, System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type @'
using System; using System.Collections.Generic; using System.Runtime.InteropServices; using System.Text; using System.Threading;
public class W { public IntPtr Hwnd; public int Pid; public string Title; }
public static class Pc {
  [StructLayout(LayoutKind.Sequential)] struct KEY { public ushort Vk, Scan; public uint Flags, Time; public IntPtr Extra; }
  [StructLayout(LayoutKind.Explicit, Size = 40)] struct INPUT { [FieldOffset(0)] public uint Type; [FieldOffset(8)] public KEY Key; }
  delegate bool Each(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] all, int size);
  [DllImport("user32.dll")] static extern bool EnumWindows(Each e, IntPtr l);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  public static string Title(IntPtr h) { StringBuilder s = new StringBuilder(512); GetWindowTextW(h, s, 512); return s.ToString(); }
  public static int Pid(IntPtr h) { int p; GetWindowThreadProcessId(h, out p); return p; }
  public static List<W> Windows() { List<W> all = new List<W>(); EnumWindows(delegate(IntPtr h, IntPtr l) { if (IsWindowVisible(h)) all.Add(new W { Hwnd = h, Pid = Pid(h), Title = Title(h) }); return true; }, IntPtr.Zero); return all; }
  static void Send(ushort vk, ushort scan, uint flags) { INPUT[] i = new INPUT[1]; i[0].Type = 1; i[0].Key.Vk = vk; i[0].Key.Scan = scan; i[0].Key.Flags = flags; SendInput(1, i, 40); }
  public static void Press(params int[] keys) {
    foreach (int k in keys) { Send((ushort)k, 0, 0); Thread.Sleep(20); }
    Array.Reverse(keys); foreach (int k in keys) { Send((ushort)k, 0, 2); Thread.Sleep(20); } }
  // False: something else came to the front, and the rest was not typed.
  public static bool Type(string text, int pid) {
    foreach (char c in text) { if (Pid(GetForegroundWindow()) != pid) return false; Send(0, c, 4); Send(0, c, 6); Thread.Sleep(12); }
    return Pid(GetForegroundWindow()) == pid; }
}
'@
[void][Pc]::SetProcessDPIAware()
# Dia cuts long titles short: "Personal: Team roster - Northwind...".
$brand = '- Northwind'
$front = { [Pc]::GetForegroundWindow() }

function Wait-For([scriptblock]$What, [double]$Seconds) { $c = [Diagnostics.Stopwatch]::StartNew(); while ($c.Elapsed.TotalSeconds -lt $Seconds) { if (& $What) { return $true }; Start-Sleep -Milliseconds 60 }; return [bool](& $What) }
function Save-Screen([string]$File) {
  $b = [Windows.Forms.Screen]::PrimaryScreen.Bounds; $bmp = New-Object Drawing.Bitmap $b.Width, $b.Height; $g = [Drawing.Graphics]::FromImage($bmp)
  try { $g.CopyFromScreen($b.Location, [Drawing.Point]::Empty, $b.Size); $bmp.Save($File) } catch { Write-Output "no screenshot: $_" } finally { $g.Dispose(); $bmp.Dispose() } }
function Set-Front([IntPtr]$Window) {
  if ((& $front) -eq $Window) { return $true }
  [void][Pc]::SetForegroundWindow($Window); Start-Sleep -Milliseconds 200
  if ((& $front) -eq $Window) { return $true }
  # Windows gives the front to a window that comes back up, also when this process may not ask for it.
  [void][Pc]::ShowWindow($Window, 6); Start-Sleep -Milliseconds 350; [void][Pc]::ShowWindow($Window, 9); Start-Sleep -Milliseconds 500
  return ((& $front) -eq $Window) }
function Get-LogFile { Join-Path $env:LOCALAPPDATA ("Cue\logs\cue-{0:yyyy-MM-dd}.log" -f (Get-Date)) }
function Read-LogFrom([string]$File, [long]$From) {
  if (-not (Test-Path $File)) { return '' }
  $s = New-Object IO.FileStream $File, 'Open', 'Read', 'ReadWrite, Delete'
  try { [void]$s.Seek($From, 'Begin'); return (New-Object IO.StreamReader $s, ([Text.Encoding]::UTF8)).ReadToEnd() } finally { $s.Dispose() } }
function Get-Usage { $sum = @{ Dollars = 0.0; Text = @() }
  try { $u = [IO.File]::ReadAllText($usageFile) | ConvertFrom-Json; foreach ($d in $u.days) { if ($d.day -ge (Get-Date).AddDays(-1).ToString('yyyy-MM-dd')) { foreach ($l in $d.lines) { $sum.Dollars += $l.dollars; $sum.Text += "$($d.day) $($l.tier) $($l.turns) turns `$$([math]::Round($l.dollars, 4))" } } } } catch { $sum.Text += "usage could not be read: $_" }
  return $sum }
# What stands on Cue's own windows. They are hidden from screenshots, but not from this.
function Get-Overlay([int]$CuePid) {
  $words = @(); $buttons = @()
  foreach ($w in [Pc]::Windows()) { if ($w.Pid -ne $CuePid) { continue }
    try { foreach ($e in [Windows.Automation.AutomationElement]::FromHandle($w.Hwnd).FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition)) {
      $n = $e.Current.Name; if ($n) { if ($e.Current.ControlType -eq [Windows.Automation.ControlType]::Button) { $buttons += $n } else { $words += $n } } } } catch { } }
  return @{ Words = (($words | Select-Object -Unique) -join ' | '); Buttons = ($buttons -join ',') } }
function Get-Mine { @(Get-CimInstance Win32_Process -Filter "Name='msedge.exe'" | Where-Object { $_.CommandLine -and $_.CommandLine.Contains($profileFolder) } | ForEach-Object { [int]$_.ProcessId }) }

$server = $null; $window = [IntPtr]::Zero; $ownWindow = $false; $pages = 0; $result = 'nothing happened'
try {
  $cue = Get-CimInstance Win32_Process -Filter "Name='Cue.exe'" | Select-Object -First 1
  if (-not $Probe -and -not $cue) { throw 'Cue is not running' }
  $cuePid = if ($cue) { [int]$cue.ProcessId } else { -1 }
  if ($cue) { Write-Output "Cue $((Get-Item $cue.ExecutablePath).VersionInfo.ProductVersion), process $cuePid" }

  $server = Start-Process python -ArgumentList ('"{0}" {1} {2} "{3}"' -f (Join-Path $live 'server.py'), $Size, $Port, $out) -WindowStyle Hidden -PassThru -RedirectStandardError (Join-Path $out 'server.err.txt')
  $root = "http://localhost:$Port"
  if (-not (Wait-For { try { (Invoke-WebRequest "$root/records" -UseBasicParsing -TimeoutSec 2).StatusCode -eq 200 } catch { $false } } 15)) { throw 'the server did not start' }

  $before = @{}; foreach ($w in [Pc]::Windows()) { $before[$w.Hwnd] = $true }
  # The roster first: whoever says "this list" is looking at it. A probe of Dia opens one page only.
  $urls = if ($Probe) { @("$root/roster") } else { @("$root/roster", "$root/new") }
  $pages = $urls.Count
  if ($Browser -eq 'edge') {
    [void](Start-Process 'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe' -ArgumentList (@("--user-data-dir=`"$profileFolder`"", '--guest', '--no-first-run', '--no-default-browser-check', '--disable-sync', '--disable-features=msImplicitSignin', '--window-size=1200,720', '--window-position=20,20') + $urls))
  } else {
    [void](Start-Process (Join-Path $env:LOCALAPPDATA 'Microsoft\WindowsApps\Dia.exe') -ArgumentList (@('--new-window') + $urls))
  }
  $found = $null
  [void](Wait-For { $script:found = [Pc]::Windows() | Where-Object { $_.Title.Contains($brand) } | Select-Object -First 1; $null -ne $script:found } 40)
  if (-not $found) { throw 'no window shows the pages' }
  $window = $found.Hwnd
  $ownWindow = -not $before.ContainsKey($window)
  Write-Output "pages in window $window [$($found.Title)], process $($found.Pid), $(if ($ownWindow) { 'a new window' } else { 'A WINDOW THAT WAS OPEN BEFORE' })"
  if (-not $ownWindow) { throw 'the pages are in a window that was open before: no job is run there' }
  if ($Browser -eq 'edge' -and (Get-Mine) -notcontains $found.Pid) { throw 'the window is not of the throwaway profile' }
  # A fresh ordinary profile signs itself in to the account of whoever uses this PC.
  if ($Browser -eq 'edge' -and $found.Title -notmatch 'InPrivate|Guest') { Save-Screen (Join-Path $out 'not-private.png'); throw "the window is neither a guest's nor InPrivate: [$($found.Title)]" }
  Start-Sleep -Seconds 8
  if (-not (Set-Front $window)) { throw 'the browser did not come to the front' }
  for ($i = 0; $i -lt 3 -and -not $Probe -and -not [Pc]::Title($window).Contains('Team roster'); $i++) { if ((& $front) -ne $window) { throw 'the browser lost the front' }; [Pc]::Press(0x11, 0x09); Start-Sleep -Milliseconds 800 }
  if (-not [Pc]::Title($window).Contains('Team roster')) { throw "the roster is not in front but [$([Pc]::Title($window))]" }
  if ($Probe) { Save-Screen (Join-Path $out 'probe.png'); $result = 'probe only'; return }

  $usage = Get-Usage
  $logFile = Get-LogFile; $from = if (Test-Path $logFile) { (Get-Item $logFile).Length } else { 0 }
  [Pc]::Press(0x11, 0x12, 0x20)
  if (-not (Wait-For { [Pc]::Pid((& $front)) -eq $cuePid } 6)) { throw "Cue's box did not open: [$([Pc]::Title((& $front)))] is in front. Nothing was typed" }
  Start-Sleep -Milliseconds 400
  if (-not [Pc]::Type($Words, $cuePid)) { $h = & $front; throw "Cue's box lost the front while typing: window $h [$([Pc]::Title($h))] of process $([Pc]::Pid($h)) is there; the browser is $window" }
  Start-Sleep -Milliseconds 300
  if ([Pc]::Pid((& $front)) -ne $cuePid) { throw "Cue's box lost the front before Enter" }
  [Pc]::Press(0x0D)
  $clock = [Diagnostics.Stopwatch]::StartNew(); $began = Get-Date
  Write-Output "asked at $($began.ToString('HH:mm:ss')): $Words"

  $stage = Join-Path $out 'stage.txt'; $last = ''; $asked = $false; $strange = 0; $result = 'the limit of this driver passed'; $escaped = $false; $readAt = 0; $said = ''
  while ($clock.Elapsed.TotalSeconds -lt $LimitSeconds) {
    Start-Sleep -Milliseconds 50
    $now = & $front; $nowPid = [Pc]::Pid($now)
    if ($now -eq [IntPtr]::Zero -or $now -eq $window -or $nowPid -eq $cuePid -or $nowPid -eq $found.Pid) { $strange = 0 } else { $strange++ }
    if ($strange -eq 6 -and -not $escaped) {
      $escaped = $true; [Pc]::Press(0x1B); Write-Output ("GUARD after {0:0.0} s: [{1}] of process {2} came to the front; Esc was pressed" -f $clock.Elapsed.TotalSeconds, [Pc]::Title($now), $nowPid); Save-Screen (Join-Path $out 'guard.png') }
    if ($clock.ElapsedMilliseconds - $readAt -lt 700) { continue }
    $readAt = $clock.ElapsedMilliseconds
    $o = Get-Overlay $cuePid
    if ($o.Words -and $o.Words -ne $last) { $last = $o.Words; Add-Content $stage ("{0,7:0.0} {1} [{2}]" -f $clock.Elapsed.TotalSeconds, $o.Words, $o.Buttons) -Encoding UTF8 }
    if (-not $asked -and $o.Buttons -match '\bYes\b' -and $o.Buttons -match '\bNo\b') {
      $asked = $escaped = $true; Write-Output "QUESTION after $([int]$clock.Elapsed.TotalSeconds) s: $($o.Words)"; Save-Screen (Join-Path $out 'question.png'); [Pc]::Press(0x1B) }
    if ((Read-LogFrom $logFile $from) -match '(?m)run: .*turns.*$') { $result = $Matches[0].Trim(); break }
  }
  $took = $clock.Elapsed.TotalSeconds
  if ($result -like 'the limit*') { [Pc]::Press(0x1B); $escaped = $true }
  $o = Get-Overlay $cuePid; $said = $o.Words
  Add-Content $stage ("{0,7:0.0} END {1} [{2}]" -f $took, $o.Words, $o.Buttons) -Encoding UTF8
  Save-Screen (Join-Path $out 'end.png')
  Start-Sleep -Seconds 4
  $o = Get-Overlay $cuePid; if ($o.Words) { $said = $o.Words }
  $log = Read-LogFrom $logFile $from; [IO.File]::WriteAllText((Join-Path $out 'cue.log'), $log)
  $after = Get-Usage
  Write-Output "---- $Name ----"
  Write-Output (Invoke-WebRequest "$root/report" -UseBasicParsing).Content
  Write-Output ("{0:0.0} s; {1}{2}" -f $took, $result, $(if ($escaped) { '; ESC WAS PRESSED BY THE DRIVER' } else { '' }))
  Write-Output "Cue's windows at the end: $said"
  Write-Output ("tiers by turn: " + (([regex]::Matches($log, 'claude: (\w+): first word') | ForEach-Object { $_.Groups[1].Value } | Group-Object | ForEach-Object { "$($_.Name) x$($_.Count)" }) -join ', '))
  [regex]::Matches($log, 'hands: (\w+) (done|missed) in (\d+) ms') | Group-Object { $_.Groups[1].Value + ' ' + $_.Groups[2].Value } | ForEach-Object {
    $ms = @($_.Group | ForEach-Object { [int]$_.Groups[3].Value } | Sort-Object); Write-Output "  $($_.Name) x$($_.Count): middle $($ms[[int][math]::Floor($ms.Count / 2)]) ms, longest $($ms[-1]) ms" }
  Write-Output ("dollars: {0:0.0000} for this run, {1:0.0000} since yesterday; {2}" -f ($after.Dollars - $usage.Dollars), $after.Dollars, ($after.Text -join '; '))
}
catch { Write-Output "STOPPED: $($_.Exception.Message) (line $($_.InvocationInfo.ScriptLineNumber))"; Save-Screen (Join-Path $out 'stopped.png') }
finally {
  if ($Browser -eq 'dia' -and $window -ne [IntPtr]::Zero) {
    # Only while a page of this test is what the window shows.
    $closed = 0
    while ($closed -lt $pages -and [Pc]::IsWindow($window) -and [Pc]::Title($window).Contains($brand)) { if (-not (Set-Front $window) -or -not [Pc]::Title($window).Contains($brand)) { break }; [Pc]::Press(0x11, 0x57); $closed++; Start-Sleep -Milliseconds 900 }
    Write-Output "Dia: closed $closed of $pages test tabs"
  }
  if ($Browser -eq 'edge') {
    $mine = Get-Mine; foreach ($p in $mine) { Stop-Process -Id $p -Force -ErrorAction SilentlyContinue }
    for ($i = 0; $i -lt 12 -and (Test-Path $profileFolder); $i++) { Start-Sleep -Milliseconds 500; Remove-Item $profileFolder -Recurse -Force -ErrorAction SilentlyContinue }
    Write-Output "Edge: $($mine.Count) processes stopped, $((Get-Mine).Count) left; profile $(if (Test-Path $profileFolder) { 'LEFT BEHIND' } else { 'deleted' })"
  }
  $pidFile = Join-Path $out 'server.pid'
  foreach ($p in @($(if (Test-Path $pidFile) { [int](Get-Content $pidFile) }), $(if ($server) { $server.Id })) | Where-Object { $_ } | Select-Object -Unique) { Stop-Process -Id $p -Force -ErrorAction SilentlyContinue }
  Write-Output 'DRIVER FINISHED'
  Stop-Transcript | Out-Null
}
