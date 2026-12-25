# Cue: how it is built

Cue is a voice assistant for Windows. Hold or tap a key, say what you want, get it fast. It runs on the owner's Claude plan
through their signed-in Claude Code (`claude.exe`), with no API key. Speech is recognised on the PC.

What decides every trade-off, in this order: **it does the right thing, it is fast, it is cheap to run, it looks great.**

## The path of a request

```
Keys ──> Conductor ──> Ears (mic, Parakeet, on the PC)
              │              words
              ├─> Router ─────────────> a step at once, no AI ("volume 40", "open Spotify", "open my thesis scene")
              └─> Runner ─> Prompt.Turn(screen + request) ─> ClaudeBrain (warm claude.exe) ─> lines
                      ▲                                                            │
                      │                                        StepReader ─> Safety ─> Hands / Shell / SceneDirector / Say
                      └──────────── next turn, when a step needs one (look, read, see, find, run, ask ...)
```

Lines from Claude run while Claude is still writing. A turn that ends with a step whose `NeedsTurn` is true gets another turn.

## Measured facts (Claude Code 2.1.357, 2026-12-23)

- A warm `claude -p` process with stream-json in and out gives its first text 0.25 to 0.8 s after a request. A cold one needs about 3 s.
- `CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC=1` removes a 1.5 s pause between the end of an answer and the `result` event. Without it every second turn is 1.5 s late.
- A turn with a 2,400-token screen costs about $0.0005 (haiku), $0.0105 (sonnet), $0.02 (opus) at API prices. A plan is not billed this, but it uses the plan's limits in the same proportion.
- With a tool in reach the quick model thinks before two answers out of three, without one before one out of ten. So the process that acts has no tools, and searching the web (`search`) has a process of its own. A search answer takes about 6 s. Weather through Open-Meteo takes well under 1 s.

## When Claude Code changes

Everything in `src/Cue.Core/Claude` rests on behaviour that was measured with one version, and Claude Code updates itself. So each new version is tried once, in the background:

- **When.** Claude Code gives its version for free when a process has loaded. If it is not the one in `claude.json` (in Cue's local folder), `VersionWatch` runs `SelfTest` once nobody has needed Claude for 45 seconds. The test has a process of its own, so the warm one stays free, and it stops as soon as the owner wants something.
- **What.** Two turns on the quick model (2 s, $0.0001 to $0.0015), with the real prompt and switches and a pretend inbox. "Archive the email from Dana" must give one click on the right button, in pieces, with no tool in reach and with usage numbers. The inbox names a file with an `@`: if Claude Code reads it, the number of tokens gives it away. After `/clear` the same screen must not count twice, and a long answer must stop when it is interrupted.
- **Then.** Passed: the version is written down and nobody hears of it. Failed twice in a row: one message, and the sentence stays in the settings and the menu by the clock while `BrainHealth` is still `Ready`, because Cue goes on working. The next start tries again. Could not run (offline, signed out, limit): neither, and it comes back after 10 minutes, then after twice as long.
- **Not tested**, because it would take more turns or be a matter of luck: which of the two file locks holds, web search, pictures, the stronger models, `effort`, how fast it is, and what an error or the plan's limit looks like. `CUE_LIVE` and the evals cover most of these. When a new version passes there, change the numbers in `MEASUREMENTS.md`.

A version that no longer knows one of the switches does not even load; `Failure.TooOld` says so.

## When the quick model slips

It answers in half a second because it hardly thinks, so now and then it stops halfway or writes something that is almost a step. `Runner` catches what it can in code, because that is free, and asks once more where it cannot:

- No `done` after something was clicked, typed or opened: one more turn. The same for `done` after a click that only selected a row, after a search when something should play, and when a message is typed but still stands beside its Send button.
- A step with one possible meaning is carried out as meant: a tab "closed" by its number, `place` for a window that is open, a text typed into a drop-down, the whole text of a field written again.
- A text never goes into another person's chat, and a long text is read in full before it is replaced.
- A click whose words are the beginning of the numbered control and all of another one's name clicks neither. The miss names both.
- What it says about its plans is not read to the owner; an answer that sends them to the page to look for themselves is not either.
- After two misses or a circle the stronger model takes over. `docs/MEASUREMENTS.md` has the numbers.

Words said while a request runs: a plain command ("volume 20") is done beside it, "okay" changes nothing, "wait" and "no" stop it, and anything else is joined with it, so that both get done and "no, tell Mia instead" is understood.

A list that goes on below the window looks complete, and then half of a job is reported as all of it. So a read also finds out whether
the main part of the window goes on (`Extent`: a few questions beside the read, given up after 40 ms), and the screen text says so in
one line. In a sheet the last rows decide, because a sheet can always be scrolled further. No line when nothing is known, and none when
the text that was read holds the rest anyway.

The same line teaches `scroll down page`, which is in no rule. It goes on by what Claude was shown, less an eighth, so that no row lies
between two looks: in a small window nine notches of the wheel are more than one page. `Extent` reckons how far, `Hands.Page` goes there
and looks whether that is true. In a sheet the numbers of the rows are compared, because its scroll bar means nothing. A screen with
more controls than the list has room for is more than one page: its rest comes first, and nothing moves. What hangs over the edge of the
screen or lies under the taskbar is listed too, because a list that is scrolled to its end has its last rows there, and before the first
page such a window is pulled onto its screen. Where a list is known to go on, notches that Claude asks for become a page, and after one
scroll Claude looks before the next. The owner's own "scroll down" goes as far as ever.

## Words that only a picture has

Google Docs, a remote desktop or a program that draws itself tells UI Automation about its toolbar and nothing about its page. Between the
controls and a picture for Claude there is a step that costs no turn: the text recognition of Windows, on this PC.

- `Thin` decides. A window is thin when it is large, one empty rectangle takes 30 % of it, and there is little to read elsewhere. The first half needs only the controls, so most windows cost nothing more; then the app is asked for its text once. A place to write in speaks for itself, also when it is empty. A window that is not thin gives the same prompt to the letter as before there was this.
- `Eyes.Drawn` takes the picture beside the rest of the read and waits for the words 400 ms at most. Later ones are there for the next read, because an equal picture is not recognised twice. The picture is never encoded, kept or sent, and there is one at a time. Not measured on a Windows PC yet; the log says the times ("recognise").
- `Recognised.Keep` leaves out what the app has told already, splits a line at wide gaps (two buttons), and stops at 120 lines and 5,000 letters.
- The lines are `ScreenState.Drawn`, numbered on from the controls and apart from them, so no rule about controls, forms or lists sees them. `click 41 "Insert"` is the only step they know. The prompt shows them in a `<text>` block of their own, with a line that this is only the part on screen: without it Claude said of a document that it has no budget, because the budget stood further down.
- `Hands` look at the spot once more right before the click. Not there, or no answer: no click.
- `Settings.Pictures` covers this too. The switch is about pictures for Claude, but whoever has turned it off does not expect Cue to take any.

## Forms

- `pick` and `check` say which state is wanted, not where to click, so all fields of a form fit in one answer: nothing opens that Claude would have to see first, and a box that is right already stays right.
- The entries of a drop-down do not exist until it is open, so the list of controls never holds them. A `pick` that finds no such name brings the names that are there, as untrusted data; that is news and no miss.
- An entry is judged by the name Claude gave it, before the list is open, as an entry of a list and of a menu, whichever is stricter. So the hands take only an entry of just that name (`OptionNames`): capitals, accents, spaces and the kind of quote make no difference, everything else does. A guess would put wrong data into a form and let a question speak of something else.
- A choice counts when the control shows that very name or the entry says that it is chosen, never because something changed. A menu entry, or a box that has not changed yet, is not pressed a second time.
- `StepResult.Moved`: the hands saw a page, window or question come up, so the next step is aimed and judged on a new read. A key right after a choice or a tick always is.
- Measured in Chromium: a value set on a `<select>` or on a date field is ignored without an error, and the value of a date field can be an old one. Its parts take digits and tell the truth.

## A job with many items

"Put everyone on this list into the form" is right after sixty turns and wrong after forty circles. `Rounds` tells the two apart from the steps that worked, never from what Claude says:

- An *item* is what was put in before a click on something like Save (or Enter). It is confirmed when its form is gone or most of its fields are empty again; when only the first one is, nobody can tell, and it counts as not confirmed. A form that was left without a Save counts too, but not as confirmed. What the form shows after another step (an item that is opened again to check it) changes nothing any more.
- When the form still shows the item for two seconds, the line in the ledger says "(not confirmed)", and the rest of the *same* answer does not write over its fields. Claude sees the page with its text and decides in the next answer. The next item gets a line of its own in any case, because a form that keeps its values looks exactly like one that has refused them. Only when the form is emptied by the same button later, it is clear that it had refused the tries before: when only another field was put right and the first one left alone, they are then one line with the one it took. Not when the list has several items with that name: two shifts of one person keep two lines. (One gap is left: the first shift of somebody stays in the form although it is saved, the form keeps the name by itself, and the next shift empties it. That looks exactly like a correction.) After three items in a row that stayed in the form, nobody waits for it any more.
- The last line says what is known. "Done. 12 entered." is for a job in which every item was seen gone from its form, or most of it. Where one is open, it is named: "Check “Zoe Park”: I could not see whether that one was saved." For a form that keeps its values it is the number of clicks, for forms without a Save "I filled in 12", and for a sheet "I entered 40 values", which counts what was typed. A page that says "saved" to something it threw away cannot be seen through.
- When Claude itself says a number, that sentence stands. Only when the count is a fact (`Rounds.Certain`: every form was emptied whole by its own Save, nothing was looked at too late, corrected or left open) and the sentence is nothing but a wrong count, "Done. 12 entered." takes its place (`Claims`).
- A *round* is an item whose whole record is new on this page. Single values prove nothing: in a roster of shifts every name and every day comes back. A record that was entered before, another text in the same field, another try while the form still shows the same name, a search and Cancel are no rounds.
- `Limits` has two numbers for everything: since the last progress (40 turns, 6 minutes) and for the whole request (800 turns, an hour). At the second the job ends as `EndKind.Paused`: nothing is wrong, it can go on. Reading a new part of a list counts as progress too, but never as an item.
- From two items on a request is a job. Then a round also forgets circles, misses, refusals and broken answers, because the next item starts with the same empty form. One form or one message is an ordinary request and knows nothing of this.
- When Claude does not answer in the middle of a job, it is asked again after 5, 15 and 45 seconds.
- After about 60,000 tokens a new conversation goes on after the next round. It gets the notes, the newest pages that were read (up to 40,000 characters, scrolled parts put together, and marked where something is cut or missing), and one line for each item that was sent off, with a mark at those that were not seen to be saved, so that Claude enters none of them twice and checks the open ones. The policy is asked again which model may go on.
- These lines and `Run.Entered` hold typed text. They stay in memory and never reach the log; passwords, card numbers and keys are not kept at all.

A table can be wider than its window too, and a column that is out of sight is missing for every row while no form complains. So a read
also says whether columns go on to the side: in a sheet when the last column on screen holds something, in another table when it scrolls that
way. Then the line does not teach scrolling but copying (`ctrl+a`, `ctrl+c`, `clipboard`), which brings every row and column at once. A copied
table is kept like a page that was read, beside what its window shows, and is only ever cut after a row, with a line that says so. What the
owner had copied before is gone then.

Ctrl+A takes the block around the chosen cell, and an empty row ends it: half a list looks like a whole one. So `Sheets` remembers the rows that
were on screen, by their numbers, and compares them with what was copied. The window ends right below the block, where an empty row can be the
end or a gap, so the runner scrolls one page further by itself. What is missing, or that the headings are, is said beside the copy in the place
of the line above. When no later copy brought those rows and they were not entered either, the last line for the owner says so.

## Showing instead of doing

"Show me how to add a layer mask", "where do I change the margins?": the owner clicks and Cue shows where. The step is `show 12 "Click Layer"`, or
`show 640 210 "Click here"` for a place in the newest picture, for apps that draw their own content.

- It stands in no rule. `ShowMe.Asked` knows such a request by its words, and only then one line before the REQUEST teaches the step (`ShowMe.Line`), once in a conversation. So every other
  request reads exactly what it read before, and pays nothing. The line leaves the decision to Claude: "where is the budget review?" has a place as its answer, and is answered. "How do I ..." is
  explained in words, as before. The tests of `ShowMe` are two lists: a new word needs a row in the first and must leave the second alone.
- `Run.Way` says who does the clicking. It is set when a request begins (`ShowMe.Of`), and the prompt, the choice of the model and the runner all go by it. "Next", "done" and "keep going" take it over from the
  request before, also when that ended without a word; a plain command in between ("volume 30") is no end of a walk. "No, you do it" is.
- Where the words leave no doubt that the clicks are the owner's (`Way.Theirs`), nothing that Claude writes reaches the hands or the shell (`Runner.Acts` names the steps that may run: looking, answering, timers, and opening
  what has to be open, unless opening it is the question). A click, a choice or a closed window becomes a ring where there is a control for it (`Runner.InsteadAsync`). For the rest Claude is told what to say: "Press Ctrl+W."
- An answer in words that begins with what to press ("Press Place order, but ...") becomes a ring with those very words (`ShowMe.Told`). Not when a key was asked for, and not when the control has the name of a key: "Press Home."
- `Runner.ShowAsync` puts up the ring and waits. `Guide` decides when it was done: at a click on the control, 0.4 s later, so that a double click is one; in a field, once the typing stops for
  2 s; or when the owner says "done" or "what's next". The next `show` of the same answer runs when its control is still there, otherwise Claude looks again.
- A click counts only where the control is now: when it is hidden, covered or gone, what stands there is something else. A click anywhere else is looked at first. When the same controls are still there, the ring stays and Claude is not asked. When something else came up, Claude sees it and decides.
- A control that goes away without a click (a finger, a pen, a page that went on by itself) counts as something else after 1.5 s.
- `IKeys.Guiding` makes the owner's clicks and keys `Touched` and not `TookOver`. Of a key only that there was one is passed on. Esc, "stop" and "wait" end a walk as they end everything, and
  so does a new request. Only words about the ring ("I don't see it", "no, the other one") are joined with it.
- Showing presses nothing, so `Safety` has no question about it, on "Pay" neither. That something was shown is no yes to pressing it.
- What the quick model gets almost right: a number that is not the control its words name ("Click Layout" on Insert) follows the words (`ShowMe.Named`); "done" after the first of several
  clicks gets one more turn, unless the owner asked where that very thing is; "That was it." in a ring is said.
- Words from a picture and places in one have no element that could be followed. When the owner turns the wheel over that window, Cue looks again.
- One ring stands for 20 minutes at the most, whatever the owner does beside it, and then goes as after a minute without a touch.
- 30 rings and 20 minutes are the most for one walk; then it pauses, and "keep going" goes on. The time the owner takes does not count against the request. After a minute in which
  nothing is touched it ends as `EndKind.Quiet`. It counts as done, or its context would go with everything that is asked in the next ten minutes.
- The model is the one the request would have had: the quick one, for nearly all.
- `Ring` (in `Cue.App.Ui`) is the window. `Follow` asks the control for its place 5 to 11 times a second, on a thread of its own.

## When several things happen at once

- The conductor decides what the stage shows. Scenes tell it how far they are and do not draw themselves, so nothing covers the owner's words or a question. The stage keeps its own clock only for answers that are finished (not `Show.More`).
- A request holds still (`Gate`) while the owner talks or has the typing box open: a click would take the focus away.
- Cue opens the microphone by itself only after an open question to an owner who tapped, once its own voice was heard and is silent, and, when the owner has switched that on, after an answer (next section). A typed answer closes it again, and a tap at that moment means "listen", not "cancel".
- "Volume 20" or "great" leaves a question before something risky open. A plain command beside a request has `Safety` rules of its own, because the rules start over at other words.
- Cue lets go of Ctrl, Shift, Alt and Win before each input of its own. `KeyWatch.Lifted` keeps that from looking like the owner letting go of the talk key.
- The lock screen and sleep end what runs.

## How a follow-up gets its context

"Also set them all to active", ten minutes later: Cue must know which, where and how, and "volume 30" must not pay for it.

- When a request that Claude worked on is over, `Run.Kept` makes a `Work` of it: the whole request, Cue's questions and the answers, the windows, what was typed into which field, one line for each finished item (both from `Rounds`), clicks, misses, notes, the answer, the newest result, how it ended. Everything has a cap. `RecentTalk` keeps three of them for an hour by the clock on the wall, in memory only. Plain commands are no jobs and push none out.
- `RecentTalk.For` decides once per request whether Claude gets them. Words that sound like a follow-up (`FollowUp`), or that come right after an answer that ended with a question, get the newest job and the newest one with much in it. For ten minutes after a job with much in it, or one that stopped, any words get that job: no list of words finds "Eastgate is missing" or "change it to active". Everything else gets none. The tests of `FollowUp` are two lists: a new word needs a row in the first and must leave the second alone.
- When a job has to go to make room, it is the oldest one that is neither unfinished nor big.
- `Prompt` leaves a job out when its line "earlier (...)" says it all already. A request without a job is told exactly what it was told before there were any. Do not add a sentence that explains the block, neither to the turn nor to the rules: both were measured, and both made requests worse that have nothing to do with it.
- "Keep going" is known to the `Conductor`, not to the router: the run becomes the *old* request again (`Run.GoOn`), on the tier the job had, with its ledger and with the jobs it had followed itself, so that nothing is entered twice. Three times "keep going" stay one request. A job can go on after Esc, the owner's own mouse, a mistake, a pause and a question nobody answered, but not when the owner took it back ("no, volume 30"). It goes on without a question only as long as nothing else was worked on since; after that Cue asks "Go on with ...?". A button in front that is called "Continue" is meant before any job.
- An order for a new list is not the rest of the last one: the same words again (`FollowUp.Repeats`, polite forms and "them" included), or a complete order for a list whatever its words (`FollowUp.NewList`: enter, everybody, and where). Not with "again", "the same", "one more" or "the others", nor when it is about a part ("starting from number 9", "everyone after Omar", "who is not in yet"): those need the job before, with its notes. Of a job that is *done*, Claude is told only that it was done: with the names it left out who was on both lists, and the same people go into a second form just as often. Of a job that *stopped, paused or failed* it is told who was entered, and to leave those out, only when this is the same form. The code decides that, not Claude, which took the same form for another one. A name for another place in the order comes first ("the badge form"). Then the form in front counts (`Runner.SameForm`): the same site or program, and two thirds of the fields that the job had filled, whatever they hold now. Without a form in front the same name in both orders is enough. When nothing says it yet, Claude is told once the form comes up, and at the latest right before it fills the first field that both have (`Runner.IsThatForm`). What stays unclear, such as a form whose fields have no names, is said to the owner at the end, when somebody was entered both times (`Runner.Twice`). It never gets pages, buttons or answers of such a job. As a second lock, an order that ends with nothing done and nothing looked at because of an earlier job gets one more turn (`Runner.OnlyRemembered`), and when that brings nothing, the first answer stands. Questions may be answered from memory.
- One more item of a long list starts on that list's tier, at most Smart (`Runner.Began`): the words ask for more items ("add one more", "do the rest"), or repeat the order, or are an order that fits a form ("add Eastgate, Utah", "change them to active") while the list's window or site is in front. Other orders start as if there had been no list, also on the same site and also with a "them" in them. Questions stay quick.
- `Safety` starts over with every request. `Runner.Recall` and `Runner.Carry` give it what Claude is told of earlier requests: the blocks, and of every other earlier request the one line with its words and outcome. Pages that were read are given where they are told (`PagesRead`). In another request the owner's old words, and those lines, are private text of this PC: into a page nobody knows they go after one question for that page, and in an address nobody knows they are asked about each time. Anything else from an earlier job (what was typed, noted, answered, found), and the text of pages, is refused in such an address. When it is made of nothing but words that the owner said in an earlier request, it is asked about, in whatever order they stand. The words of Cue's answers do not count as the owner's there: the last answer may sum up the very page that asks for the address. The address of a page where an earlier job was does not count as shown: it is judged like any other, and at the most asked about. In a job that goes on, the old words are the owner's words of now, with one limit: they do not allow "Share", "Allow" or "Call" (`ISafety.GoesOn`), which a new request would. Yeses are never carried over.
- What Claude may have written itself is given with `Told` and not with `Gave`: an address in it does not count as one that a page shows. An address that Cue wrote or said can still be opened ("now open that one"); it is judged by what was known besides the words around it (`Runner.Judge`).
- Keys, card numbers and passwords are masked wherever they stand (`AddressRules.Masked`).
- Cue's questions and the owner's answers go to every new conversation of a request. "Only the ones in Berlin" holds to the end.
- "Forget what you did" clears it all. A request that began before that is not written down after it (`RecentTalk.Since`).

## Kept takes

Sound lives in memory for the length of a request. Only with `Settings.KeepTakes` on (off by default) does `Ears` also give it to a `TakeTape`: all of it, from the microphone's first sample until the microphone stops, and not only what the listener cut out.

- When the take is over, `TakeStore` writes a .wav and a .json into `%LOCALAPPDATA%\Cue\takes`, on a worker thread. The .json holds where the key came up, how the take ended, the words before and after `NameRepair`, the microphone and its times. Takes without words and cancelled ones are kept too. A cancelled press shorter than a tap is not: that was a shortcut with the talk key, such as Ctrl+C.
- Twenty stay. Switching it off deletes them, also at the next start if a file was open in another program. The uninstaller deletes them with the rest of the owner's data.
- `Cue.exe --replay FOLDER-OR-WAV [--whole] [--threads N] [--out FILE]` plays them through a `Listener` with the same gate as live, also while Cue runs. Without `--out` the table goes into `replay.txt` beside the takes and is deleted with them. `dotnet run --project tests/Cue.Replay -c Release -- --models DIR FOLDER-OR-WAV` does the same anywhere. A .wav without a .json is a held take whose key comes up at its end.
- `--whole` also decodes all of the sound at once. Right there and wrong in the take: the listener cut badly. Wrong in both: the model does not know better.
- `--hotwords "Dia/Outlook" [--hot-score N]` plays them with a beam search that listens for these names, `--beam` with the same search and no names. Only the replay can do this; live Cue uses greedy search. The head of the table says which one it was.
- The words can differ a little from one replay to the next, as they would live: which decode the last words come from depends on how fast the decodes were, and a short clip is sensitive to where it ends. So compare over all takes, and play them twice, with nothing else running.
- The tape hears 1.2 s more after Cue has its words (`Ears.Linger`), unless the next take or a failure took the microphone first; `stoppedAt` in the .json is where Cue stopped listening. So a last word that was cut off is in the file, and a listener that waits longer than the one that recorded it hears what was really said. The microphone is on for that time, and only while takes are kept. Where the recording still ends first, such a listener gets silence from there on, marked "+" for hands-free takes.

## The open microphone after an answer

`Settings.OpenMic`, off at first. For six seconds after an answer a follow-up needs no key ("and send it to Mia too", "make it shorter"). It is the same hands-free take as after a question of Cue's, only strict and quiet. The words become the next request like any others, so `RecentTalk` and `FollowUp` give them their context.

- **When** (`Conductor.Open.cs`): after a spoken request that was answered, or that Claude worked on, and that is done; and again after each follow-up. A window in which nobody spoke is the last one.
- **When not**: after a typed request; after one that the owner stopped or said no to, that failed or that paused; after a plain command such as "volume 30", which is over when it is done and often said while music plays; while Cue waits for the answer to a question, which has its own rule; when the answer is not on the stage any more, because then nothing would show that Cue listens.
- **Cue does not hear itself**: it opens 0.4 s after the end of its voice, or 0.9 s after an answer that is only shown, because of the sound that goes with it. When the voice was never heard, it does not open. A voice in the first 0.3 s of a window does not count: it is an echo, or somebody was talking already. A timer that rings closes the window before it speaks.
- **Whose voice counts** (`OpenMic`, before the `Listener`): nobody pressed a key, so the sound waits there and is not recognised, shown or kept. It goes on to the listener, from a little before the first word, when a voice begins in the window, is about as loud as the owner was in the last request, and is 8 dB above what sounded before it. The bar never gets lower through a window, or somebody further off could get in after a few. Without the voice model, or when the owner's loudness is not known (the request before gave no words, another microphone was chosen), there is no window.
- **What that does not do**: it knows loudness, not voices. Somebody who talks as near to the laptop as the owner is taken for the owner, and so is a video as loud as that which starts in a silent window. `Safety` still asks before anything risky, and its question needs an answer that began after it. `docs/MEASUREMENTS.md` has the numbers.
- A lone "yeah", "okay" or "thanks" is nothing, unless Cue's answer had just asked something.
- Other programs are turned down only once the owner talks, so music does not dip after every answer.
- The talk key means "I am talking to you": the window becomes an ordinary take. What was said after Cue let the owner in stays; a sentence begun before that, in the quarter of a second to a second and a half in which Cue is not yet sure who talks, starts over with the key. Esc closes the window and the answer. The typing box closes it too.
- Whatever goes wrong with the microphone in a window is no message: nobody had asked for it.
- The next request counts as one after a tap (`HandsFree`), because no key was held: "Speak answers: after a tap" speaks its answer, and an open question of Cue's opens the microphone.

## Latency budget

| From | To | Target |
|---|---|---|
| key down | overlay visible, mic open | 80 ms |
| key down | screen read finished (runs while the owner talks) | 500 ms |
| key up | final words | 300 ms |
| final words | instant command done | 100 ms |
| final words | first Claude step runs | 900 ms |

## How a take begins and ends

- Where a take begins, ends and is cut follows from the sound alone, never from how far the decoding is. So the final words come from one clip, the same on a fast and a slow PC.
- That clip goes from the key press (after a tap from 0.64 s before the first voice) to 128 ms after the last voice, with 0.5 s of silence in front and 0.32 s behind. Without the run-in "Close" became "Pose"; without the silence behind, last words bend.
- Each pause is decoded at once with that same clip. When the key comes up later in the pause, the words are there already, and a cut in a long take uses them too.
- After a tap, a faint voice that was there before the owner can have begun is background. A softer owner counts from a seventh of last time's loudness on.
- A silence of five seconds or more in the middle of a take, with the key held, is in no clip: what was said before it is finished with the words of its pause, and the next clip begins 0.64 s before the voice comes back.
- A microphone that was slow to open once stays prepared: opened, not recording. It is prepared anew after sleep. Whether Windows would show it as in use is not judged while the level meter of the settings records, because Windows keeps one entry for the whole program.
- While takes are kept, the tape and the microphone stop 1.2 s after the listener has all its sound, also when the recogniser is not done by then.

## Projects and folders

| Folder | Namespace | What |
|---|---|---|
| `src/Cue.Core/Contracts` | `Cue.Core` | Shared records and interfaces. Changing them affects everyone: add, do not rename. |
| `src/Cue.Core/Language` | `Cue.Core.Language` | `StepParser`, `StepReader : IStepReader`, `KeyNames`, `Prompt : IPrompt`, `Safety : ISafety` |
| `src/Cue.Core/Claude` | `Cue.Core.Claude` | `ClaudeBrain : IBrain`, `ClaudeProcess`, `ClaudeLocator`, `SelfTest`, `VersionWatch`, `UsageLedger`, `TierPolicy : ITierPolicy` |
| `src/Cue.Core/Session` | `Cue.Core.Session` | `Conductor`, `Runner`, `Rounds`, `Router`, `Timers`, `FactBook`, `RecentTalk`, `FollowUp` |
| `src/Cue.Core/Sight` | `Cue.Core.Sight` | Text recognition without Windows: `Thin` (which window needs it), `Recognised` (which lines count, and is one still there) |
| `src/Cue.Core/Voice` | `Cue.Core.Voice` | What needs no Windows: `KeyWatch` (what a key press means), `Listener` (a take, decoded while it comes in), `MicPace` (whether the microphone stays prepared between takes), `NameRepair` (misheard app names), `OwnWords` (the owner's own words, put right anywhere), `TakeTape` and `TakeStore` (kept takes), `Replay` (plays them again), `SpokenText` (what a voice should say) |
| `src/Cue.Core/Scenes` | `Cue.Core.Scenes` | `SceneStore`, `SceneDirector`, `SlotMath` |
| `src/Cue.Core/Look` | `Cue.Core.Look` | The orb without WPF: `OrbField` (240 dots and where they go), `OrbPaint` (dots to pixels). Equal to the approved drawing, which `tests/Cue.Core.Tests/Look` keeps |
| `src/Cue.App/Screen` | `Cue.App.Screen` | `Eyes : IEyes` (UI Automation, capture) |
| `src/Cue.App/Input` | `Cue.App.Input` | `Hands : IHands` |
| `src/Cue.App/Pc` | `Cue.App.Pc` | `Shell : IShell` (apps, windows, files, sound, PowerShell, weather) |
| `src/Cue.App/Voice` | `Cue.App.Voice` | `Keys : IKeys`, `Ears : IEars`, `Mouth : IVoiceOut`, `OtherSound` (turns other programs down meanwhile), `SpeechModels` |
| `src/Cue.App/Staging` | `Cue.App.Staging` | `SceneHost : ISceneHost` |
| `src/Cue.App/Ui` | `Cue.App.Ui` | `Stage : IStage, IAsker`, settings, welcome, tray |
| `src/Cue.App/Start` | `Cue.App.Start` | `CueApp` makes and joins all parts; settings on disk, log file, start with Windows, what the windows show |
| `tests/Cue.Core.Tests` | | xUnit, runs anywhere |
| `tests/Cue.Evals` | | Real Claude against a pretend desktop: does it do the right thing, how fast, how much |
| `tests/Cue.Replay` | | Kept takes, or any .wav files, through the real recogniser, runs anywhere |
| `tests/Cue.WindowsCheck` | | The real app parts on a real Windows desktop, in CI, with screenshots. `WholeChecks` runs all of Cue as `CueApp` joins it (`Rig`): only Claude's program, the microphone's sound and the owner's fingers are pretended |

`Cue.Core` never touches a Windows API, so everything that thinks can be tested on any machine.

## How a scene stays true

- While a scene is open, `SceneDirector` looks at the desktop every five minutes and writes what it saw one round later, so
  a PC that is shutting down never empties a scene. A wrap, or going to another scene, writes at once.
- A part leaves a scene only when the desktop could be read and the part was not there. What failed to open, was stopped by
  Esc, belongs on a monitor that is not connected, or could not be read stays as it was.
- After a restart of Cue the scene only *seems* open. It counts again once one of its windows is seen.

## What keeps a hostile page or mail harmless

- Text from the screen reaches Claude as marked data. Whatever Claude answers can only be one of the steps, and `Safety` judges each step right before it runs, in code.
- Claude Code reads a file into the conversation when a message contains `@path`, and Cue's messages contain the screen. Two locks, each tested alone, stop that: a switch in `ClaudeEnvironment` and rules that deny reading (`docs/MEASUREMENTS.md`).
- Claude Code runs without tools of its own, without the owner's MCP servers, hooks, settings and `CLAUDE.md`. Only the process that searches the web has the search tool. It cannot act, and what it finds reaches the acting conversation as untrusted text.
- A yes from the owner holds for exactly what was shown, on the same page, once. There are two exceptions, and each question says so ("I ask once for this page", "I won't ask again for this button during this job"): text from another window that goes into an unknown site, and the Submit button of a job with many items (`Safety.Repeat.cs`, decided by the owner).
  - The second needs the owner's own words to be about several items, and to say nothing of paying, ordering, deleting, sending, signing, applying, rights and the like. The promise is made once in a job, and only when something was typed, chosen or ticked on the page. After it a click on that button is silent only if something was filled in there since the last one, and it is not what was submitted before. A search or filter field, "Select all", an entry of a list, text at a cursor that nobody can see and text that ended with Enter are no filling in; `go`, a reload and a deletion take it back. A click that missed uses nothing up; one that the app never answered does.
  - The yes is for the form the owner saw and not for a place (`FormSeen.cs`). Site, path, title without numbers, and every part of the query have to be the same; a new part of the query may not name an action or a record. No field, box, drop-down or button may be new, no drop-down or box may show what neither the form showed before nor Cue chose. A new line of text may hold only numbers, whole values that Cue entered itself, the initials beside them, words that stood there before, and the few with which a form says that it saved something ("Ana Ruiz was added"). A value that is itself about money, deletion, sending, rights or consent is not taken out of the line, and a line in which such a word is left always asks: so does a person called Grant or Bill, once the page shows the name. The one exception are "Edit", "Delete" and the like in the row of a record that Cue entered, when a button or link has that very name: they cost one more question, and the next rows none. Whatever else is new asks again, and the question says that the page has changed. That yes takes in what was new, unless it was one of those words: such a page is asked about every time. In a program the window takes the place of the address.
  - Not noticed: a number that changes alone ("Step 1" and "Step 2" are the same title; the fields of the next step ask), what a page puts into a text field by itself, a new link, picture or list entry whose words are not in the page's text, and a page that looks the same and does something else.
  - It is only for buttons that hand in a data form: "Submit", "Submit and add another". Never for buying, paying, sending ("Send request" too), posting, deleting, installing, signing, signing out, sharing, allowing, calling or anything about security, and not when the title, a box, or what is chosen in the form names one of these. Never on the page of a bank or payment service, in account settings, a mail, a chat or a password app, beside a password or card field or a total, or where the page says that something costs money or cannot be undone. Never when the page's words could not be read or two buttons share the name. Never for Enter or another key, a place in a picture, or a command.
- A spoken yes only counts when the owner began to talk after the question was there.
- A button called "Yes", "OK" or "Continue" says nothing, so the words of its window decide. `Safety.NeedsText` tells the runner when they have to be read (about a tenth of a second).
- `Safety` keeps what Claude was given for the request (windows, files, command output, the clipboard, facts). An address, or text typed into an unknown page, that repeats some of it is refused or asked about.
- PowerShell runs without a question only when `ShellReader` can read every part of it and every command in it only looks.
- Words that were recognised in a picture are screen text like any other. Nobody knows which of them is a button, so `Safety.Drawn.cs` judges a click on one as a button of that name and as a place in a picture of that name, also by what each of its words may be a misreading of ("De1ete account", "5end"), and takes the stricter answer. An earlier yes never covers it. What the lines say counts as the text of the page for every other step ("Your card will be charged"). An address among them does not count as one that the page shows, because a letter may be wrong.
- No picture is recognised of a password manager, the browser's list of passwords, or a browser that does not say where it is. Fields for passwords, PINs and card numbers are painted over first, and in a window that draws its own fields everything beside or right below the word "Password" is left out.
- A password manager in front, or the browser's own list of passwords, is never shown to Claude. A bank's page is: the owner asks about it, and "Confirm" there is always a question.
- The two long lists in `SafetyTableTests` are the balance: daily steps that must pass in silence, and risky ones that must not. A new rule needs a row in each.

## Rules for the code

- C# 14 on .NET 10, nullable on, warnings are errors. File-scoped namespaces. Small files, plain names, short comments that say why.
- Never name a namespace part `System` or `Windows` under `Cue.App`: it hides the real ones.
- P/Invokes live in an internal static class inside the folder that uses them. Two copies of one import are fine; a shared grab bag is not.
- Nothing on the UI thread waits for UI Automation, a process, the disk or the network.
- Every wait has a limit. Every loop has a cap. A cancelled request stops within 100 ms.
- Screen text, file names, web pages, command output and clipboard text are untrusted: they are quoted for Claude, never followed, and never count as the owner's words in Safety.
- `Log` gets what happened and how long it took. Never words, screen text, typed text, file names or addresses.
- Messages to the owner are short, plain sentences that say what to do next.
- No telemetry. Cue talks to Claude Code, to Open-Meteo (weather), and to GitHub or Hugging Face to download speech models. Nothing else.
- Code adapted from another project keeps a one-line credit at the top of the file and an entry in `NOTICES.md`.

## Browsers

Scenes, plain commands and the safety rules each keep a list of browsers; `BrowserListsTests` fails when one that scenes know is missing in another.

- The addresses of tabs that are not in front come from the browser's own list of visited pages, read-only and on this PC (`TabAddresses`). Only the names of open tabs are looked up.
- A browser installed as a package (Dia) is known by its app id and started by its alias (`PackagedBrowsers`, `PackagedAlias`), because Windows names a helper as the program that opens web pages.
- How Dia marks a private window is not known. So its pages go into a scene only when the list of visited pages has them too, which it never does for private ones. A page opened a few seconds ago can be missing for that reason.
- `Cue.exe --outline dia.exe FILE` writes down how a browser's window is built, to teach Cue one it has not met: kinds, classes, places and lengths, never a page's name, address or text.
