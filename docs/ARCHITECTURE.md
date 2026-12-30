# Cue: how it is built

Cue is a voice assistant for Windows. Hold or tap a key, say what you want, get it fast. It runs on the owner's Claude plan
through their signed-in Claude Code (`claude.exe`), or on an API key of theirs. Speech is recognised on the PC.

What decides every trade-off, in this order: **it does the right thing, it is fast, it is cheap to run, it looks great.**

## The path of a request

```
Keys ──> Conductor ──> Ears (mic, Parakeet, on the PC)
              │              words
              ├─> Router ─────────────> a step at once, no AI ("volume 40", "open Spotify", "open my thesis scene")
              └─> Runner ─> Prompt.Turn(screen + request) ─> ClaudeBrain (warm claude.exe) or ApiBrain ─> lines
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

## Two ways to reach Claude

`BrainSwitch` stands between Cue and two brains and looks at `Settings.Brain` at each `Begin`: `claude-code` (as ever) or `api`. A request that runs stays with the brain it began with, and the one that rests lets its warm processes go. Nothing behind the switch knows which one answered.

**The API path (`src/Cue.Core/Api`) has not been tried against the real API yet.** There was no key where it was built. It was tested against a server in the tests that speaks the same protocol (`FakeApi`), so how fast it is, how often the cache is hit and how the real errors look is not known. `CUE_LIVE=api` and the evals with `--api` are there to find out; write what they say into `MEASUREMENTS.md`.

- **The same conversation.** The same rules, the same turns, a line as soon as it is whole, and no tools. A talk keeps the conversation of one request and sends all of it each time, Claude's thinking unchanged. What was cut short after a line stays as the question and what was said; cut short before a line, the question goes too; what Claude declined is never sent again.
- **Fast.** One connection is opened while the owner still talks, with a free call. The rules and the end of the conversation are marked for the API's cache.
- **Depth.** The stronger models always think, so only `effort` is set: medium, low and medium for quick, smart and deep (`ApiModels`). A short name such as `haiku` stands for one full id there, any other name goes through as it is.
- **Money.** Each request is billed, so nothing asks Claude anything that the owner did not ask for: no warm-up turn, no self-test. The one thing that can be paid for in vain is a head start that is dropped; `ApiTalk` counts it as `ClaudeTalk` does, as used and not as a request. `Prices` turns the counts into dollars, and `TurnUsage.Billed` marks them as real money. An answer that is stopped halfway has no final count, so its output is reckoned from its length, without the thinking. `TierPolicy` leaves the plan's limits alone here.
- **When it fails.** `ApiFailure` turns an error into the same `BrainException` as `Failure` does. The SDK's own tries are off: it would wait as long as the server says, in silence. Cue tries three times more within about four seconds while the API is overloaded, once more when a line drops before the first words, and says so meanwhile. Once a line was given, nothing is asked again, because its step may have been done.
- **The web.** `SearchAsync` is a request of its own on the quick model, the only one with the search tool, twice at most.
- **The key.** `Cue.Core` gets it as a function and never keeps, logs or quotes it. `ApiKeyFile` holds it in `%LOCALAPPDATA%\Cue\api.key`, encrypted by Windows for the owner's account. A key is tried before it takes the place of another. Without that file, `ANTHROPIC_API_KEY` counts, but only while the owner has chosen the API. `ClaudeEnvironment` still takes that variable away from Claude Code, or a plan's request would be billed.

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
- What deletes starts on the stronger model (`TierPolicy.Deletes`): the quick one took the wrong row, and nothing in code can know which one was meant.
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
- "Outline", "highlight", "circle" or "find the ... button" are such words too, so there Cue does not click.
- `Ring` (in `Cue.App.Ui`) is the window. `Follow` asks the control for its place 5 to 11 times a second, on a thread of its own.
- `Tracer` finds the shape in a small picture of the control, `Tracing` decides when one is taken and when the ring changes for it, `Outline` is the line. The picture is taken on a worker
  thread, lives until it is traced, and is never kept, logged or sent. With `Settings.Pictures` off there is none, and the ring is a rounded box.
- `IPointer` is Cue's own pointer. `Hands` tells it where it presses, and waits for its flight (0.08 to 0.24 s) and for nothing else of it. The conductor says when a request begins and ends; outside of one
  it ignores what comes late. While something is shown it goes by the ring's place.
- The line has not been tried on a Windows PC yet.

## Numbers

"Show numbers", "twelve": a click without Claude, for what has no name and for two buttons with the same one. Nothing is asked, so what is left is the end of the take, the look at the control and the click.

- `NumberWords` knows the words. While numbers are up, a whole take that is a number ("twelve", "click number 12 please", "right click 12") is a press, before everything else it could mean. Anything more or less than that
  is not: "volume 12", "twelve o'clock", "12 percent" and "open 12" mean what they always mean, and the numbers go. "To", "too", "for", "ate" and "won" count as 2, 4, 8 and 1 only when they are all that was said. The tests
  are two lists: a new word needs a row in the first and must leave the second alone. With no numbers up "twelve" goes to Claude as before. No head start is given for any of these words (`Conductor.Ahead`).
- `NumberChoice.Of` takes the controls of the read that Cue has anyway. It leaves out what is thinner than 8 units, what has its middle outside the window or under an open menu or another program's window, sliders (a click
  would move them), and what is the same thing as its neighbour (`Prompt.Same`, or one place). At most 150: rows give way first, then links, the last ones before the first.
- `NumberSpots` finds the places, without a Windows call. Each control tries its places in order, and a place costs what it covers of the middle of other controls. What has no free place gets no number.
- `Conductor.Numbers.cs` holds them, between two requests and never during one, so no question and no click has them in its way. The window is read again every second, and the numbers of what is still there stay the same.
  When it moves they go with it. When the wheel turns over it, or its size changes, they are away until it stands still. While the owner talks or types nothing is numbered anew: the number they say is the one they read.
- A badge keeps its control and not the number of a read. At the press the control is looked for in the newest read of the same window: same role, same name, about the same place. When it is not there, nothing is pressed;
  Cue says that the screen has changed and shows new numbers. The hands ask the element itself once more, as for every click.
- The press is a click step on the normal path, so the pointer, the trail, the steps so far and `Safety` treat it as a click of Claude's: "Delete", "Send" and "Pay now" ask what they always ask, on every level. Only the question of the strictest
  level about "anything else" is left out, as for "volume 30": the owner named the very thing.
- They end with "hide numbers" and "stop", with Esc, with any other words, with the dictation key (also when a press is still under way), after 30 s without a number, when the owner clicks or types, and when another program comes to the front. A click of the owner's own is no reason to number
  anew: the mouse is in their hand, and numbers would lie over what they do. What comes to the front within 5 s of a press was opened by it, and is followed.
- Claude never hears of them. The window is left out of pictures and of `ScreenPrint` like the ring's, and tells `Camera.WithoutUs` where its badges are, because the window itself is as large as all of them together.
- A password manager gets none: the name of what was pressed would go into the history, and so to Claude. `Router.Called` finds nothing there by its name for the same reason: what keeps passwords is the owner's to click. Nor does a program that runs as administrator get numbers, because Cue could not press there.
- Not tried on a Windows PC yet: real programs (does every badge stand at its control, in Chrome, Word and Explorer), a second monitor with another scale, how soon they are back after a press, a window that is dragged, what the microphone makes of
  short numbers, and the window of the numbers itself (clicks go through it, no flash of old numbers when it comes back).

## "This" is what the pointer rests on

- `Pointing.Asked` knows such a request ("what is this?", "delete this") by its words, and only then one line before the REQUEST says it: `the owner points at 14 "Like"`. Words for all of a window ("this page", "close this", "sum this up") do not count. The tests are two lists: a new word needs a row in the first and must leave the second alone.
- `PointerRest` decides whether the pointer means anything: moved by the owner in the last 20 s, nothing typed since, the same window and page under it. It is fed by the timer of `Keys` and by each read, with no hook or timer of its own.
- `Eyes.Pointer` asks the app what lies there, beside the read. `PointerSpot` in `Cue.Core.Sight` (the one in `Cue.Core.Look` is about Cue's pointer) makes the smallest numbered control of it, or a recognised line, a text, a picture, or only a place.
- Selected text wins, unless the words name what no text can be ("this button"). Right after an answer "that" means the answer.
- It is told once in a conversation, again with a picture, and never after Cue has acted: a question may have come up under the pointer. It is a yes to nothing.
- The evals: `--filter ^point`, with `--no-pointer` as it was before. `--stray-pointer` puts the pointer on some control everywhere else. What the app says under a real pointer is not measured on a Windows PC yet.

## Several at once, resting the pointer, and the old text

- `click 9 "Last" shift` and `click 6 "Other" ctrl` are clicks with a key held, and `Safety` judges them as the clicks they are. The key goes down and up in one packet with the click, so nothing that stops Cue in between can leave it down. `Safety.Several.cs` keeps track of which rows are chosen, so that the question for a Delete names all of them.
- `hover 4 "Insert"` presses nothing and ends the turn. The control is asked for its tip, which needs no pointer. When it has none, or when the same control is hovered a second time, the owner's pointer rests there for a moment (next section). No look reads a tip's window, so its words come back with the step, as untrusted text.
- Claude is told of these forms only in the first turn of a request that sounds like them (`HandHints`). A new word there needs a row in `HandHintsTests`.
- `OldText` keeps the last text that Cue wrote over, for five minutes and in memory only: never for a password or card field, never in the log, never told to Claude. Only the router makes the step `PutBack`; the step language has no word for it. A bare "undo that" is answered from here within a minute, when that request replaced one text and nothing followed. The hands write only when the field still holds exactly what Cue wrote.

## Side by side: the owner in one window, Cue in another

Windows has one pointer, one keyboard and one window in front, and all three are the owner's. What each way of clicking does to them is measured in `docs/MEASUREMENTS.md` ("Cue's own cursor"); the choices here follow from that table.

- **A job stays in its window.** `Runner` says which one with the first look (`IEyes.Stay`), and from then on every look, wait and picture is of that window. `Workplace` holds it. It goes along to a window that Cue itself brought up and to the job's own dialogs, never to one that the owner went to or that came by itself; `SideBySide.Follows` (Core) is that rule, and `Eyes.Acts` tells it when Cue did something. When the window is closed and nothing came in its place, there is nothing to look at: never the owner's window instead. What the owner is saying now is about the window *they* are in (`IEyes.GlanceAsync`), unless it is added to a running job. While the owner is shown the way, nothing is pinned: Cue goes where they go.
- **What the owner covers stays readable.** UI Automation does not care what lies on top. A picture is a copy of the screen only while no other program's window lies over the part; else the window draws itself (`Camera.Alone`), and when it does not, there is no picture. The keyboard focus is not asked for, because it is in the owner's window. A browser stops working on a page that is covered altogether, and what it tells is old then: `Awake` keeps it going.
- **Clicking**, in this order: as a message to the window (`Posted`: Chrome, Edge and everything built like them, and the controls of Windows and Windows Forms); behind the owner's window through UI Automation, with its automatic focus switched off (`Uia.MayFocus`), or the window would come forward; else as one packet of real input that takes the pointer there, presses, and puts it back. A click as a message that changed nothing is a real one the next time.
- **Typing** needs the front, but for one case: a plain field of a page takes its text through its value pattern and fires the page's own events, and an Enter follows as a message. Other programs often take over a text only when the keyboard leaves the field, so there Cue types, and a button pressed after that gets a real click (`Hands.typed`).
- **Borrowing the front** (`Hands.Loan`): wait until the owner's hands rest for 0.45 s and nothing is held or open, at most 4.5 s; keep back what they type from then on (`KeyWait`, in the key hook); bring the window forward; do the one step; give the front back; send their keys on. Everything is given back when the step fails or is stopped. If they never pause, nothing is done and the step says so. A click of theirs into another window ends the loan. Their keys go to the window they were typed for, looked at right before, and to no other: when that one is not in front any more they are lost, which is the lesser harm.
- **A window that comes forward by itself.** Windows lets the program that got the last real input take the front whenever it likes. After a loan that is the one Cue worked in, and a page did it at the next click it got as a message. So the owner's window gets the last input, a key that no program knows (`Sender.LastWord`), and for two seconds after each step a window of the job that comes up although the owner chose nothing goes back again (`Workplace.Slipped`). The key hook asks that too, at the very key, because the message about a new front comes some milliseconds late.
- **Borrowing the pointer** (`PointerLoan`, `LentPointer` in Core) is for a drag and for resting on a control, because Windows asks its one pointer there. Meanwhile the hook keeps the owner's mouse from Windows. A press of theirs ends the loan at once: the drag is called off (Escape, let go), they have their pointer, and the step says that it was not done. That press itself does nothing, now or later. The pointer goes back to where it was borrowed.
- **Taking over** is a click or a key in the window the job stays in, or in a dialog of it (`Workplace.Has`). Moving and the wheel never are, nor Alt+Tab and what goes with the Windows key. Esc counts everywhere.
- **Nothing is sent to a place or a window that was not looked at right before.** A press asks what lies under its point, a drop what lies under its end, and every key goes through `Hands.Chord` or `Hands.Characters`, which look at the front first. This has a reason. On 2026-12-28 a check closed the owner's T3 Code: clicks they made during a drag were to be made again afterwards, at a place added up from what the mouse hook saw. A mouse says how far it moved, but a tablet, a remote desktop, a virtual machine and that check say where it is, and a hook cannot tell the two apart. The sum ran off the screen, Windows took it to the corner, and there was the X of a maximized window. So nothing of the owner's is ever done for them later, no place is ever added up, and a place that no monitor shows becomes the nearest one that does.
- The checks in `tests/Cue.WindowsCheck` have a fence (`Fence`): before each press, turn of the wheel and key, of the pretended owner as well as of Cue's hands, the window that would get it has to be one the check has opened. At the first that is not, nothing more is sent and the run ends. It is down only on GitHub's servers.
- `Hands.Tag` is on everything that goes through Windows' input. Messages go straight to one window: no hook sees them, so nothing can mistake them for the owner's.

## When several things happen at once

- The conductor decides what the stage shows. Scenes tell it how far they are and do not draw themselves, so nothing covers the owner's words or a question. The stage keeps its own clock only for answers that are finished (not `Show.More`).
- A request holds still (`Gate`) while the owner talks or has the typing box open: a click would take the focus away.
- The typing box needs about a tenth of a second until it has the keyboard, and more the first time after a start. What the owner types in that time waits in the keyboard hook (`KeyWait`) and goes into the box when `Stage.Settled` says it is there, so no letter lands in the app below. After 1.5 seconds without a box the keys go on to whatever is in front.
- A click on another window, or a shortcut that leads to one, puts the typing box away. A window that comes to the front by itself, as a program does that has just finished loading, does not get the owner's words: the box takes the keyboard back, once, and the keys wait for it. `Keys.OwnerActed` tells the two apart; the log says who it was.
- Cue opens the microphone by itself only for the wake word, when the owner has switched that on ("The wake word", below), after an open question to an owner who tapped, once its own voice was heard and is silent, and, when the owner has switched that on, after an answer (next section). A typed answer closes it again, and a tap at that moment means "listen", not "cancel".
- "Volume 20" or "great" leaves a question before something risky open. A plain command beside a request has `Safety` rules of its own, because the rules start over at other words.
- Cue lets go of Ctrl, Shift, Alt and Win before each input of its own. `KeyWatch.Lifted` keeps that from looking like the owner letting go of the talk key.
- While the owner talks over a working Cue, Cue's own input lets go of the modifiers for Windows. The held key's repeats are kept from Windows, so only its real key-up ends the talk. A lifted key that repeated and then stays silent for 2.5 s was let go unseen. A kept key never shows as pressed in Windows; without a repeat for 1.1 s it no longer counts as held. (One gap is left: when the key-up of a swallowed talk key such as F13 or Caps Lock is lost during a talk, only the longest take ends it, after about two minutes.)
- What was heard wrong is put right in the typing box (`RequestLines`, `Conductor.Lines.cs`). The box starts with the heard words while their request runs and for two minutes after. A line that is still much like them takes the place of the misheard request; anything else is handled as typed words always were. Enter without a change lets the request go on. What a finished request did is not undone.
- The box can lie over a question. The question waits, and "yes" in the box is no answer to it.
- The arrows go through the last 20 requests, in memory only. Answers and lines with a password never get there, and "forget what you did" clears them.
- Words that could mean several things have an order. "Stop" calls off a counting shutdown before anything else. While a timer rings it ends only the ring, and a reading goes on; once the timer's card is silent it ends both. "Undo that" and "make it fifteen" mean the newest thing, and "cancel that" after a note takes the note away. "Pause it" and "resume" right after talk about a timer mean the timer. Ten minutes after the pill of a paused reading has gone, "play" is music.
- The lock screen and sleep end what runs, also a text that is being read. They do not answer what rings, and do not call off what is about to begin at a set time.

## Timers

- A timer counts the time that goes by (`TimerItem.Due`, UTC). A reminder waits for a time on the clock, in whatever zone the PC is. `TimerItem.Day` keeps the 31st through short months.
- `TimerWords` reads the words, `Router.Timers` decides whether they are about a timer, `TimerDesk` finds it and answers. "Add five minutes" is about a timer only while one runs or has just rung.
- `Rings` sounds every 10 s for a minute, then once a minute, and is silent after 10 minutes. A locked screen and sleep are no answer. It never sounds into the owner's words or a call (`CallWatch`, not tried on a Windows PC yet). What nobody answered is kept for 12 hours (`rings.json`).
- "Okay" while something rings is for the timer, never a yes to a question.

## Routines

A routine is a name and up to ten requests in the owner's own words (`RoutineBook`, `routines.json`). Nothing is learned from watching.

- `RoutineWords` reads the sentence. It splits only where every part begins like an order and no message can go on past a comma. Otherwise one quick turn splits it (`RoutineWords.Question`), in a conversation of its own that carries nothing out. Steps with mostly other words than the owner's are thrown away. "none" means an ordinary request.
- `RoutineRules` refuses names that are a command, scene, app, site or folder, and steps that hold a secret or are about routines. A plain command that came later wins over a routine's name.
- `Conductor.Routines.cs` begins each step as a request of its own, so `Safety` starts anew each time. The next step waits while the owner talks or types, and until an answer was said. A step that fails, gets a no, pauses or ends with a question ends the routine.
- For `Safety` a saved request names no button (`Run.OwnersWords`): "click yes", said weeks ago, answers nothing.
- One step alone cannot be changed: the owner says the whole routine again.

## On a schedule

A schedule is a reminder that is done instead of rung: a `TimerItem` with `Runs`, in a second `Timers` with a file of its own (`Conductor.Schedules`, `schedules.json`). So days, months, summer time, sleep and a damaged file work as for timers, and "cancel all timers" does not touch it.

- `ScheduleWords` finds the time at either end of the sentence, `ScheduleTimes` reads it with `Spoken.When`, and `Router.Schedules.cs` decides. It comes before the router's rules, or "at nine, volume 20" would be done now. Seven without morning or evening is asked about, as for an alarm.
- Only a saved routine, or a command that needs neither Claude nor the window in front, can be set (`Router.Alone`). A request for Claude is told so and gets the offer of a reminder. A time at the end of a message ("tell Sam we meet at five") belongs to the message, so that goes to Claude as before.
- `Runner.Schedules.cs` asks once before it sets anything. Without a yes nothing is kept.
- `Conductor.Schedules.cs` does it. It begins within five minutes of its time (`Window`) or not at all. One rule covers a late wake, a locked screen, a call, a pause of Cue, and an owner or Cue who is busy. What stood in the way is looked at every three seconds. After a longer sleep only the last of several times counts.
- First it is announced: one chime, a line, and four seconds (`Grace`). They stand still while the owner talks or types. A new request comes first, and then it is announced again. The lock screen and sleep (`Conductor.Away`) call nothing off; Esc, "stop" and the tray do, for this once.
- What did not run is a `Rung` with a reason (`WhyNot`) among the missed rings, for "what did I miss?". It never rings and has no card.
- Then it is an ordinary request or routine with `Run.Scheduled`. `Safety` judges each step when it runs, and the words name no button. Steps for Claude are allowed in a routine: the owner saved those very words. A plain command never goes to Claude, also when it cannot be done any more.
- Whatever the permission, nothing that ends the session is done: checked when it is set, again before it begins, because a routine can have changed, and at every step (`Job.NotByItself`), because Claude may choose one.
- A question that came up by itself (`IAsksAlone`, `Show.Alone`) is not answered by Enter: the owner may be typing in another app. After two minutes without an answer the run ends, and it counts as missed.
- `LockWatch` asks Windows whether the screen is locked. When Windows does not say, what it said last counts. When nothing answers in time, it counts as locked.

## Quick notes

- `NoteWords` decides whether a sentence is a note and cleans it. The router asks it before every other rule, because a note may say anything. What points at the screen, names another app or holds a reminder goes to Claude, and "remember that ..." stays a fact.
- `Vaults` reads Obsidian's list of vaults and a vault's daily-note settings, and never writes there. Names of days and months in a daily note's name are always English, and the settings of the Periodic Notes plugin are not read.
- `NoteFile` appends one line while no other program can write, and takes back exactly that line if it is still the last one.
- `NoteBook` keeps a note it cannot write in `notes-waiting.json` and tries again later. A vault that is gone is never made anew.
- Lines read back are spoken and shown, but Claude's history only gets how many there were, because others may sync into that file. A note's own words stay in the recent talk for up to an hour, like any request.

## Reading aloud

- No Claude turn. `ReadWords` knows the requests and what is said to a reading; its tests are lists: a new word needs a row in the first and must leave the second alone.
- `MainText` picks the text from what the eyes read anyway: the selection, a document's own text (`ScreenState.OwnText`), or a page from its first sentence to its last without menus and buttons. Nothing in it is followed, and it goes to the voice only, not into the history. The eyes give at most 12,000 characters of a page (`PageText.Most`), and a Google document only as far as it shows; Cue says so when the text goes on.
- `ReadingText` cuts it into pieces of 300 letters at most. `Narrator` knows where it stands: held, reading, paused, over. `Mouth.Read` makes two pieces ahead (not tried on a Windows PC yet).
- A reading is no request. It gives way to whoever talks and goes on when the stage is free (`Conductor.Hide`) and Cue is silent, with the sentence it was in. After more than three minutes of waiting it stays paused.
- "Pause" keeps it for ten minutes. Its pill leaves after one; from then on only "go on" is meant for it.
- `Settings.Speak` is about answers. "Never" still reads.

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

- When the take is over, `TakeStore` writes a .wav and a .json into `%LOCALAPPDATA%\Cue\takes`, on a worker thread. The .json holds where the key came up, when it was held in a hands-free take (`heldAt`), how the take ended, the words before and after `NameRepair`, the microphone and its times. Takes without words, cancelled ones and dictations are kept too. A cancelled press shorter than a tap is not: that was a shortcut with the talk key, such as Ctrl+C.
- Twenty stay. Switching it off deletes them, also at the next start if a file was open in another program. The uninstaller deletes them with the rest of the owner's data.
- `Cue.exe --replay FOLDER-OR-WAV [--whole] [--threads N] [--out FILE]` plays them through a `Listener` with the same gate as live, also while Cue runs. Without `--out` the table goes into `replay.txt` beside the takes and is deleted with them. `dotnet run --project tests/Cue.Replay -c Release -- --models DIR FOLDER-OR-WAV` does the same anywhere. A .wav without a .json is a held take whose key comes up at its end.
- `--whole` also decodes all of the sound at once. Right there and wrong in the take: the listener cut badly. Wrong in both: the model does not know better.
- `--run-on 280,600,1100 --pause 64,130 --front 500,1000 --behind 320,1000` plays every take with every combination, beside the setting Cue is installed with, and prints the words and a table. A run-on of 280 is none. A `.txt` beside a `.wav` with what was really said adds a count of wrong words.
- `--hotwords "Dia/Outlook" [--hot-score N]` plays them with a beam search that listens for these names, `--beam` with the same search and no names. Only the replay can do this; live Cue uses greedy search. The head of the table says which one it was.
- The words can differ a little from one replay to the next, as they would live: which decode the last words come from depends on how fast the decodes were, and a short clip is sensitive to where it ends. So compare over all takes, and play them twice, with nothing else running.
- The tape hears 1.2 s more after Cue has its words (`Ears.Linger`), unless the next take or a failure took the microphone first; `stoppedAt` in the .json is where Cue stopped listening. So a last word that was cut off is in the file, and a listener that waits longer than the one that recorded it hears what was really said. The microphone is on for that time, and only while takes are kept. Where the recording still ends first, such a listener gets silence from there on, marked "+" for hands-free takes.

## The open microphone after an answer

`Settings.OpenMic`, off at first. For six seconds after an answer a follow-up needs no key ("and send it to Mia too", "make it shorter"). It is the same hands-free take as after a question of Cue's, only strict and quiet. The words become the next request like any others, so `RecentTalk` and `FollowUp` give them their context.

- **When** (`Conductor.Open.cs`): after a spoken request that was answered, or that Claude worked on, and that is done; and again after each follow-up. A window in which nobody spoke is the last one.
- **When not**: after a typed request; after one that the owner stopped or said no to, that failed or that paused; after a plain command such as "volume 30", which is over when it is done and often said while music plays; while Cue waits for the answer to a question, which has its own rule; when the answer is not on the stage any more, because then nothing would show that Cue listens.
- **Cue does not hear itself**: it opens 0.4 s after the end of its voice, or 0.9 s after an answer that is only shown, because of the sound that goes with it. When the voice was never heard, it does not open. A voice in the first 0.3 s of a window does not count: it is an echo, or somebody was talking already. A timer that rings closes the window before it speaks.
- **Whose voice counts** (`OpenMic`, before the `Listener`): nobody pressed a key, so the sound waits there and is not recognised, shown or kept. It goes on to the listener, from a little before the first word, when a voice begins in the window, is about as loud as the owner was in the last request, and is 8 dB above what sounded before it. The bar never gets lower through a window, or somebody further off could get in after a few. Without the voice model, or when the owner's loudness is not known (the request before gave no words, another microphone was chosen), there is no window.
- **Only my voice** (`Settings.OnlyMyVoice`, off at first): a voice that passed the loudness rule must also be near the owner's. `OwnVoice` learns from held takes only, never from what came in without a key. `Voiceprint` keeps the last 12 and averages those that agree; 4 make a voice known. `OpenMic` asks on another thread after 0.6, 1.0, 1.5 and 2.2 s of voice and when a short phrase is over, while the sound waits. When it cannot be told, loudness decides. `voice.bin` in the local folder holds the numbers, not encrypted. It and the model go when "Only my voice" does, or when neither the open microphone nor the wake word is left to use them. Not tried with a real microphone yet.
- **What that does not do**: without "Only my voice" it knows loudness, not voices. Somebody who talks as near to the laptop as the owner is taken for the owner, and so is a video as loud as that which starts in a silent window. `Safety` still asks before anything risky, and its question needs an answer that began after it. `docs/MEASUREMENTS.md` has the numbers.
- A lone "yeah", "okay" or "thanks" is nothing, unless Cue's answer had just asked something.
- Other programs are turned down only once the owner talks, so music does not dip after every answer.
- The talk key means "I am talking to you": the window becomes an ordinary take. What was said after Cue let the owner in stays; a sentence begun before that, in the quarter of a second to a second and a half in which Cue is not yet sure who talks, starts over with the key. Esc closes the window and the answer. The typing box closes it too.
- Whatever goes wrong with the microphone in a window is no message: nobody had asked for it.
- The next request counts as one after a tap (`HandsFree`), because no key was held: "Speak answers: after a tap" speaks its answer, and an open question of Cue's opens the microphone.

## Reading a window

Every read stands between the owner's words and what Cue does, so it is measured (`docs/MEASUREMENTS.md`, "Reading the screen faster"). There are two ways (`Uia.Ask`, `Uia.AskInParts`), and `Eyes.Controls` picks:

- **One question** for the whole window. The app answers it in one go, and for most windows nothing is quicker. But it is all or nothing, and a browser tests every element of the page for it, also those scrolled away.
- **In parts**: down through what is larger than what shows, and the same question for each part below that. A web page of ten screens or more is always read like this (how long it is costs one question of 5 ms). So is, for a minute, a window whose answer was late, and one of Windows' own kind that needed more than 300 ms.
- The second way starts beside a question that is 420 ms late, and not sooner: an app answers both from one thread, and together they are slower than either.
- Both list the controls in the order of the window, parents first. `Choose` needs that: what lies under a banner or a dialog is left out by it.
- The text comes from the same answer, in a window of Windows' own kind, or from the same parts, on a long page. Only a short page is asked a second time.

## The wake word

`Settings.WakeWord`, off at first. "Hey Cue" is a tap on the talk key without the key: from there it is the same hands-free take, with the same `Safety`. Nothing leaves the PC and no sound is kept.

- **Two checks** (`WakeDoor`). A small model (`PhraseSpotter`, sherpa-onnx's `KeywordSpotter`, 5.4 MB) listens to all sound for the phrase, spelled as its sounds. It is cheap and often wrong. When it speaks up, Parakeet reads the last 1.8 s, and only when the phrase is in its words too (`WakePhrase`) does Cue wake. If not, Parakeet is asked once more 0.4 s later, because the small model can speak up before the name is over. Of a phrase said alone it often makes nothing, so that second time it also gets the same sound twice in a row.
- **How Parakeet writes the name.** It does not know it: "Hey Q", "Hey Kyu", "Hickyou". `WakePhrase` has the list from the measurements. In noise it writes ordinary English instead: "Thank you", "Hate you", "Hugh". Those count only with nothing said in front of them, and only when the second look, with 0.4 s more of the sound, says them again. That is safe because the small model tells them apart: it listens for "thank you" too, as a decoy, so that the two compete. "Hey, queue up" is the same sound as the phrase and wakes.
- **The threads.** The microphone's thread only copies into a ring of fifteen seconds (`Hear`). Both models run on a thread of their own (`Work`). Places in the sound are counted in samples, and each look of Parakeet gets the same piece of the sound however late it comes, never "all there is by now". So a slow PC wakes later, at the same place, and loses no word (`WakeSpeedTests`). More than eight seconds behind, it leaves out what it did not get to. And when the sound of the phrase is gone from the ring before the checks are done, Cue does not wake: half a request is worse than none. While nothing sounds, the small model rests.
- **The same microphone goes on.** Nothing is opened anew for the take: from the end of the phrase, the sound that is there already goes to the `Listener`, and then what comes. The listener's voice gate hears the phrase first (`Prime`), or it would take a voice that is already talking for the room. And when the request follows without a pause, the first clip is read together with the phrase, which is then taken off the words (`Words`): cut out of the middle of a voice, "what time is it" lost its first word, and "open" became "you open".
- **When Cue waits for it** (`Conductor.Wake.cs`). After everything that happens the conductor asks itself again (`Mailbox.After`): no take, no dictation, no typing box, no request or routine at work, nothing said, read aloud or ringing. It disarms at once and arms 0.9 s after it became quiet, so Cue's own voice and sounds are over. While a question waits it arms anew, so "Hey Cue, yes" began after the question like any other yes. The phrase alone is no answer.
- **What the PC says about it** (`Ears.Wake.cs`): not in a call, not while the screen is locked or the PC sleeps, not while Cue is paused or its models are not loaded, not through a Bluetooth headset, because an open microphone puts that into its telephone sound. It looks again every five seconds and when one of these changes, and asks about a call once more before it wakes. While Cue waits, other programs are not turned down.
- **The phrase and then nothing** ends as a tap with no words does.
- **Only my voice**: the voice must also be near the owner's. The phrase is short, so whoever is refused is asked about again after 0.7 and 1.4 s more, when they go on talking. When it cannot be told, any voice wakes it.
- **The model** (`WakeWord`, `ModelFiles.Wake`) comes when the switch goes on and goes when it goes off. Four files from Hugging Face, or the archive from GitHub; each is checked against its hash.
- **What shows**: nothing on the stage while it waits. The menu by the clock says "Listening for “Hey Cue”", and Windows shows its microphone sign.
- **The log** gets how often the small model spoke up and was refused, and that the phrase was heard. No words.

`docs/MEASUREMENTS.md` has the numbers. Not tried with a real voice at a real microphone yet.

## Latency budget

| From | To | Target |
|---|---|---|
| key down | overlay visible, mic open | 80 ms |
| key down | screen read finished (runs while the owner talks) | 500 ms |
| key up | final words | 300 ms; with `Settings.RunOn` a word that is still being said comes on top |
| final words | instant command done | 100 ms |
| final words | first Claude step runs | 900 ms; with a head start less by the time between the pause and the end of the take |

## How a take begins and ends

- Where a take begins, ends and is cut follows from the sound alone, never from how far the decoding is. So the final words come from one clip, the same on a fast and a slow PC. After a tap, whether a silence is the end also depends on the words before it ("what's the weather in" wants more). When those are not there yet, the sound after the silence waits for them (`Listener.Waits`), for ten seconds at most. What comes in between that end and `FinishAsync` is not part of the take. This matters most after "Hey Cue" on a slow PC, when several seconds reach the listener at once.
- That clip goes from the key press (after a tap from 0.64 s before the first voice) to 128 ms after the last voice, with 0.5 s of silence in front and 0.32 s behind. Without the run-in "Close" became "Pose"; without the silence behind, last words bend.
- Each pause is decoded at once with that same clip, also while a decode for the live words still runs: that one has a thread of its own, and what it brings back too late is thrown away. When the key comes up later in the pause, the words are there already, and a cut in a long take uses them too.
- After a tap, a faint voice that was there before the owner can have begun is background. A softer owner counts from a seventh of last time's loudness on.
- A silence of five seconds or more in the middle of a take, with the key held, is in no clip: what was said before it is finished with the words of its pause, and the next clip begins 0.64 s before the voice comes back.
- After the key a take hears 0.28 s more at most, and less once the voice has paused. With `Settings.RunOn` ("Finish my word when I let go early", off at first) a word that is being said when the key comes up is heard to its first dip, 0.6 s after the key at most. Only a voice as loud as the owner was in this take, and just before the key, counts. Who was silent when the key came up waits no longer than without it. On made takes it brought back 2 words of 895 and was one word worse in one television row, so it is to be tried on the owner's own takes first.
- While the key is held in a hands-free take, no silence ends it (`IKeyEars.Held`).
- A take without words because the microphone gave no sound, or gave it too late, says so (`NoSound`). A microphone that fails with the key held is told at once (`IKeyEars.Broke`). Neither has been tried on a Windows PC yet.
- When the key and a silence end a take together, both get the same words (`TakeWords`).
- While a Bluetooth headset's microphone is open, Windows plays everything in it as a phone call. So Cue listens through the PC's own microphone, also when the chosen one is unplugged, and opens a headset's only to record, when it was chosen or is the only one. `MicLabels` knows a headset by its bus or by the name of its driver: with Intel's Bluetooth audio driver, AirPods stand on the same bus as the laptop's own microphone. The log names the microphone and says where it is.
- A microphone that was slow to open once stays prepared: opened, not recording. Only one that is built into the PC (`MicLabels.BuiltIn`). It is prepared anew after sleep. Whether Windows would show it as in use is not judged while the level meter of the settings records, because Windows keeps one entry for the whole program.
- **Where the decoding runs** (`Parakeet`, `FastCores`): eight threads, only on the fast cores, before the work of other programs. That is for a chip with two kinds of cores and at least twelve logical processors on the fast ones, so four of them are always left. With at least eight, four threads run there. Elsewhere it is four threads wherever Windows puts them, also with a little priority. Only the threads of the recogniser get this. They sleep while there is nothing to decode, and wait 0.2 ms at most in a busy loop (`Native.Patient`).
- While takes are kept, the tape and the microphone stop 1.2 s after the listener has all its sound, also when the recogniser is not done by then.

## A head start

`Settings.HeadStart` ("Start before I finish", on at first). In a pause the words are known before it is certain that they were the last ones: after a tap about 0.6 s before the take ends, with the key held as long before as the owner waits to let go. Claude is asked then.

- `Listener.Settled` tells the words of a pause: exactly what the take would end with. `Ears` repairs the names in them as it does at the end (`IEarlyEars`). It is a pause from 128 ms of silence on, so a breath in the middle of a sentence is one too.
- `Conductor.Ahead.cs` begins a `Run` with them as it would at the end, but this one is not the active request. It looks at the screen, chooses the model and reads Claude's lines. Its gate is closed, so no step runs, and what does not come to the gate waits in `Run.Later` or `Job.SureAsync` (`Runner.Ahead.cs`).
- It becomes the request only when the take ends with the same words, within 5 s, and what is in front is still what Claude was told about: `Aim.Same`, and for "this" and "here" also what lies under the pointer. From then on nothing tells it from any other request but its earlier first step.
- Everything else drops it: more words, Esc, a second tap, the typing box, a changed screen, a "stop" or a "yes". The next request waits until it has given its Claude process back, so that it finds that one and loads no other.
- Nothing is begun beside a request, a routine or an open question, in a dictation, in an open microphone before the owner was let in, or for words that are no new request: also not for "faster" to what is read, "snooze" to what rings, and "undo that" for what was just dictated or set. A plain command and a misheard name wait for the end, and so does Opus.
- Two in one take at most, and none after one that went to Sonnet: that one costs 13 times as much. A dropped one counts in the ledger as what was used, not as a request (`IEarlyTalk`).
- The log says "head start dropped after N ms", or "ahead by N ms" at the end of a request's line. In the tests, with a Claude that needs 600 ms, the first step comes 0 ms after the end of a tapped take instead of 600, and 300 ms after a held one whose key comes up 300 ms after the words are known. How often a head start is of use with a real voice and a real Claude has not been measured yet.

## Dictation

`Settings.DictateKeys`. A take like any other (`Conductor.Dictate.cs`), but no screen is read, no Claude process is loaded (but for tidying, below), and nothing goes into `RecentTalk`.

- `DictatedText.From` makes the text and the line breaks. `DictatedText.Fit` fits it to the characters before the cursor; when they are not known, nothing changes.
- `HeardText` has taken "um" and "the the" out of every take before. `Fumbles` takes out the rest for a dictation: "er" in small letters, and doubles from a list of small words ("we we", "was was"), unless they can be meant ("I told you you should", "it was, was it"). A word that is not on the list may be doubled.
- `SpokenMarks` turns "comma" into a comma. The recogniser writes a spoken mark as a word nearly always, with or without commas of its own around it (made voices, seven of them: `docs/MEASUREMENTS.md`). A sign is written only where the word cannot be a noun: no "a" or "the" before it, no other mark beside it, and a quote only as a pair. "Period" needs a word before it that no period is named after, "colon" something that announces a list, and "dash" is left alone. Whoever adds a rule tries it on both lists in `CleanDictationTests`.
- `Dictation` writes with `Step.Write { Dictated = true }`. What does not go in goes on the clipboard, except at a password field.
- "Scratch that" as the whole take is no text (`LastDictated`, `Step.TakeBack`). `Hands` says with `StepResult.Wrote` what a dictation left and where, or nothing for a terminal, a password field and a page that draws its text. Then even an older piece cannot be taken back, because it is not the last one. Five pieces, five minutes, in memory only; "forget what you did" clears them. With the talk key "undo that", "scratch that" and "take that back" mean the piece for a minute, as long as no request came after it (`Conductor.TakesBack`): otherwise a timer or a text from before would go in its place.
- The piece is taken back by selecting it from the cursor backwards, comparing what is selected letter by letter, and one Backspace. Not one Backspace for each letter: an editor that closes brackets or corrects words has another number of them, and the rest would come out of the owner's own text. `FieldText.Reach` finds the length, because programs count a line break or an emoji in their own ways. When anything is different nothing is pressed. Text that was selected when the piece was dictated comes back. Not tried in real programs yet.
- "Never mind" is also what people write to each other: with nothing dictated in the last five minutes it is written.
- `Settings.DictateTidy` (off at first): one quick turn between the last word and the cursor (`Conductor.Tidy.cs`), asked as `RoutineWords.Question` is, in a conversation of its own that carries nothing out. The dictated words are marked as data, and the real lock is `TidyWords.Answer`: only the asked form counts, with the same line breaks, between half and one and a quarter of the heard words, about one new word in six, no new number, no new list or bold type, and a text that says "not" still has to. Everything else is thrown away in favour of the heard words, and so is an answer after 2.5 s. Nothing is said about either; the log has a line ("tidy"). Up to six words, more than 1,500 letters, and text that `AddressRules.Masked` would change skip the turn. Claude is asked before the hands look at the field, so words that were dictated into a password field by mistake may have been sent, when there are seven or more of them. The ratios were tried on made answers, not on real Claude.
- Dictating counts as typing: a request that has the PC stops, one that thinks goes on. The press of a number does neither: "two" and then the dictation key means the field with the two on it, so the press goes first, and the words after it. Not while Cue asks something or its box is open.
- Dictated words are thrown away only by Esc and the typing key. The talk key waits for them.
- `NameRepair` runs here too, so "open cloud" may be written "Open Claude". Whether Office shows its key tips while Alt is held has not been tried on a Windows PC yet.

## What was heard wrong

- `HeardText` repairs only what is surely wrong. "At 5.30" becomes a time next to words about a day or an appointment; otherwise it stays, because Claude understands it anyway.
- `Router.Clicks` clicks a control by its name: only when the whole list of controls is known, exactly one has that name, and a kind that was said ("button", "tab") fits. When the step waits for a newer look at the screen, the words are read again on that one. `Router.Keys` knows one key or one combination by name. Both make the step Claude would write, and `Safety` judges it the same way (`InstantSafetyTests` compares the two).
- `Router.Shortcuts` has the keys that depend on the program in front, and "open Spotify and Notion". `Router.Phrases` has more words for what older rules do. They come after the older rules, so no phrase changes its meaning.
- `WorldClock`, `Units` and `Dates` answer from tables, and give null for whatever means two things: "the US", "a ton", "72 degrees", Easter. `WeatherAnswer` reads a sentence out of the lines of `WeatherText`; when they do not say it for sure, Claude goes on with the same forecast.
- `Router.Misheard` looks at a whole command whose name fits no window and no app. `NearSound` finds the one app that is near; two are no answer. Only an open window can be closed or moved. Never when the word is an app, a scene, a site, a folder, or a document or tab in sight, and nowhere else in a sentence. "Go to" and "show me" are left out: a place in a page follows them.
- After a yes to "Did you mean Dia?" the request goes on with the right name (`Run.Means`) on a new read of the screen. `NameBook` (`names.json`) keeps the pair. From two yeses on nobody is asked, also for a typed request. A no holds until Cue starts again and removes the pair.
- A correction in the typing box teaches a word (`LearnedWords`, `Conductor.Learn.cs`), on the mailbox and after the corrected request has begun. The two lines are compared word by word; one or two heard words that became one new word give a candidate. It counts only if `OwnWords.Fix` with that word really brings the misheard line nearer to the corrected one, so a word that would not help is not on the list. Ordinary words, apps (`NameBook` has those), words with digits, a line that `AddressRules.Masked` would change, more than two new words, and a line in which more than a quarter of the words are different besides teach nothing. It goes into `Settings.Words` through `Conductor.ChangeSettings`, which is what the settings window uses. "Forget what you did" leaves the list alone: it is a setting, and the page shows it.
- `NearSound.Seen` lists what the recogniser wrote for names it does not know. Add only what was really seen.
- "My browser" (`Router.Role`) is a window: the browser in front or last used. Closing is left to Claude when there is a choice. A site installed as an app (`OpenWindow.WebApp`) is no browser. For that each browser window is asked for its app id at every read; what this costs is not measured.

## Finding the best sound

- `SoundCheck` records each sentence in all three `Settings.MicMode`s at once where the driver allows it, and otherwise one after another with the same sentences, each time another sound first.
- Every recording goes through a `Listener` as a held request does. `WordScore` counts wrong words; capitals, signs and the way numbers are written do not count.
- `SoundVerdict` proposes a change only from two words' difference on, because single words come and go by chance. A tie keeps what there is.
- `CheckMicrophone` has a `Mic` for each sound. The sound is in memory only, until its sentence is recognised. The log gets counts, never words. Not tried on a Windows PC yet: on a driver that allows only one stream, the microphone that stays prepared between takes could make a sound look unavailable.

## Projects and folders

| Folder | Namespace | What |
|---|---|---|
| `src/Cue.Core/Contracts` | `Cue.Core` | Shared records and interfaces, `Settings`, `SettingsFile` and `SettingsKeeper`. Changing them affects everyone: add, do not rename. |
| `src/Cue.Core/Language` | `Cue.Core.Language` | `StepParser`, `StepReader : IStepReader`, `KeyNames`, `Prompt : IPrompt`, `Safety : ISafety`, `PowerRules`, and what is taught only when the words ask for it: `ShowMe`, `Pointing`, `HandHints`, `SwitchWords` |
| `src/Cue.Core/Claude` | `Cue.Core.Claude` | `ClaudeBrain : IBrain`, `ClaudeProcess`, `ClaudeLocator`, `SelfTest`, `VersionWatch`, `UsageLedger`, `TierPolicy : ITierPolicy` |
| `src/Cue.Core/Api` | `Cue.Core.Api` | `BrainSwitch : IBrain` (which way), `ApiBrain : IBrain`, `ApiTalk`, `ApiTurn`, `ApiReader`, `ApiSearch`, `ApiConnection`, `ApiFailure`, `ApiModel`, `Prices`, `ApiKeyFile` |
| `src/Cue.Core/Session` | `Cue.Core.Session` | `Conductor`, `Runner`, `Rounds`, `Router`, `Timers`, `TimerDesk`, `Rings`, `RoutineBook`, `ScheduleWords`, `ScheduleTimes`, `FactBook`, `NameBook`, `RecentTalk`, `FollowUp`, `RequestLines`, `LearnedWords`, `Dictation`, `LastDictated`, `TidyWords`, `OldText`, `SmallFile`, `SideBySide`, `LentPointer` |
| `src/Cue.Core/Notes` | `Cue.Core.Notes` | Quick notes: `NoteWords`, `Vaults`, `NoteFile`, `NoteBook` |
| `src/Cue.Core/Pc` | `Cue.Core.Pc` | What `Shell`, `Hands` and the start decide without Windows: names of apps and sites, `SystemWord`, `SwitchPage`, `PasteWatch`, `CopyWatch`, `ClipboardKeep`, `Builds`, `StartupEntry` |
| `src/Cue.Core/Sight` | `Cue.Core.Sight` | Text recognition without Windows: `Thin` (which window needs it), `Recognised` (which lines count, and is one still there). `PointerRest` and `PointerSpot`: what the owner points at. `ScreenPrint`: which of 640 parts of a window changed; what Cue draws over it is no change |
| `src/Cue.Core/Voice` | `Cue.Core.Voice` | What needs no Windows: `KeyWatch` (what a key press means), `KeyWait` (keys that wait for the typing box), `Listener` (a take, decoded while it comes in), `FastSets` (which processors the recogniser stays on), `MicPace` (whether the microphone stays prepared between takes), `MicLabels` (whether it is a Bluetooth headset's or built in), `NameRepair` (misheard app names), `OwnWords` (the owner's own words, put right anywhere), `TakeTape` and `TakeStore` (kept takes), `Replay` (plays them again), `HeardText` and `NearSound` (what was heard wrong), `TakeWords` (the words of a take, once), `OpenMic`, `OwnVoice` and `Voiceprint` (who may speak without the key), `WakeDoor`, `WakePhrase` and `WakeWord` (the wake word: its sound, its words, its model), `SoundCheck` (which sound of the microphone is understood best), `DictatedText`, `SpokenText` (what a voice should say), `ReadWords`, `MainText`, `ReadingText` and `Narrator` (reading aloud), `WayBack` (other programs' volume) |
| `src/Cue.Core/Scenes` | `Cue.Core.Scenes` | `SceneStore`, `SceneDirector`, `SceneBounds`, `MoodKeeper`, `MoodChange`, `Namesakes`, `TabPages`, `OneWindow`, `PrivateWords`, `SlotMath` |
| `src/Cue.Core/Look` | `Cue.Core.Look` | The orb without WPF: `OrbField` (240 dots and where they go), `OrbPaint` (dots to pixels), `OrbBody` (its glass and the ring), `OrbBeat` (even steps from uneven wake-ups). The dots are equal to the approved drawing, which `tests/Cue.Core.Tests/Look` keeps. The glass: `GlassTone` (what keeps it readable), `GlassLine` (its outline), `GlassWay` (whether Windows blurs or Cue), `StageCover` (where on the screen the overlay draws). The ring: `RingSpot`, `Tracer`, `Tracing`, `Outline`. Cue's pointer: `PointerSpot`, `Flight`, `PointerMotion` |
| `src/Cue.App/Screen` | `Cue.App.Screen` | `Eyes : IEyes` (UI Automation, capture), `Workplace` (the window a job stays in), `Awake`, `PointerWatch` |
| `src/Cue.App/Input` | `Cue.App.Input` | `Hands : IHands`, `Paster`, `Posted` (clicks as messages), `Sender` (real input), `Owner` (what their own hands do) |
| `src/Cue.App/Pc` | `Cue.App.Pc` | `Shell : IShell` (apps, windows, files, sound, PowerShell, weather), `SettingsSwitch`, `OutputSwitch`, `Power` |
| `src/Cue.App/Voice` | `Cue.App.Voice` | `Keys : IKeys`, `Ears : IEars`, `Mouth : IVoiceOut`, `OtherSound` (turns other programs down meanwhile), `CheckMicrophone`, `CallWatch`, `SpeechModels`, `Engines.cs` (the models) and `FastCores` (their threads), `PhraseSpotter` and `WakeSource` (the wake word's small model) |
| `src/Cue.App/Staging` | `Cue.App.Staging` | `SceneHost : ISceneHost`, `TabAddresses` |
| `src/Cue.App/Ui` | `Cue.App.Ui` | `Stage : IStage, IAsker`, `Ring`, `CuePointer : IPointer`, `Lens` (the window in which Windows blends the glass and the orb is drawn), settings, welcome, tray |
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
- A scene is known by the windows it was opened with (`SceneBounds`), not by what joined since. A few new windows join by themselves. When most of what is open is other work, nothing joins or leaves.
  With none of its windows left for half an hour, or all minimised for two hours, the visit ends without a word and the scene stays as it was. After a night it ends sooner, and nothing joins unasked.
- The `.bak` is the scene as it was when it was opened, however often Cue wrote it since. "Bring back the old version" takes that one.
- `MoodKeeper` writes down what was there before a mood changes it. `MoodChange` decides what goes back: only what is still as the mood left it. Claude's prompt says nothing of this: what a scene does to sound and dark mode, and its old version, are plain commands only.
- A missing file is replaced only when exactly one lately opened file has its name, and the owner is told (`Namesakes`).

## The clipboard

Ctrl+V only puts keys into a queue; a busy app comes to them seconds later. So each paste has a thread that looks after the clipboard until the keys can no longer be on their way.

- `PasteWatch` decides that, `CopyWatch` does the same for the copy that reads a selection, and `ClipboardKeep` says whether the owner's clipboard can be given back. `Paster` only tells them what Windows does. None of it has run on a Windows PC yet.
- Before Cue types a text that was not taken, the clipboard offers nothing, so a late paste brings nothing. Only one trip has the clipboard at a time: other code asks `Paster.FreeAsync` or `Paster.Rest` first.
- What is left: a page that is stuck for longer than 6 s, or an app that hangs for over two minutes, can still paste the old clipboard, and the Win+V history may keep a selection that Cue read.
- `WayBack` does the same kind of thing for sound. It gives other programs their volume back: each on its own, again after a failure, and later for a program or headphones that were away. It touches only a volume that is still the one Cue set.

Right before a click or a drag Cue looks once more at what lies under the point (`StillUnder` in `Hands`, the last thing before the click): a notification never comes to the front.

## Switches, sound output and power

- `SystemWord` is the one spelling of what stands after `system`: `wifi off`, `bluetooth` (how is it?), `output Jabra`, `shutdown`. `Router.Switches.cs` knows the plain words. `SwitchWords` tells Claude of the ones that fit, in the first turn of a request that mentions them. Every other request reads what it always read. Its tests are two lists.
- Wi-Fi and Bluetooth go through `Windows.Devices.Radios`. A failure is said and not handed to Claude, who cannot be reached without internet.
- Airplane mode, night light and do not disturb have no documented way. `SettingsSwitch` presses the switch in Settings once, and only what it then sees counts as done. `SwitchPage` picks it by its exact name, because "Schedule night light" stands beside it.
- `OutputSwitch` holds the only undocumented call, `IPolicyConfig`.
- `PowerRules`: restarting and the like need the owner's own words and a question. `Power` then waits ten seconds and forces nothing. `IShell.CallOff` is what "stop" and Esc call.
- None of it has run on a Windows PC yet. The page addresses and switch names in `SwitchPage` are from memory: look at them first when a switch is not found.

## Files that must not get lost

- `SmallFile` reads and writes every small file: beside the old one, down to the disk, then in its place. The version before stays as `.bak`, unless it is broken itself. So `facts.json.bak` still holds a forgotten fact until the next change.
- Could not be read is not the same as empty. Such a file is read again before the first write, and joined with what changed meanwhile.
- `SettingsFile` reads settings one field at a time. The rule for a field stands on it in `Settings` (`OneOf`, `Within`, `Keys`, `Needed`, `Cautious`): a new choice has to be added there, and a new kind of key to `KeySpec`, or it is put back at the next start. A field this version does not know is kept in `Unknown` and saved again.
- What is asked about is six fields, `askPayments` to `askAnything`. A value that makes no sense there means asking, whatever the default is. A file that has none of them is from an older Cue, and its `askFirst` says Careful or Full access. `askFirst` is still written, true as soon as anything is asked about, so an older version is at least as strict. When it is true beside six times no, it was switched on in an older version since, and Cue is careful again.
- `SettingsKeeper` holds the settings in force, and the changes made while the file could not be read.
- `Builds` decides what a Cue that was just started does: start, replace, or knock. Only a newer version replaces the installed one.
- `StartupEntry` reads what Windows says about starting Cue. The saved switch follows it (not tried on a Windows PC yet).

## What keeps a hostile page or mail harmless

- Text from the screen reaches Claude as marked data. Whatever Claude answers can only be one of the steps, and `Safety` judges each step right before it runs, in code.
- Claude Code reads a file into the conversation when a message contains `@path`, and Cue's messages contain the screen. Two locks, each tested alone, stop that: a switch in `ClaudeEnvironment` and rules that deny reading (`docs/MEASUREMENTS.md`).
- Claude Code runs without tools of its own, without the owner's MCP servers, hooks, settings and `CLAUDE.md`. Only the process that searches the web has the search tool. It cannot act, and what it finds reaches the acting conversation as untrusted text.
- What Cue asks about is a set of `Kinds`: paying, sending, deleting, running, security, and everything else (`Settings.Asks`, one switch each in the file). The set is the only truth. The levels on the settings page (`Levels`: Full access, Payments and sending, Careful, Ask every time) are names for four of its 64 values and "Custom" for the others, and nothing but that page knows them.
  - A question cannot be made without its kinds: `Verdict` has three factories and no public constructor. A step can be of several, and one that is on is enough. No kind, or one that nobody knows, is always asked about.
  - In `Safety` every question goes through `Wants` (`Safety.Kinds.cs`). A rule whose question is not wanted decides nothing and the next one has its turn, so a payment does not hide behind a question about programs that is switched off. Whoever adds a rule returns only when `Wants` gave a question. `KindsTests` tries the steps of the two long lists with all 32 sets.
  - Where a name says little, what weighs most counts too: "Submit" and "Confirm" are payments on a page of a bank, beside a total, a card field or a button that buys, or when nobody has read the page (`Paying`). "Confirm" and "Accept" alone may be a payment, a message or a permission. What a window says that asks "Are you sure?" is sorted by its words (`Dialogs.KindsOf`), and when they say nothing, or are not English, it is of every kind. A flight that is cancelled is gone and costs money; a restart belongs to deleting, because what is open is lost; a command that pushes, deletes or reads a private file is that as well as a command.
  - "Everything else" (`Kinds.Rest`) is no rule of `Safety` but one question of the runner (`Runner.GoAhead.cs`), before the first step that `Safety.Changes`. That list names the steps that only look, so a new step asks until somebody has thought about it. The yes belongs to the request (`Run.GoAhead`): it goes along when words are added, with "keep going", and through the steps of a routine, whose name the question then says. A yes to a risky first step takes its place in that run. Not asked: what the router does at once, because the owner said the step itself, dictation, and "put it back".
  - "Careful" asks exactly where the one switch "Ask first" of older versions did. `asked-before.txt` holds what those rules said, and `AskedBeforeTests` compares.
  - Off is off for the question only. `Refuse` does not know the settings, and Claude is told where Cue asks and where it has to hold back itself (`PromptText.Risk`; the texts for the sets in between were not tried with real Claude yet).
- A yes from the owner holds for exactly what was shown, on the same page, once. There are three exceptions, and each question says so ("I ask once for this page", "I won't ask again for this button during this job", "I ask once for this request"): text from another window that goes into an unknown site, the Submit button of a job with many items (`Safety.Repeat.cs`, decided by the owner), and the one question of "Everything else".
  - The Submit button needs the owner's own words to be about several items, and to say nothing of paying, ordering, deleting, sending, signing, applying, rights and the like. The promise is made once in a job, and only when something was typed, chosen or ticked on the page. After it a click on that button is silent only if something was filled in there since the last one, and it is not what was submitted before. A search or filter field, "Select all", an entry of a list, text at a cursor that nobody can see and text that ended with Enter are no filling in; `go`, a reload and a deletion take it back. A click that missed uses nothing up; one that the app never answered does.
  - The yes is for the form the owner saw and not for a place (`FormSeen.cs`). Site, path, title without numbers, and every part of the query have to be the same; a new part of the query may not name an action or a record. No field, box, drop-down or button may be new, no drop-down or box may show what neither the form showed before nor Cue chose. A new line of text may hold only numbers, whole values that Cue entered itself, the initials beside them, words that stood there before, and the few with which a form says that it saved something ("Ana Ruiz was added"). A value that is itself about money, deletion, sending, rights or consent is not taken out of the line, and a line in which such a word is left always asks: so does a person called Grant or Bill, once the page shows the name. The one exception are "Edit", "Delete" and the like in the row of a record that Cue entered, when a button or link has that very name: they cost one more question, and the next rows none. Whatever else is new asks again, and the question says that the page has changed. That yes takes in what was new, unless it was one of those words: such a page is asked about every time. In a program the window takes the place of the address.
  - Not noticed: a number that changes alone ("Step 1" and "Step 2" are the same title; the fields of the next step ask), what a page puts into a text field by itself, a new link, picture or list entry whose words are not in the page's text, and a page that looks the same and does something else.
  - It is only for buttons that hand in a data form: "Submit", "Submit and add another". Never for buying, paying, sending ("Send request" too), posting, deleting, installing, signing, signing out, sharing, allowing, calling or anything about security, and not when the title, a box, or what is chosen in the form names one of these. Never on the page of a bank or payment service, in account settings, a mail, a chat or a password app, beside a password or card field or a total, or where the page says that something costs money or cannot be undone. Never when the page's words could not be read or two buttons share the name. Never for Enter or another key, a place in a picture, or a command.
- A spoken yes only counts when the owner began to talk after the question was there. An "okay" that began while a timer rang is never a yes to a risky question, and a yes to a question of Claude's is no yes to a "Yes" button on something risky.
- What was saved earlier or only pointed at is no yes either: each step of a routine is judged as a new request, and the pointer resting on "Pay" allows nothing. What runs on a schedule is judged the same way, and Enter is no yes to its questions. Only the one question of "Everything else" is asked once for a routine, when it is run.
- Restarting, shutting down, signing out and hibernating need the owner's own words about it (`PowerRules`). A page that says "restart your PC" gets nothing, not even a question. Wi-Fi off and airplane mode on need the owner's words about them too. Where no question follows (deleting is not asked about), a word that could mean it is not enough: "turn off the music" leads to a question at the most, and without one the words have to be plain ("restart") or speak of the PC. The ten seconds to call it off always hold.
- "Sell" asks everywhere. Trade, Swap, Convert and Exchange ask on a money site, or on a page that shows words such as "You pay" or "Slippage".
- A Delete after rows were chosen with Shift, Ctrl+A or a typed letter says "what is selected" and counts them rightly. A hover on a risky menu entry followed by Enter asks.
- The tip of a button, a text that is read aloud and the lines of a daily note are text like any other from the screen: spoken or shown, never followed.
- A button called "Yes", "OK" or "Continue" says nothing, so the words of its window decide. `Safety.NeedsText` tells the runner when they have to be read (about a tenth of a second).
- `Safety` keeps what Claude was given for the request (windows, files, command output, the clipboard, facts). An address, or text typed into an unknown page, that repeats some of it is refused or asked about.
- PowerShell runs without a question only when `ShellReader` can read every part of it and every command in it only looks. Programs under the Windows folder that end the session or change the system ask, and so do commands that name another host (`-co`, `-c`, `-s`, `Win32_PingStatus`). A wildcard in a file name does not step round the list of private files. `git -C FOLDER` is silent only in a usual work folder under the owner's home or one the owner named, never in Downloads or on the desktop. One gap is left: `git status` typed into a terminal that is already inside a downloaded folder.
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
- No telemetry, the SDK's included. Cue talks to Claude Code or, with the owner's key, to `api.anthropic.com`, to Open-Meteo (weather), and to GitHub or Hugging Face to download speech and voice models. Nothing else.
- Code adapted from another project keeps a one-line credit at the top of the file and an entry in `NOTICES.md`.

## Browsers

Scenes, plain commands and the safety rules each keep a list of browsers; `BrowserListsTests` fails when one that scenes know is missing in another.

- The addresses of tabs that are not in front come from the browser's own list of visited pages, read-only and on this PC (`TabAddresses`; which visit is which tab: `TabPages`). A name that fits two different pages of the same 30 days fits none, and the scene says how many tabs are missing, in Chrome and Edge too. Only the names of open tabs and the address of the page in front are looked up; for Dia, all pages of the last 30 days are. The newest visits in Firefox's list can lag.
- Dia gives its tabs short names. One counts when it fits exactly one page of the last 30 days: its title, the start of it, a part between separators, or the site's name. So "GitHub" is lost when two GitHub pages were visited lately.
- A browser installed as a package (Dia) is known by its app id and started by its alias (`PackagedBrowsers`, `PackagedAlias`), because Windows names a helper as the program that opens web pages.
- How Dia marks a private window is not known. So when the page in front is not in the list of visited pages, nothing of the window goes into a scene. A page opened a few seconds ago can be missing for that reason.
- Dia puts every page into the window it has (`OneWindow`). A scene opens only what is not open there and moves that window. Tabs from before are left out of the scene until the owner works in one or says "save this". A tab that Cue cannot identify may open twice.
- Private windows are known by the browsers' own words in many languages (`PrivateWords`), written from memory. A false alarm only leaves a page out.
- `Cue.exe --outline dia.exe FILE` writes down how a browser's window is built, to teach Cue one it has not met: kinds, classes, places and lengths, never a page's name, address or text. For Dia it also says whether the history was found, whether the names fit and whether a front tab is marked: the first thing to run on the owner's PC, where scenes with Dia have not been tried yet.
