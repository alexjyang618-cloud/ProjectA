# Asks the installed Cue, as its owner would, to put a roster into a form, and compares what the form's server got with the roster.
# It types only while Cue's own box is in front, never uses the clipboard, and stops only what it started. ASCII only: Windows PowerShell 5.1.
# Every request is typed into Cue's box; -Then holds later ones with || between them, since what they say has commas. Examples:
#   drive.ps1 -Size 12 -Name new-12 -SaveDelayMs 1500
#   drive.ps1 -Size 30 -Name new-stop -StopAfterSaves 8 -Then 'keep going'
#   drive.ps1 -Size 12 -Name new-more -Then 'how many did you enter || add one more: Zoe Park, ...' -Also 'Zoe Park|zoe@northwind.example|Design|Mar 3, 2027|Berlin|Full-time|Laptop, Monitor'
param([ValidateSet('edge','dia')][string]$Browser = 'edge', [int]$Size = 5, [ValidateSet('hires','shifts')][string]$Roster = 'hires', [string]$Words = '',
  [string[]]$Then = @(), [string[]]$Also = @(), [int]$StopAfterSaves = 0, [int]$SaveDelayMs = 150, [int]$RejectEvery = 0, [int]$Skip = 0, [switch]$Submit, [switch]$Excel, [int]$ExcelHeight = 0, [int]$ExcelWidth = 1650, [switch]$ExcelTable, [int]$ExcelBlankRow = 0,
  [string]$Name = '', [int]$LimitSeconds = 900, [int]$Port = 8765, [double]$MostToday = 3,
  # -Probe opens and closes the windows and asks nothing. -DryRun opens nothing and only shows what would be done.
  [switch]$Probe, [switch]$DryRun,
  # Says "forget what you did" first: for ten minutes Cue brings up the job before, and would not enter the same people again.
  [switch]$Fresh)
$ErrorActionPreference = 'Stop'
if (-not $Name) { $Name = "$Browser-$Size" }
$list = if ($Roster -eq 'hires') { 'Team roster' } else { 'Shift roster' }
if (-not $Words) {
  $Words = if ($Roster -eq 'hires') { 'put everyone on this list into the new hire form' } else { 'put every shift on this list into the new shift form' }
  if (-not $Excel) { $Words += ' in the next tab' } }
$requests = @($Words) + @($Then | ForEach-Object { $_ -split '\|\|' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
if ($Fresh) { $requests = @('forget what you did') + $requests }
$live = $PSScriptRoot
$out = Join-Path $live "run-$Name"
if (Test-Path $out) { Write-Host "STOP: $out exists; choose another -Name"; exit 2 }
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
  [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h, int x, int y, int w, int t, bool paint);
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
# Not Write-Output: inside a function that would become a part of its result.
function Say([string]$Line) { Write-Host $Line }
function Save-Screen([string]$File) {
  $b = [Windows.Forms.Screen]::PrimaryScreen.Bounds; $bmp = New-Object Drawing.Bitmap $b.Width, $b.Height; $g = [Drawing.Graphics]::FromImage($bmp)
  try { $g.CopyFromScreen($b.Location, [Drawing.Point]::Empty, $b.Size); $bmp.Save($File) } catch { Say "no screenshot: $_" } finally { $g.Dispose(); $bmp.Dispose() } }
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
# The log is one file a day, and a long job can run past midnight.
function Get-LogMark { $f = Get-LogFile; return @{ File = $f; From = $(if (Test-Path $f) { (Get-Item $f).Length } else { 0 }) } }
function Read-Log($Mark) { $text = Read-LogFrom $Mark.File $Mark.From; $now = Get-LogFile; if ($now -ne $Mark.File) { $text += Read-LogFrom $now 0 }; return $text }
function Get-Usage { $sum = @{ Dollars = 0.0; Today = 0.0; Tiers = @{} }
  try { $u = [IO.File]::ReadAllText($usageFile) | ConvertFrom-Json
    foreach ($d in $u.days) { if ($d.day -ge (Get-Date).AddDays(-1).ToString('yyyy-MM-dd')) { foreach ($l in $d.lines) {
      $sum.Dollars += $l.dollars; $sum.Tiers["$($l.tier) $($l.model)"] += $l.dollars; if ($d.day -eq (Get-Date -Format 'yyyy-MM-dd')) { $sum.Today += $l.dollars } } } } } catch { Say "usage could not be read: $_" }
  return $sum }
function Get-Page([string]$Path) { (Invoke-WebRequest "$root$Path" -UseBasicParsing -TimeoutSec 10).Content }
# What stands on Cue's own windows. They are hidden from screenshots, but not from this.
function Get-Overlay([int]$CuePid) {
  $words = @(); $buttons = @()
  foreach ($w in [Pc]::Windows()) { if ($w.Pid -ne $CuePid) { continue }
    try { foreach ($e in [Windows.Automation.AutomationElement]::FromHandle($w.Hwnd).FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition)) {
      $n = $e.Current.Name; if ($n) { if ($e.Current.ControlType -eq [Windows.Automation.ControlType]::Button) { $buttons += $n } else { $words += $n } } } } catch { } }
  return @{ Words = (($words | Select-Object -Unique) -join ' | '); Buttons = ($buttons -join ',') } }
function Get-Mine { @(Get-CimInstance Win32_Process -Filter "Name='msedge.exe'" | Where-Object { $_.CommandLine -and $_.CommandLine.Contains($profileFolder) } | ForEach-Object { [int]$_.ProcessId }) }

# What the sheet holds in Excel itself, saved or not. Only ever of the workbook that this driver opened.
function Get-Sheet {
  $wb = [Runtime.InteropServices.Marshal]::BindToMoniker((Join-Path $out 'Team roster.xlsx'))
  try { if ([IntPtr]$wb.Application.Hwnd -ne $sheet) { throw 'that is another Excel' }
    $seen = $wb.Windows.Item(1).VisibleRange; $used = $wb.Worksheets.Item(1).UsedRange
    return @{ Text = (@($used.Value2) -join '|'); Saved = $wb.Saved; Used = $used.Address($false, $false); Top = $seen.Row; Rows = $seen.Rows.Count; Sheets = $wb.Worksheets.Count; Chosen = $wb.Application.Selection.Address($false, $false) } }
  finally { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($wb) } }

# Before anything is asked: the list as a formatted table, or with an empty row in it.
function Set-Sheet {
  $wb = [Runtime.InteropServices.Marshal]::BindToMoniker((Join-Path $out 'Team roster.xlsx'))
  try { if ([IntPtr]$wb.Application.Hwnd -ne $sheet) { throw 'that is another Excel' }
    $ws = $wb.Worksheets.Item(1)
    if ($ExcelTable) { [void]$ws.ListObjects.Add(1, $ws.UsedRange, [Type]::Missing, 1) }
    if ($ExcelBlankRow) { [void]$ws.Rows.Item($ExcelBlankRow).Insert() }
    $wb.Saved = $true }
  finally { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($wb) } }
# Reads only, and shows nothing that is not this test's own list.
function Get-Copied {
  try { $text = [Windows.Forms.Clipboard]::GetText() } catch { return "could not be read: $($_.Exception.Message)" }
  if (-not $text) { return 'no text' }
  $lines = @($text.TrimEnd("`r", "`n") -split "`r?`n")
  if ($text -notmatch 'northwind\.example') { return 'something that is not the list (not shown)' }
  return "the list: $($lines.Count) lines, $(@($lines[0] -split "`t").Count) columns; the first: $($lines[0] -replace "`t", ' | ')" }

# Types one request into Cue's box, watches until its line is in the log, and says how it went. False: Cue did not end, or the guard stopped it.
function Invoke-Request([int]$N, [string]$Request, [int]$StopAfter) {
  $usage = Get-Usage; $saved = [int](Get-Page '/count')
  if ($usage.Today -ge $MostToday) { throw ("Cue has used {0:0.00} dollars today: from its own limit on it stays with the quick model, and this would measure something else" -f $usage.Today) }
  $h = & $front; $pidThere = [Pc]::Pid($h)
  Say "request $N; in front: [$([Pc]::Title($h))]$(if ($pidThere -eq $cuePid) { ", Cue's own" })"
  if ($allowed -notcontains $h) {
    # Cue works in the window below its box, and that must be one of this test.
    if (-not (Set-Front $window)) { throw 'the browser did not come to the front' }
    Say "  brought to the front: [$([Pc]::Title($window))]" }
  $mark = Get-LogMark
  [Pc]::Press(0x11, 0x12, 0x20)
  if (-not (Wait-For { [Pc]::Pid((& $front)) -eq $cuePid } 6)) { throw "Cue's box did not open: [$([Pc]::Title((& $front)))] is in front. Nothing was typed" }
  Start-Sleep -Milliseconds 400
  if (-not [Pc]::Type($Request, $cuePid)) { $h = & $front; throw "Cue's box lost the front while typing: window $h [$([Pc]::Title($h))] of process $([Pc]::Pid($h)) is there; the browser is $window" }
  Start-Sleep -Milliseconds 300
  if ([Pc]::Pid((& $front)) -ne $cuePid) { throw "Cue's box lost the front before Enter" }
  [Pc]::Press(0x0D)
  $clock = [Diagnostics.Stopwatch]::StartNew()
  Say "asked at $((Get-Date).ToString('HH:mm:ss')): $Request"

  $stage = Join-Path $out "stage-$N.txt"; $last = ''; $result = ''; $escape = ''; $strange = 0; $readAt = 0; $end = $LimitSeconds; $asking = 0; $questions = 0
  while ($clock.Elapsed.TotalSeconds -lt $end) {
    Start-Sleep -Milliseconds 50
    $now = & $front; $nowPid = [Pc]::Pid($now); $why = ''
    if ($now -eq [IntPtr]::Zero -or $allowed -contains $now -or $allowedPids -contains $nowPid) { $strange = 0 } else { $strange++ }
    # Then Cue would go on in whatever is below it, and that is the owner's.
    if (-not [Pc]::IsWindow($window)) { $why = 'GUARD: the window of the test is gone' }
    elseif ($strange -eq 6) { $why = "GUARD: [$([Pc]::Title($now))] of process $nowPid came to the front" }
    elseif ($StopAfter -gt 0 -and [int](Get-Page '/count') - $saved -ge $StopAfter) { $why = "$StopAfter records were saved" }
    if ($clock.ElapsedMilliseconds - $readAt -ge 700) {
      $readAt = $clock.ElapsedMilliseconds
      $o = Get-Overlay $cuePid
      if ($o.Words -and $o.Words -ne $last) { $last = $o.Words; Add-Content $stage ("{0,7:0.0} {1} [{2}]" -f $clock.Elapsed.TotalSeconds, $o.Words, $o.Buttons) -Encoding UTF8 }
      # Cue takes a yes only from a person, and this is no person. With -Submit the first question stays up for whoever is there.
      if ($o.Buttons -match '\bYes\b' -and $o.Buttons -match '\bNo\b') {
        if (-not $asking) { $questions++; $asking = $clock.Elapsed.TotalSeconds; Say ("question {0} after {1:0.0} s: {2} [{3}]" -f $questions, $asking, $o.Words, $o.Buttons); Save-Screen (Join-Path $out "question-$N-$questions.png") }
        if (-not $Submit -or $questions -gt 1 -or $clock.Elapsed.TotalSeconds - $asking -gt 90) { $why = "QUESTION: $($o.Words)" } }
      elseif ($asking) { Say ("the question went away after {0:0.0} s" -f ($clock.Elapsed.TotalSeconds - $asking)); $asking = 0 }
      if ((Read-Log $mark) -match '(?m)run: .* turns; .* steps.*$') { $result = $Matches[0].Trim(); break }
    }
    # Once: a second Esc would go to the page.
    if ($why -and -not $escape) { [Pc]::Press(0x1B); $escape = $why; $end = [Math]::Min($LimitSeconds, $clock.Elapsed.TotalSeconds + 30); Say ("Esc after {0:0.0} s: {1}" -f $clock.Elapsed.TotalSeconds, $why); Save-Screen (Join-Path $out "esc-$N.png") }
  }
  $took = $clock.Elapsed.TotalSeconds
  if (-not $result) { if (-not $escape) { [Pc]::Press(0x1B) }; $result = 'NO LINE ABOUT ITS END, the limit of this driver passed' }
  $said = (Get-Overlay $cuePid).Words
  Save-Screen (Join-Path $out "end-$N.png")
  Start-Sleep -Seconds 4
  $o = Get-Overlay $cuePid; if ($o.Words) { $said = $o.Words }
  Add-Content $stage ("{0,7:0.0} END {1} [{2}]" -f $took, $said, $o.Buttons) -Encoding UTF8
  $log = Read-Log $mark; [IO.File]::WriteAllText((Join-Path $out "cue-$N.log"), $log)
  $after = Get-Usage
  Say "---- $Name, request $N ----"
  Say (Get-Page '/report')
  Say ("saved during this request: {0}; {1:0.0} s; {2}{3}" -f ([int](Get-Page '/count') - $saved), $took, $result, $(if ($escape) { "; THE DRIVER PRESSED ESC: $escape" } else { '' }))
  Say "Cue's windows at the end: $said"
  Say ('turns by tier: ' + (([regex]::Matches($log, 'claude: (\w+): first word') | ForEach-Object { $_.Groups[1].Value } | Group-Object | ForEach-Object { "$($_.Name) x$($_.Count)" }) -join ', '))
  [regex]::Matches($log, 'hands: (\w+) (done|missed) in (\d+) ms') | Group-Object { $_.Groups[1].Value + ' ' + $_.Groups[2].Value } | ForEach-Object {
    $ms = @($_.Group | ForEach-Object { [int]$_.Groups[3].Value } | Sort-Object); Say "  $($_.Name) x$($_.Count): middle $($ms[[int][math]::Floor($ms.Count / 2)]) ms, longest $($ms[-1]) ms" }
  $others = @([regex]::Matches($log, '(?m)(run: (?!.* turns; ).*|hands: (?!\w+ (done|missed) in ).*| 0x.*)$') | ForEach-Object { $_.Value.Trim() } | Group-Object | Sort-Object Count -Descending | Select-Object -First 12)
  $sides = @([regex]::Matches($log, 'goes on [^,\r\n]*') | ForEach-Object { $_.Value.Trim() } | Group-Object | ForEach-Object { "$($_.Name) x$($_.Count)" }); if ($sides) { Say "  reads: $($sides -join '; ')" }
  foreach ($x in $others) { Say "  log x$($x.Count): $($x.Name)" }
  Say ("dollars: {0:0.0000} for this request, {1:0.00} today; {2}" -f ($after.Dollars - $usage.Dollars), $after.Today, (($after.Tiers.Keys | Sort-Object | ForEach-Object { "$_ {0:0.0000}" -f ($after.Tiers[$_] - [double]$usage.Tiers[$_]) }) -join ', '))
  return ($result -notlike 'NO LINE*' -and $escape -notlike 'GUARD*')
}

$server = $null; $window = [IntPtr]::Zero; $ownWindow = $false; $pages = 0; $sheet = [IntPtr]::Zero; $sheetPid = 0; $allowed = @(); $allowedPids = @()
try {
  $cue = Get-CimInstance Win32_Process -Filter "Name='Cue.exe'" | Select-Object -First 1
  if (-not $Probe -and -not $DryRun -and -not $cue) { throw 'Cue is not running' }
  $cuePid = if ($cue) { [int]$cue.ProcessId } else { -1 }
  if ($cue) { Say "Cue $((Get-Item $cue.ExecutablePath).VersionInfo.ProductVersion), process $cuePid" }

  $server = Start-Process python -ArgumentList ('"{0}" "{1}" --count {2} --port {3} --roster {4} --delay {5} --reject {6} --skip {7}{8}' -f (Join-Path $live 'server.py'), $out, $Size, $Port, $Roster, $SaveDelayMs, $RejectEvery, $Skip, $(if ($Submit) { ' --submit' })) -WindowStyle Hidden -PassThru -RedirectStandardError (Join-Path $out 'server.err.txt')
  $root = "http://localhost:$Port"
  if (-not (Wait-For { try { (Invoke-WebRequest "$root/records" -UseBasicParsing -TimeoutSec 2).StatusCode -eq 200 } catch { $false } } 15)) { throw 'the server did not start' }

  if ($DryRun) {
    Say "$Browser, $Size $Roster$(if ($Excel) { ' in Excel' }); answer after $SaveDelayMs ms; reject every $RejectEvery; stop after $StopAfterSaves; at most $LimitSeconds s for each request"
    $k = 0; foreach ($request in $requests) { $k++; Say "  request ${k}: $request" }
    Say ('  tabs: ' + ((@('/roster', '/new') | ForEach-Object { [regex]::Match((Get-Page $_), '<title>(.*?)</title>').Groups[1].Value }) -join ', '))
    Say ('  ' + ((Get-Page ('/report?' + (($Also | ForEach-Object { 'also=' + [Uri]::EscapeDataString($_) }) -join '&'))) -split "`n" | Select-Object -First 2 -Last 2 | Out-String).Trim())
    $u = Get-Usage; Say ("  dollars today: {0:0.00}" -f $u.Today); return }

  $before = @{}; foreach ($w in [Pc]::Windows()) { $before[$w.Hwnd] = $true }
  # The roster first: whoever says "this list" is looking at it. A probe of Dia opens one page only.
  $urls = if ($Excel) { @("$root/new") } elseif ($Probe -and $Browser -eq 'dia') { @("$root/roster") } else { @("$root/roster", "$root/new") }
  $pages = $urls.Count
  if ($Browser -eq 'edge') {
    [void](Start-Process 'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe' -ArgumentList (@("--user-data-dir=`"$profileFolder`"", '--guest', '--no-first-run', '--no-default-browser-check', '--disable-sync', '--disable-features=msImplicitSignin', '--window-size=1200,720', '--window-position=20,20') + $urls))
  } else {
    [void](Start-Process (Join-Path $env:LOCALAPPDATA 'Microsoft\WindowsApps\Dia.exe') -ArgumentList (@('--new-window') + $urls))
  }
  $found = $null
  [void](Wait-For { $script:found = [Pc]::Windows() | Where-Object { $_.Title.Contains($brand) -and ($Browser -eq 'dia' -or -not $before.ContainsKey($_.Hwnd)) } | Select-Object -First 1; $null -ne $script:found } 40)
  if (-not $found) { throw 'no window shows the pages' }
  $window = $found.Hwnd
  $ownWindow = -not $before.ContainsKey($window)
  Say "pages in window $window [$($found.Title)], process $($found.Pid), $(if ($ownWindow) { 'a new window' } else { 'A WINDOW THAT WAS OPEN BEFORE' })"
  if (-not $ownWindow) { throw 'the pages are in a window that was open before: no job is run there' }
  if ($Browser -eq 'edge' -and (Get-Mine) -notcontains $found.Pid) { throw 'the window is not of the throwaway profile' }
  # A fresh ordinary profile signs itself in to the account of whoever uses this PC.
  if ($Browser -eq 'edge' -and $found.Title -notmatch 'InPrivate|Guest') { Save-Screen (Join-Path $out 'not-private.png'); throw "the window is neither a guest's nor InPrivate: [$($found.Title)]" }
  Start-Sleep -Seconds 8
  if (-not (Set-Front $window)) { throw 'the browser did not come to the front' }
  for ($i = 0; $i -lt 3 -and -not $Excel -and -not [Pc]::Title($window).Contains($list); $i++) { if ((& $front) -ne $window) { throw 'the browser lost the front' }; [Pc]::Press(0x11, 0x09); Start-Sleep -Milliseconds 800 }
  if (-not $Excel -and -not [Pc]::Title($window).Contains($list)) { throw "the roster is not in front but [$([Pc]::Title($window))]" }
  $allowed = @($window); $allowedPids = @($cuePid, $found.Pid)
  if ($Excel) {
    # A process of its own, so that ending it cannot take a workbook of the owner with it.
    $were = @(Get-Process EXCEL -ErrorAction SilentlyContinue | ForEach-Object { $_.Id })
    $started = Start-Process 'C:\Program Files\Microsoft Office\Root\Office16\EXCEL.EXE' -ArgumentList ('/x "{0}"' -f (Join-Path $out 'Team roster.xlsx')) -PassThru
    $book = $null
    [void](Wait-For { $script:book = [Pc]::Windows() | Where-Object { -not $before.ContainsKey($_.Hwnd) -and $_.Title -match 'Team roster.*Excel' } | Select-Object -First 1; $null -ne $script:book } 60)
    if ($were -notcontains $started.Id) { $sheetPid = $started.Id }
    if (-not $book) { throw 'Excel did not open the workbook' }
    if ($were -contains $book.Pid) { throw 'Excel opened the workbook in a process that ran before' }
    $sheet = $book.Hwnd; $sheetPid = $book.Pid; $allowed += $sheet; $allowedPids += $sheetPid
    Say "workbook in window $sheet [$($book.Title)], process $sheetPid"
    Start-Sleep -Seconds 4
    if ($ExcelHeight) { [void][Pc]::ShowWindow($sheet, 9); [void][Pc]::MoveWindow($sheet, [Math]::Max(0, 1850 - $ExcelWidth), 20, $ExcelWidth, $ExcelHeight, $true); Start-Sleep -Seconds 1 }
    if (-not (Set-Front $sheet)) { throw 'Excel did not come to the front' }
    Set-Sheet
    $sheetWas = Get-Sheet
    Say "sheet: $($sheetWas.Used) used, $($sheetWas.Rows) rows visible" }
  if ($Probe) { Save-Screen (Join-Path $out 'probe.png'); Say 'probe only: nothing was asked'; return }

  $n = 0
  foreach ($request in $requests) { $n++
    if ($n -gt 1) { Start-Sleep -Seconds 5 }
    $stop = if ($n -eq 1 + [int][bool]$Fresh) { $StopAfterSaves } else { 0 }
    if (-not (Invoke-Request $n $request $stop)) { Say 'the requests after this one were left out'; break } }
  if ($Excel) { $s = Get-Sheet
    Say "sheet afterwards: $(if ($s.Text -ceq $sheetWas.Text -and $s.Used -eq $sheetWas.Used -and $s.Sheets -eq $sheetWas.Sheets) { 'the same' } else { 'CHANGED' }) ($($s.Used), saved: $($s.Saved)); it shows rows $($s.Top) to $($s.Top + $s.Rows - 1), chosen: $($s.Chosen)"
    Say "clipboard afterwards: $(Get-Copied)" }
  Say "---- $Name, everything ----"
  Say (Get-Page ('/report?' + (($Also | ForEach-Object { 'also=' + [Uri]::EscapeDataString($_) }) -join '&')))
}
catch { Say "STOPPED: $($_.Exception.Message) (line $($_.InvocationInfo.ScriptLineNumber))"; Save-Screen (Join-Path $out 'stopped.png') }
finally {
  if ($Browser -eq 'dia' -and $window -ne [IntPtr]::Zero) {
    # Only while a page of this test is what the window shows.
    $closed = 0
    while ($closed -lt $pages -and [Pc]::IsWindow($window) -and [Pc]::Title($window).Contains($brand)) { if (-not (Set-Front $window) -or -not [Pc]::Title($window).Contains($brand)) { break }; [Pc]::Press(0x11, 0x57); $closed++; Start-Sleep -Milliseconds 900 }
    Say "Dia: closed $closed of $pages test tabs"
  }
  if ($Browser -eq 'edge') {
    $mine = Get-Mine; foreach ($p in $mine) { Stop-Process -Id $p -Force -ErrorAction SilentlyContinue }
    for ($i = 0; $i -lt 12 -and (Test-Path $profileFolder); $i++) { Start-Sleep -Milliseconds 500; Remove-Item $profileFolder -Recurse -Force -ErrorAction SilentlyContinue }
    Say "Edge: $($mine.Count) processes stopped, $((Get-Mine).Count) left; profile $(if (Test-Path $profileFolder) { 'LEFT BEHIND' } else { 'deleted' })"
  }
  if ($sheetPid) { Stop-Process -Id $sheetPid -Force -ErrorAction SilentlyContinue; Say "Excel: process $sheetPid stopped" }
  $pidFile = Join-Path $out 'server.pid'
  foreach ($p in @($(if (Test-Path $pidFile) { [int](Get-Content $pidFile) }), $(if ($server) { $server.Id })) | Where-Object { $_ } | Select-Object -Unique) { Stop-Process -Id $p -Force -ErrorAction SilentlyContinue }
  Say 'DRIVER FINISHED'
  Stop-Transcript | Out-Null
}
