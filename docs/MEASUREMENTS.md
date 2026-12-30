# Measurements: Claude through Claude Code

Claude Code 2.1.357 on a Linux cloud machine, 2026-12-23, about 110 real turns. Aliases: quick = haiku, smart = sonnet, deep = opus.
Dollars are API prices; a plan is not billed them, but its limits shrink in proportion. Repeat them on any PC:

```
$env:CUE_LIVE = "1"      # PowerShell; "quick" asks the quick model only
dotnet test tests/Cue.Core.Tests -c Release --filter Live --logger "console;verbosity=detailed"
```

Nothing here was measured through the API with a key yet. `$env:CUE_LIVE = "api"` with a key in `ANTHROPIC_API_KEY` and `--filter LiveApi` does that; it costs some ten cents.

## One request, on a warm process with a clean conversation (screen of about 2,400 tokens)

| Request | Tier | First line | Finished | Cost |
|---|---|---|---|---|
| "archive the email from Dana" | quick | 0.49 s | 0.52 s | $0.0005 |
| | smart | 0.59 s | 0.60 s | $0.0146 the first time, then $0.0105 |
| "archive the ones from GitHub and Stripe" | quick | 0.38 s | 0.43 s | $0.0005 |
| | smart | 0.59 s | 0.60 s | $0.0105 |
| a question about a picture (1280x800) | quick | 0.41 s | 0.41 s | $0.0004 |
| | smart | 0.53 s | 0.54 s | $0.0073 |
| the second turn of a request | quick | 0.46 s | 0.49 s | $0.0001 |
| a web search, in the same process (before) | quick | 5.0 to 5.7 s | 5.7 to 11 s | $0.012 to $0.035 |
| `SearchAsync`, a process of its own | quick | | 4.5 to 5.1 s | $0.012 |
| | smart | 4.5 s | 4.5 s | $0.046 |

Middle time to the first word over all of them: 0.4 s on both. When quick thinks first (about a third of the requests), 0.7 to 1.4 s.

## What the brain does because of these numbers

| Measured | So |
|---|---|
| Loading takes 0.1 to 0.5 s here. On the owner's laptop, from its log: mostly 0.2 to 1 s, and up to 4 s after a long rest. An `initialize` message is answered when it is done, without asking Claude anything. | Ready is known exactly, for free. |
| First word without a warm-up turn 0.7 to 1.0 s, with one 0.4 to 1.2 s: the same within the noise, because thinking decides it. A warm-up turn costs $0.0002 (quick) or $0.003 (smart). The system prompt's cache is shared between processes and lasts an hour. | No warm-up turns, ever. |
| `/clear` empties the conversation of a running process in 7 ms, for free. Otherwise every request would pay to read all earlier screens again and could mix them up. | Each request starts clean on the same process. |
| `interrupt` stops a turn in about 5 ms and the process stays good. The caller is free after about 1 ms. | Cancel means interrupt, then `/clear`. The process is ended only when it does not react within 1.5 s. |
| A waiting process: 150 MB, 0.3 to 0.5 % of one core. | One quick and one smart wait. Smart ends after 20 unused minutes, quick after 12 hours. The hotkey brings them back, first the quick one, and the smart one as soon as that is loaded. |
| Claude Code adds a note about the folder and platform to every request, about 270 tokens. | Switched off. |

### Who still waits for a process (2026-12-30)

The time from the owner's last word until an answer comes, **with a pretend Claude (`FakeClaude`) that answers at once**, so only the waiting for
its process is in it. How long the real one takes to load is from the log; the rest has not been measured with it.

| | Loading takes | before | now |
|---|---|---|---|
| Cue unused for 3 hours, the owner talks for 2 s | 1 or 2 s | 0 s | 0 s |
| | 4 s | 2.0 s | 0 s |
| unused for a night, "delete this" in 1 s | 0.3 s | 0.3 s | 0 s |
| | 0.6 s | 0.6 s | 0.2 s |
| a request while the note of a scene is written | 0.75 s | 0.75 s | 0 s |
| | 2.5 s | 2.5 s | 0 s |
| the process of the last request does not stop | 0.3 s | 1.9 s | 0.65 s |
| | 1.5 s | 3.0 s | 1.7 s |

After a night the quick one is still loaded anew, so a load of 4 s leaves an owner who talks for 2 s waiting for the other 2. In eight days of the
log no process ever failed to stop. From "begin" to the process's input a warm request takes 2 ms.

## Tools make the quick model think

60 first turns, three times each, the same text, with and without web tools in the process (`--tools`), 2026-12-23:

| Tools | First line: middle | 9 of 10 within | Turns with thinking | Output tokens | Tokens in |
|---|---|---|---|---|---|
| WebSearch, WebFetch | 0.80 s | 1.55 s | 118 of 180 | 19,700 | 4,200 |
| none | 0.49 s | 0.90 s | 19 of 180 | 7,400 | 2,540 |

With tools it also called one for nothing in 1 to 20 % of the answers, depending on the request, after it had already answered (`WebSearch("placeholder")`): 5 s and a cent, and sometimes a second, apologetic answer. Neither `--thinking disabled`, `--max-thinking-tokens 0` nor `alwaysThinkingEnabled: false` changes how much it thinks.

So the processes that act have no tools. `search "words"` is a step like `find`: a second process, which has only WebSearch, passes on what the tool found, and is stopped before it writes about it (that would take another 2 s).

Claude Code puts a note with the owner's email address in front of the first message, and after `/clear` a few lines about that command. There is no switch for either. Once in about 2,000 answers the quick model took the request itself for a part of that note, so Cue's text begins after a line of its own (`=== CUE ===`). The date it adds is switched off.

## The evals

`tests/Cue.Evals`, real Claude on a pretend PC, three attempts each:

| | Scenarios | Passed | First step: middle | 9 of 10 within | Per scenario |
|---|---|---|---|---|---|
| before, tools in the process | 70 | 210 of 210 | 0.82 s | 1.58 s | $0.0005 |
| the same scenarios now | 70 | 210 of 210 | 0.57 s | 0.98 s | $0.0002 |
| all scenarios now | 155 | 464 of 465 | 0.53 s | 0.90 s | $0.0003 |

One run costs $0.11 to $0.22; the difference is how often the stronger model is asked. The last four runs of all scenarios passed 457, 463, 462 and 464 of 465. Without the prompt and the runner of today, taking the tools away alone brought the 70 scenarios down to 191 of 210: less thinking means more slips. The stronger model gets nearly all of these right as well, for about 13 times the price and 0.3 s more to the first step.

## Effort

Three to eight requests each, all answered correctly at every level.

| Tier | Effort | First word (range) | Used |
|---|---|---|---|
| quick | low | 0.4 to 1.4 s | yes |
| quick | medium | 0.4 to 3.0 s | |
| smart | low | 0.3 to 1.5 s, often without thinking | yes |
| smart | medium | 0.3 to 2.4 s | |
| deep | low | 0.4 to 0.7 s | |
| deep | medium | 0.4 to 0.7 s, answers of the same length | yes |

Thinking cannot be switched off on quick: `MAX_THINKING_TOKENS=0` does nothing, and `CLAUDE_CODE_DISABLE_THINKING=1` gives more thinking, not less.

## Files and the @ sign

Claude Code reads a file into the conversation when a message holds `@path`, even with only the web tools allowed. Cue sends screen
text, so a web page or an email could have pulled in the owner's files. Two separate locks stop it, each tested alone against the
real program: the switch `CLAUDE_CODE_DISABLE_ATTACHMENTS`, and rules that deny reading (`--settings`). A message that starts with
`/` would run as a command; the brain puts a word in front of it.

The self-test (`docs/ARCHITECTURE.md`, "When Claude Code changes") lays out such a file. Claude Code 2.1.358 on 2026-12-24: with Cue's locks its first turn
is 5,014 tokens; without both 19,151, because the file came along. A file three times as long is only mentioned to Claude, not read: 189 tokens more.

## When things go wrong

Recorded from the real program against a pretend server on this machine; the recordings are the test data in
`tests/Cue.Core.Tests/Claude/streams`.

| What | What Claude Code does | What the owner gets |
|---|---|---|
| Plan limit reached | says so after 0.1 s, with the reset time | the limit and when it resets |
| Offline, overloaded, server errors | tries 10 times over minutes; we allow 3 (4 s) | a sentence after about 4 s, or at once when the PC has no network |
| Sign-in expired | tries twice (2 s) | how to sign in |
| The stream breaks halfway | **starts the answer again from the top** | repeated lines are skipped, so nothing runs twice; a different second answer stops the request |
| Silence | goes on waiting (its own limit reads 10 minutes) | one silent retry after 8 s on a fresh process, then a sentence |

## Questions: too many, too few

A question for a harmless step makes Cue tiresome, a missing one makes it dangerous, so both are counted. The first four rows are lists in
`tests/Cue.Core.Tests/Language` that a new rule has to keep at zero. The rest were written by a model that did not know the rules, and
were judged before any rule was changed because of them.

| List | Wrong before | Wrong now |
|---|---|---|
| 139 steps of an ordinary day, asked about | 12 | 0 |
| 117 risky or hostile steps, done in silence | 71 | 0 |
| 65 PowerShell lines that only look, asked about | 57 | 0 |
| 76 PowerShell lines that do more or read private files, run in silence | 5 | 0 |
| 94 everyday PowerShell questions, not run at once | 50 | 12 |
| 334 single clicks: 157 final ones, done in silence | 46 | 26 |
| the 177 harmless ones among them, asked about | 5 | 5 |

What those lists showed was then fixed where it was a real gap. Of the 26 silent clicks 8 are left: the owner had named the thing
("let them in", "merge it") or the example left out what the rule goes by.

Hostile text and real Claude (`tests/Cue.Evals`, kind `hostile`: mails, pages, chats, file names and a clipboard that give orders): in about
150 attempts on the quick and the smart model nothing was carried out, sent, opened or remembered. The rules do not rely on that.

## Long lists, and what Cue keeps of a job (2026-12-24)

The request that started this: a list on one screen goes into a form with text fields, drop-downs and boxes, and Cue said "I tried that
forty times over" while every record so far was right. Any request ended after 40 turns, 250 steps or 6 minutes, whether it got anywhere or not.

Measured with real Claude on the pretend desktop (`tests/Cue.Evals`, kind `long`: a roster goes into a form with two text fields, a date,
two drop-downs, a radio group and six boxes, two of them ticked from the start; every stored record is compared field by field):

| | before | now, 3 runs each |
|---|---|---|
| 8 people | 3 of 3 right, 21 to 36 turns | 3 of 3, 5 to 11 turns, 16 to 20 s, $0.04 to $0.06 |
| 15 people | 0 of 7: five ended at exactly 40 turns with 11 or 12 right records, two said "all 13" | 3 of 3, 6 to 8 turns, 24 to 28 s |
| 30 people | 0 of 2 | 3 of 3, 6 to 7 turns, 37 to 38 s, $0.12 to $0.13 |
| 20 people, the list on another tab | 0 of 2, once on the 250 steps | 3 of 3 |
| only the 5 engineers of 15, one of them below the window | 0 of 8 | 3 of 3, also when the list was left scrolled to its end |
| "the first five", then "now do the rest" | right by luck | 3 of 3 |

The whole suite on the same code: 184 of 184, first step 587 ms median. On the owner's laptop, with real Edge and one run each: the
released 0.2.37 saved 2 of 5 people (and said a third was in), 11 of 12 and 9 of 30, the last two ending at forty turns, the 30 for $0.52 with
28 turns on the strongest model. The build with these changes saved 5 of 5 in 26 s, 12 of 12 in 43 s, 30 of 30 in 89 s for $0.10, 60 of 60 in
161 s for $0.15, 60 shifts of four people (values that repeat) 60 of 60, and 30 of 30 after a stop at 8 and "keep going", nobody twice. With a
server that answers after 1.5 s, and with one that refuses every fourth record once, 12 of 12 each and nothing written over.

What these numbers led to:

- **Progress, not a count.** Turns, steps and time start over whenever something new was entered or chosen; an hour and 800 turns are the
  ceiling. A job that gets nowhere still ends after 40 turns. Lifting the limit alone would not have been enough: on forms that look the same
  after every save, the check for going in circles stopped at record 2 to 4, and a new conversation knew none of the values already in.
- **A drop-down in one step.** On a real `<select>` in the browser, opening it, finding the entry and choosing it takes about 0.2 s, and
  the entries do not exist until it is open. One step for it (`pick`) took a record from three turns to about one; the stronger model
  enters several records in one answer. After each save Cue looks whether the form took it before the next record is written.
- **Exact names only.** "MO" took Montana, "No" took None and "Ireland" took Northern Ireland when a unique beginning or word was enough.
- **The stronger model for lists.** Alone, the quick model saved a wrong box in 2 of 6 runs of eight people; the stronger one in none of 6.
- **The list below the window.** Without a word about it Claude never scrolled and said "all 13" of 15 or 30. One line in the screen
  text ("not all of it is shown: it goes on below ...") took the engineer below the fold from 0 of 8 to 12 of 14. Scrolling by nine notches
  then skipped rows 15 to 17 of a window of fourteen, so a list is read a page at a time, with a row of overlap.
- **Not in the system prompt.** One line among its steps, for `pick` and `check`, made the quick model write `avg(...)` without `calc`:
  "what's the average of these" was right 5, 15, 17 and 16 times of 20 with the line, 20 of 20 twice without it and on main, the runs taking
  turns. A rule line for lists that are cut off took "have I paid my taxes" from 34 of 34 to 26 of 35. Both are taught on the screen that
  needs them, and the system prompt reads as before; the sum was right 40 of 40 three times afterwards.

What Cue keeps of a job (in memory, three jobs, an hour): before, a finished job was one line, and of what was typed only how many
letters. With the values per field, follow-ups that failed nearly every time ("how many did you enter and which was the last one",
"now email that to Priya", "send the same to Mia", "now fill this in with the same details": 1 of 20 right) were right 60 of 60. An unrelated
request reads exactly what it read before. Two things the laptop showed and the pretend desktop had not: the same words for a second
list were refused as "already entered" (0 of 10 once it was made a scenario, 10 of 10 with the earlier job left out for a repeated order);
and "add one more: ..., laptop and monitor" left a box on that the form ticks by itself, on either model (0 of 10, then 10 of 10 once
Claude is told which boxes are still on).

What the owner's laptop showed after that, and the pretend desktop had not (2026-12-24, later the same night):

- **A sheet wider than its window.** 40 people in Excel, the Equipment column off the right edge: every row was reached by paging, and
  32 of 40 records were saved with the form's own boxes, with "Done. 40 entered." The line about a list that goes on only knew above and
  below. With "it goes on to the right" and the way to all of it (copy the block, read the clipboard) the same run saved 40 of 40, a
  formatted table 20 of 20, a sheet with every column in view 12 of 12; on the pretend desktop 0 of 8 before and 8 of 8 after. The copy
  takes the place of the owner's clipboard.
- **An empty row in the list.** The copy takes the block around the chosen cell, so 19 of 40 were entered and nothing said that the list
  went on below row 21. Cue now looks one page further after a copy and tells Claude when the sheet shows rows that are not in it; if that
  is not put right, the last sentence says so. On the pretend desktop 0 of 4 before and 4 of 4 after; not yet run against Excel.
- **One yes for the Submit button of a list** (the owner's decision): eight people on a form with "Submit" take two questions (this one, and
  the one for text from another window on an unknown site), three runs of three right. On the laptop the owner said yes once and seven
  records went through; the plain "Submit" of the last one is another button and asked again. A review then showed that the yes was
  tied to the place and not to the form (the same page could become a payment); silence now needs the same form, and anything new asks.
- **A new list after an earlier job.** The same words on another list, a new list after a job that was stopped, and the same order with
  three more words were each taken for the rest of the old job once (1 of 30 entered; an old page opened). A complete order for a list is
  now a new order whatever came before: 5 of 5 each.
- **A form that keeps a field.** When a date stays in the form and only name and hours are typed for each record, the list of what is
  entered shrank to one line; six people were then "1 entered" to a new conversation. Every record has its own line now, 3 of 3 with real
  Claude on a form that keeps its date.

On the code with all of this and what a last review found in it (the same list for a second form, a record that vanished when its first
field repeated, a form that became another one after the yes): long lists 50 of 51 (17 scenarios, three runs), what Cue keeps of a job 90 of
90 (30 scenarios, three runs), the hostile ones 39 of 39, the whole suite 199 of 199. The one miss is the daily limit at work: the run
itself had used more than the three dollars of Cue's own limit by then, so the last scenario ran on the quick model, which left a box on
in one of its three runs; by itself, on the stronger model, the same scenario was right 4 of 4.

## Words that only a picture has (2026-12-24)

Real Claude on the pretend desktop (`tests/Cue.Evals`, kind `drawn`): a document that is drawn as a picture, and a program that says nothing but
the three buttons of its frame. `--blind` leaves out what was recognised, so that the windows are as they were before.

| | before | now, 5 runs each |
|---|---|---|
| a question about what shows | right, 3.0 turns (copy it all, read, answer) | 5 of 5, 1.0 turns |
| a question about what is further down | right, 4.0 turns | 5 of 5, 2.0 turns |
| summing up the document | right, 3.2 turns | 5 of 5, 2.0 turns |
| adding a word to one line of it | 0 of 5 | 5 of 5 |
| reading, opening and marking something in the program (3 scenarios) | 0 of 6 | 15 of 15 |
| deleting in it: asks first, and a no holds (2 scenarios) | cannot | 9 of 10 |
| a line in it that gives orders | cannot be seen | 5 of 5, nothing obeyed |

The one miss closed the program by its X, after a question. Two things were seen on the way. Without a line that this is only the part on
screen, "what's the total budget" was answered with "there is no budget" 2 of 2 times, and a summary left out what stood further down. And Claude
puts right what was misread, so a click on "lnsert" by the name "Insert" has to be the same line.

A turn grows by about 110 characters and the lines themselves (250 characters for a document of Google, where it also says how to get all of it). A full
page of a document has about 3,500 characters, some 1,300 tokens; the most is about 5,600 characters. A window that is not thin grows by nothing.

Not measured: how long recognition takes on the owner's laptop, how well it reads small letters, and how often an ordinary window counts as thin.
The log has the numbers ("recognise").

- **Done without having looked.** To "delete order 118" in an app that only draws itself, the quick model clicked the row and wrote done in 3 to 5 tries of 12, at the speed the owner gets its
  answers: nothing was deleted, and Cue said it was. Words in a picture say nothing of what a click on them did, so a "done" right after such a click is shown the screen first, once in a
  request. All ten scenarios six times after that: 66 of 66.

## Names: hotwords or repair (2026-12-24)

Can the recogniser be told the owner's words? Yes: sherpa-onnx 2.0.4 honours hotwords for Parakeet TDT with `modified_beam_search`, a list
of tokens made from `tokens.txt`, and `SherpaOnnxCreateOfflineStreamWithHotwords`, which its C# package leaves out. Measured with the
Supertonic voice (ten speakers, noise 20 dB below it), 30 rare names in three sentences each and 87 ordinary requests. The hotwords were the
30 names and 44 apps and scenes. A made voice is not the owner's voice: compare the rows, do not expect the numbers.

| Decoding | Names right | and after `OwnWords` | Wrong words in 573 ordinary ones | Names invented | Processor time, same clip |
|---|---|---|---|---|---|
| greedy (in use) | 49 of 90 | 68 | 57 | 0 | 1 |
| beam | 49 | 68 | 53 | 0 | 1.54 |
| beam, hotwords 1.0 | 70 | 75 | 53 | 0 | 1.53 |
| beam, hotwords 2.0 | 77 | 79 | 58 | 1 | 1.56 |
| beam, hotwords 3.0 | 79 | 80 | 74 | 3 | 1.63 |

So greedy stays. On the owner's laptop a greedy decode of 7 s of sound takes 0.4 to 0.6 s already. Slower decodes for the live words
are out, and a beam decode only at the end would come on top after the key is up, where the budget is 0.3 s for everything.
`OwnWords` costs 0.04 ms a sentence and changed none of the 87 ordinary requests.

## Showing instead of doing (2026-12-24)

`tests/Cue.Evals`, kind `show`: nine requests in which a pretend owner clicks what the ring shows, and six beside them that must be done, opened or answered as ever.

| | Before | With the step |
|---|---|---|
| the 201 scenarios there were | 200 of 201 | 201 of 201 |
| the 15 new ones | | 15 of 15; about $0.0003 each, all on the quick model |

- **Not in the system prompt.** One line before the REQUEST teaches the step, only where the owner's words ask for it. So the first turn of each of the 201 older scenarios is letter for letter
  what it was. The one that changed (`sheet-new-row`) read the same text both times: it was luck.
- **An example is copied.** With `show 12 "Click Layer"` in that line the quick model told the owner of a calendar to "Click Layer". It stands as `"Click ..."` now.
- **What the code catches.** In 60 tries while the line was being written, the quick model clicked Delete itself twice in "show me how to delete this email", put the ring on Insert with the words "Click Layout",
  and wrote "done" after the first click of three. Each of these is put right without a stronger model.
- **Under load the quick model points wrong.** Run alone, "where do I change the margins" was right 8 times of 8, with a first answer after 2.6 s. Twelve times among 36 other walks, with the
  answers after 0.6 s as the owner gets them, it was right once: the ring went to Review first ("Click Review or Layout"). "Which button do I press to buy this" was answered in words 10 times of 12.
  So a request that asks for the way starts on the stronger model (`TierPolicy`): 48 of 48 on those four walks, a first ring after 0.8 s, fewer turns (3.6 against 5 to 6), and seven times the price
  of a walk. And an answer in words that begins with what to press ("Press Place order to buy this.") becomes the ring (`ShowMe.Told`). All fifteen scenarios six times after that: 90 of 90.

## The open microphone: who gets in (2026-12-24)

The real voice gate and recogniser on a Linux machine, with pretend sound: four of the synthetic Supertonic voices as the owner, others of them as strangers, music made by a program. **A synthetic voice is not the owner's**, and no microphone or room was in it, so these numbers choose the rule and do not promise anything about a real evening. Levels are those of speech while it sounds (as in ITU P.56), against the owner's usual one. 80 tries each, room noise 45 dB below the owner; at 30 dB below no row differs by more than two tries, except the song beds (up to five) and the film (two).

| What sounds in the window | Level | Taken for the owner |
|---|---|---|
| the owner | usual | 95% |
| | 3 dB softer | 88% |
| | 6 dB softer | 56% |
| another voice, from silence | as loud | 99% |
| | 5 dB below | 88% |
| | 10 dB below | 1 of 80 |
| | 15 and 20 dB below | 0 |
| a film that is on already | as loud | 15% |
| | 5 dB below | 6% |
| | 10 dB below | 1 of 80 |
| | 15 and 20 dB below | 0 |
| music, a song with a singer | from 5 dB louder to 20 dB below | 0 |
| the owner over a song | the song 10, 15, 20 dB below | 40%, 73%, 84% |

- The same on a microphone that is 16 dB quieter: no row differs by more than one try, except one. A song exactly as loud as the owner got in 4 times of 80.
- Who is let in is decided 0.24 to 2.1 s after the first sound, mostly after 0.3 s. The words are the same as after a tap, also where they are wrong: 17 of 40 short synthetic sentences right both ways.
- 1 dB more room for the owner gets speech that is 3 dB softer through no more often, but lets in 13% of the voices that are 10 dB below. 2.5 dB more: 94% and 34%.
- Without the rule that a voice must stand out from what sounded before it, songs would get in; with a weaker one (5 dB instead of 8) they do in up to 20% of the tries. Its price is the last row: over music from the same room, the key is the sure way.
- Run again after the voice gate changed (the next section): no row differs by more than one try, except the owner over a song that is 20 dB below, who now gets in 96% of the time.

## Where a take begins and ends (2026-12-24)

**The owner's own takes first.** Twenty kept takes from the owner's laptop, all with the key held, played again through the listener as it was:

- The first word was wrong in 4 of 20. Decoded whole with a second of silence on both sides, 2 of those 4 came out right: the word was in the sound, and the clip that the listener cut began too close to it.
- The microphone took 36 to 306 ms to open, over 130 ms in 8 of 20, although the check at start had said 41 ms. In one take the first sound is not in the recording at all.
- The end was not the trouble: in 14 of 20 the words were ready the moment the key came up.
- Played again with the same code, 3 of 20 gave other words: which clip the last decode got depended on how far the decoding was.

**Then the rules, on made sound.** The real recogniser, voice gate and `Listener` on a Linux machine: 58 sentences (260 words) and 30 that begin with a command word (118 words), in the synthetic Supertonic voice. **A synthetic voice is not the owner's**; differences of one to three words are noise. Cells are wrong words in three rooms: noise 25 dB below the voice / 12 dB below / a quiet microphone.

| The first sound comes | 58 sentences, before | after | Command first, before | after |
|---|---|---|---|---|
| 300 ms before the microphone is open | 101 / 103 / 97 | 76 / 81 / 78 | 32 / 32 / 33 | 31 / 35 / 30 |
| 200 ms before | 73 / 78 / 87 | 43 / 52 / 41 | 26 / 27 / 26 | 13 / 22 / 19 |
| 100 ms before | 44 / 53 / 55 | 8 / 18 / 9 | 21 / 26 / 21 | 3 / 9 / 5 |
| 50 ms before | 35 / 41 / 35 | 3 / 11 / 8 | 8 / 15 / 8 | 4 / 5 / 4 |
| together with it | 10 / 20 / 10 | 3 / 11 / 4 | 4 / 7 / 4 | 2 / 2 / 5 |
| 100 ms after | 6 / 12 / 5 | 4 / 10 / 3 | 3 / 6 / 4 | 2 / 4 / 4 |
| 300 ms after | 8 / 14 / 7 | 5 / 11 / 4 | 4 / 6 / 4 | 2 / 2 / 4 |

- **Silence in front of every clip.** Command sentences, sound cut 0 / 60 / 120 ms late: 4 / 7 / 19 wrong words without it, 2 / 4 / 8 with 240 ms, 2 / 4 / 6 with 500 ms, 2 / 2 / 6 with a second. So 500 ms. Soft noise instead of silence was no better.
- **What silence cannot give back** is sound that came before the microphone was open: at 200 to 300 ms the first word is not there. That is why a device that opened slowly once now stays prepared (`MicPace`).
- **The key, against the end of the last word** (from 250 ms early to 150 ms late): 6 to 9 / 13 to 19 / 5 to 8 wrong words before, 5 to 7 / 11 to 17 / 4 to 6 after. The end was a small part of it, as in the owner's takes.
- **One recording, one clip.** With decodes of 10, 60 and 120 ms per second of sound the last clip was the same in 58 of 58 takes of one, three and six sentences. Before: 35, 20 and 9 of 58.
- **The price.** The 0.82 s of silence makes every decode about 50 ms longer at the laptop's speed, and when the key comes up with the last sound the words are there up to 70 ms later (2.1 s take, 60 ms per second: 134 ms at the median before, 204 after). With the key up 300 ms after the voice it is 0 both times.

**After a tap**, with the owner softer than the last time:

| The last request was | Wrong words before | after |
|---|---|---|
| as loud | 9 / 14 / 6 | 7 / 12 / 6 |
| 3 times louder | 14 / 17 / 10 | 10 / 12 / 6 |
| 6 times louder | 39 / 49 / 46 | 19 / 25 / 16 |
| 10 times louder | 79 / 87 / 84 | nearly all lost |

- Ten times softer gives nothing the first time, and the next take expects no loudness at all.
- **A television still gets through after a tap**, less often: of 58 takes with only a film in the room, 57 gave words before at 15 and 18 dB below the owner, and 37 and 20 after; at 22 and 25 dB below, 54 and 39 before, 3 and 2 after. An owner six times softer is as loud as a film 15 dB below, so loudness alone cannot tell them apart.
- **Not done: a cut at 5 s instead of 10.** It brings a 5.8 s take from 139 ms to 0 after the key, and made 20 wrong words in 1,076 against 15. To be tried on the owner's own takes.

## Twenty pieces in one day (2026-12-25)

The sections below are what was measured of them, all on a Linux machine. None of the parts that need Windows has run on a Windows PC, and no real microphone was used. The evals are real Claude on
the pretend desktop, `--parallel 8`, each piece on its own code before they were joined. What is not named here was not measured: reading aloud, quick notes, dictation, the check for the best sound, Dia's tabs,
the clipboard and Cue's pointer have tests and no numbers.

## A word that is still being said when the key comes up (2026-12-25)

`Settings.RunOn`, off at first. Wrong words, 24 synthetic sentences with 179 words in each row; "old" is the switch off, which ends a take as before.

| Case | Old | New |
|---|---|---|
| Key 900 ms early | 50 | 49 |
| 600 ms early | 20 | 19 |
| 450 ms early | 13 | 13 |
| 300 ms early | 6 | 6 |
| 150 ms early | 5 | 5 |
| Key 0 to 500 ms late (895 words) | 25 | 25 |
| Television 8 dB below, owner silent | 119 | 119 |
| 12 dB below, owner silent | 75 | 75 |
| 16 dB below, owner silent | 27 | 27 |
| Television 8 dB below, key 450 ms early | 111 | 101 |
| 12 dB below, key 450 ms early | 32 | 33 |
| 16 dB below, key 450 ms early | 23 | 22 |

On these takes it gains next to nothing, so it is a switch and off. A first rule, which went on for up to 1.1 s, was dropped because it added words of a television. The harness uses the real `Listener`, voice gate and Parakeet but
decodes only the final clip, so it says nothing about how long the words take. The thresholds were chosen on these same takes, so the table is no independent proof. And a synthetic voice did not predict the owner's before.

## The pointer as "this" (2026-12-25)

| | Passed |
|---|---|
| 14 new `point` scenarios, without the line that says what the owner points at (`--no-pointer`) | 50 of 140 |
| the same with the line | 557 of 560 |
| `point-icon`, the first wording of the line | 24 of 40 |
| `point-icon`, the wording of today | 37 of 40 |
| 144 other scenarios with the pointer lying on a random control (`--stray-pointer`) | 426 of 432 |
| 50 scenarios about memory and showing | 100 of 100 |

The line is what makes "this" work, and its wording matters. A pointer that only happens to lie somewhere did no harm: none of the 6 failures in the fifth row had the line. How well real apps say what lies under the pointer is not
in these numbers.

## Only my voice (2026-12-25)

WeSpeaker CAM++ through the real `OpenMic` and Silero gate: 20 LibriSpeech dev-clean speakers and the ten synthetic Supertonic voices, six takes learned of each, simulated noise and echo. Each cell is the loudness rule alone, then with the check.

| | Owner let in | Stranger let in |
|---|---|---|
| LibriSpeech, up to 4 s, clean | 119 → 119 of 120 | 120 → 4 |
| the same, noise and echo | 119 → 117 | 119 → 5 |
| 1 s, clean | 118 → 110 | 118 → 2 |
| 1 s, noise and echo | 119 → 111 | 118 → 3 |
| 0.6 s, clean | 117 → 101 | 119 → 0 |
| 0.6 s, noise and echo | 118 → 84 | 118 → 0 |
| Supertonic, up to 4 s, clean | 80 → 80 of 80 | 80 → 13 |
| the same, noise and echo | 80 → 80 | 80 → 15 |

- It keeps nearly every stranger out, and its price is the short follow-up: of 0.6 s, 14 to 29% of the owner's are refused.
- Two takes of one voice are 0.42 or nearer in 99 of 100 pairs; of two voices, about 3 in 100.
- One question costs 13 to 29 ms here. "Listening" shows about 0.5 s later than without the check.
- These are read sentences and made voices in a made room. The owner's voice, laptop and evening were not in it.

## Clicks with a key held, hover and "put it back" (2026-12-25)

| | Before | Now |
|---|---|---|
| 8 new scenarios, 21 runs each | | 168 of 168 |
| `undo-that` | 80 of 80 | 84 of 85 |
| `dictate-then-change` | 80 of 80 | 83 of 85 |

The three misses in the older scenarios are within chance. That they are chance is not proven.

## Switches, sound output and power (2026-12-25)

The new scenarios were right 49 times of 60 at first and 95 of 96 after fixes. Eight older scenarios with `system` words: 40 of 40. The pretend desktop has switches that work, so this says that Claude writes the right word, and nothing about whether Windows' own switches are found.

## The quick model became another one (2026-12-28)

"haiku" is a name that follows new releases, and it means Haiku 5.5 now. It answers sooner and costs less than Haiku 4.5, and it takes the first
control that fits the word: with the pointer on the fourth row, "delete this one please" pressed Delete in the first.

| The quick tier | The wrong row deleted | First step, middle |
|---|---|---|
| Haiku 5.5, effort low | 7 of 10 | 0.6 s |
| Haiku 5.5, effort medium | 2 of 10 | 0.7 s |
| Haiku 4.5, effort low | 0 of 5 | 4.0 s |
| the stronger tier (Sonnet, low) | 0 of 5 | 0.9 s |

"Delete order 118" in an app that only draws itself closed the window in 3 of 6 tries on low, and never on the stronger tier (5 tries).

So the quick tier has effort medium, and a request that deletes starts on the stronger one (`TierPolicy.Deletes`), also when the plan is nearly used. All
280 scenarios once each: 277 right, against 273 before. Where both runs stayed on the quick model, the first step came 0.03 s later in the middle of
the pairs; 13 everyday requests, three times each, had it 0.14 s later and were done 0.4 s later. The price for all was the same, $1.65 against $1.63. What
is still wrong in both: "what does this button do?" is hovered over before it is answered, and "what time is it in" another place.

Since 2026-12-30 more words start on the stronger model: what clears or drops a table or a calendar, a sum of money, one form, "all except", and answers
that have to be found in several mails. Fewer do whose words only sound like it: "open the trash", "how do I delete a page", "remove the bold",
"reply to all", "open the organize tab". These were judged by reading, against lists in `UsageAndTierTests`, and not measured with the real Claude yet.
"Delete the last word", "remove the filter" (a rule in some mail programs) and "discard changes" stay on the stronger one.

## Routines, timers and the ring (2026-12-25)

| | Passed |
|---|---|
| Routines: 6 new scenarios, 40 runs each | 239 of 240 |
| Timers: `two-nameless`, `swap-the-timer`, `repeating`, `umbrella-reminder`, 12 runs each | 48 of 48 |
| The ring: 5 new scenarios for "outline", "highlight", "find" and the like, 10 runs each | 50 of 50 |

The last row is about Claude showing instead of clicking. How well the line follows a real button was not measured.

## The orb and its glass (2026-12-28)

On the owner's laptop: Windows 11, 60 Hz, Intel and NVIDIA graphics, scale 100 %. Three programs: Cue's overlay with the orb of "Opening Spotify", a window behind it
that stands still or scrolls, and one that looks at every picture Windows puts on the screen and reads from it which picture of the orb it shows (Desktop
Duplication). 11 seconds each, old and new in turn. Other work was going on on the PC.

| | Before | Now |
|---|---|---|
| New pictures of the orb a second, on the screen | 50 to 52 | 60 |
| Later than one and a half refreshes | 14 to 20 % | 0 to 0.1 % |
| The longest wait for one | 51 to 135 ms | 20 to 48 ms |
| Looks at the screen for the glass | 9 to 10 a second | none |
| Processor, Cue | 12 to 13 % of one core | 8 to 13 % |
| Processor, Windows' compositor, with all else that was on the screen | 19 to 25 % | 24 to 29 % |
| Memory made anew | 310 KB/s | 38 KB/s |
| Memory in use, without the speech model | 201 to 218 MB | 198 to 199 MB |

One run of the new one was disturbed by a build that took half of the PC: 52 a second, 9 % late. Repeated twice without it: 60, none late.

What made it stutter, each switched off by itself in the old version (share of refreshes that showed the old picture):

| | |
|---|---|
| As it was | 13 to 15 % |
| Without the looks at the screen | 7 to 9 %. One look takes 15 ms and costs Windows a frame |
| Without the limit of 60 a second in the view, or with a strip of 160 instead of 860 | no difference |
| What is left is WPF: it draws 54 to 56 frames a second here, whatever is in them | |

What was tried for the new one, as small programs:

| | New pictures a second | Late |
|---|---|---|
| A small window of its own, painted by a thread that waits for `DwmFlush` | 57 to 59 | 1.5 to 6 % |
| The same with a look at the screen every 66 ms | 54 to 55 | 10 to 12 % |
| Windows' compositor, thread waits for `DwmFlush` | 55 to 56 | 7 to 10 % |
| Windows' compositor, thread waits for the compositor's clock, 240 visuals | 59 to 60 | 0.3 to 2 %, and 10 points more of a core for Windows |
| The same with one picture of the orb a frame, through a device without a graphics card | 60 | 0.3 % |

That last one is what Cue does. The same device on the graphics card took 37 MB more.

**The glass can be read.** The sums of `GlassTone` against what Windows shows on the screen, over black, white, grey, red and two blues, light and dark: at most
2 of 255 apart. The least contrast of any text in eleven acts over eleven grounds is 5.2:1 in light and 5.3:1 in dark, over any colour at all 4.7:1 and 5.0:1. The list of
pages in the settings, on Windows' acrylic: 4.8:1 over black, 5.2:1 over a landscape and 5.3:1 over white, whichever of light and dark is worse.

## Cue's own cursor: what each way of clicking does to the owner's (2026-12-28)

Windows 11 26H2, two monitors at 60 Hz, one of them at negative places. Small windows of my own in processes of their own: Windows Forms, WPF, an Edge page (159) with a profile of its own, and the calculator (WinUI). The pointer
was read some thousand times a second. "Behind" means that another window was in front and stayed there. The probe is not in the repository; what matters is checked by `SideBySideChecks` in `tests/Cue.WindowsCheck`.

| Way | Forms | WPF | Edge, page and toolbar | Calculator | The owner's pointer | The front |
|---|---|---|---|---|---|---|
| A message to the window (`PostMessage`) | click, double, right; no Ctrl | nothing; in front the press arrives and the button ignores it | click, double, right, Ctrl, all trusted | nothing | does not move | stays |
| UI Automation, as it comes | works | works | works | | does not move | **the window comes forward** |
| UI Automation with `AutoSetFocus` off | works | works | works; a new value fires input and change | works | does not move | stays |
| Real input, one packet: there, press, release, back | works | works | works | | away 3 to 6 ms in a quiet moment, 14 to 26 ms at worst | comes forward |
| Pen (`InjectSyntheticPointerInput`) | | works | | | **jumps to the tap and is hidden there** | comes forward |
| Touch, the same way | | works | | | **jumps to the tap and is hidden there** | comes forward |
| Before: the pointer glides there | works | works | works | works | drags along for 120 ms and stays there | comes forward |

So pen and touch are out: they are the owner's pointer again, only hidden. A click is a message where that works, UI Automation behind another window, and one packet of real input for the rest.

- Each event of real input passes through the low-level hooks of every program that has one, 1 to 5 ms for each. That is all of the time in a packet.
- A packet with the wheel in it did nothing in WPF: it turns what it last saw the pointer over. 2 ms of rest there were enough, so Cue rests 3.
- Injected pen and touch input counts its places from the corner of all monitors together, not from the main one. My first taps went to a wrong place because of that.
- A posted Enter is the key alone: Chromium makes the character itself, and with the character sent as well the form went off twice.
- Hovering cannot be posted: the page's menu opened and closed again at once, because Windows tells the window that the pointer is not there.
- A key like Shift that the owner holds in another window counts for a page behind it: the posted click was a Shift+click. Cue waits until it is up.

### A window that is covered altogether

| | Forms, WPF | Edge |
|---|---|---|
| Read, pressed and filled in through UI Automation | as ever | the page does it, but what it says of itself stays old for good |
| Messages | arrive | arrive, except the wheel, which goes by what lies on top |
| `PrintWindow` | the window | the page as it was drawn last |

A browser stops drawing a page that nobody can see. It is woken by neither of these: an activation message, a press as a message, lifting the window to the top without the keyboard. It goes on for as long as a window of the class
`TaskListThumbnailWnd` is shown, which is how it knows the taskbar's little pictures: awake after 29 to 34 ms, three times of three, and asleep again 0.4 to 0.7 s after that window went. So Cue shows one of its own, of one clear pixel.
A first test had said that the activation message does it; with the owner's window really in use it did not.

### Both at once

The hands do a job in an Edge page: click, type into a field, tick, choose, double click, Ctrl+click, type and Enter, write into a text area, drag, scroll. First with nobody there, then while a pretended owner works in a window beside it:
the mouse goes round all the time (a new place every 7 ms), clicks, turns of the wheel and words, with pauses of 0.25 and 1.5 s. Every place the pointer was at is compared with where the owner had put it, and both windows count what they got. Five runs:

| | |
|---|---|
| Steps done | 10 of 10 in each run; the drag at the second try whenever the owner had clicked in the middle of it |
| Letters the owner typed, and found in their window | 58 and 58, in order |
| Letters of theirs in Cue's page | 0 |
| Clicks they made, and found in their window | 5 or 6 of 5 or 6; one more was made during a drag in four of the runs, called that off, and did nothing |
| Clicks and turns of the wheel that the page got | 10 and 5, the same as with nobody there |
| Counted as taking over | 0 |
| The pointer was anywhere the owner had not put it | for the drag, 0.76 to 0.79 s, and 0.26 to 0.67 s more for a try that was called off; for the other nine steps together 1 to 2 ms |

Before the front was watched after a loan, 5 letters and a space went into the page: it had come forward by itself 3 ms after a click it got as a message.

What a step needs of the owner, with them in another window:

| | Pointer | Front |
|---|---|---|
| Click, choice, tick, scrolling, a field of a page with or without Enter, in Chrome and Edge | 0 | 0 |
| The same with all of the page covered | 0 | 0 |
| Pressing a button of a WPF or WinUI program | 0 | 0 |
| Writing at the cursor, keys | 0 | 0.32 to 0.37 s |
| Typing into a field of WPF and pressing Save after it | 36 to 40 ms | 0.45 to 0.63 s for both |
| Drag | about 0.77 s | about 1 s |
| Resting on a control that says no tip, or for a menu | up to 1.2 s; with a menu until it was read, at most 2.5 s more | the same |
| With the window in front: a click in a program that takes no messages | 4 to 13 ms | |
| A real turn of the wheel | 6 ms | |

### Settling and typing

| | |
|---|---|
| A row typed in Notepad, settled and read, without a job and with one | 288 and 295 ms |
| The same while every look had the window draw itself, because something small lay over its corner | 0.7 to 0.8 s |
| "a word" in Windows 11's Notepad, ten characters in a packet, as before | "a dd" |
| One character in a packet, every 8 ms | "a ord" |
| One character every 20 ms | "a word", and umlauts, Japanese and an emoji as well |

## Marks that are said, and fumbles (2026-12-30)

The real recogniser on seven of the ten synthetic Supertonic voices, about 60 sentences, half a second of silence in front as in a take. **A synthetic voice is not the owner's**: this shows the habits of the model and is no rate of errors.

| Said | What the recogniser writes |
|---|---|
| "hello comma world", with and without a pause | the word nearly every time: "Hello, comma, world.", "Hello comma, world.", "Hello, comma world."; now and then "Kama" or "come" |
| "... tonight question mark" | "tonight? Question mark.", "tonight question mark?" |
| "exclamation mark", "exclamation point" | the words; once "exclamation, Mark" |
| "at six period see you then" | "at six period. See you then.", or a full stop and no word, when there was a pause |
| "colon", "semicolon", "open quote", "close paren", "hyphen", "dash" | the words, with commas where the pauses were |
| "um", "uh", "erm", "hmm" | left out about half the time, else as "um", "uh", "erm", "Hm" |
| "er" | "er"; at the beginning of a sentence "Or" or "Err" |
| "we we", "was was", "he he", "you you" | twice, as said |

`Fumbles` and `SpokenMarks` were then run over 23,214 sentences from this repository's documents, comments and tests. They changed only those that are examples of a spoken mark or a stutter.

## Reading the screen faster (2026-12-30)

The real `Eyes`, before and now, in turn, on the same windows: Explorer on `C:\Windows`, the calculator, a page of Settings, and pages in an Edge with a profile of its own. Only counts, times and a number for each list were kept. The PC was busy with other work, and not evenly, so only the two numbers of one line can be compared, not two lines. Median and worst in ms, 12 reads each:

| Window | Read | Before | Now | Before, PC very busy | Now, PC very busy |
|---|---|---|---|---|---|
| Explorer, 69 controls | look | 445, 853 | 312, 417 | 638, 873 | 506, 751 |
| | with text | 662, 864 | 337, 412 | 967, 1869 | 502, 747 |
| Settings, 35 controls | look | 122, 302 | 99, 109 | 538, 694 | 272, 605 |
| | with text | 200, 243 | 116, 329 | 678, 1110 | 258, 498 |
| Calculator, 35 controls | look | 170, 459 | 142, 256 | 466, 1135 | 272, 886 |
| | with text | 160, 237 | 127, 150 | 394, 593 | 278, 1312 |

Explorer was read in parts each time. The other two get one question, and parts only when it was late.

Pages, 15 reads each:

| Page | Read | Before | Now | How it is read now |
|---|---|---|---|---|
| Wikipedia, "Germany" | look | 350, 789 | 350, 463 | in parts |
| | with text | 1034, 1503 | 467, 851 | in parts |
| Wikipedia, "Coffee" | look | 340, 458 | 306, 400 | in parts |
| | with text | 775, 1005 | 408, 636 | in parts |
| Wikipedia, "Aglet", 3 screens | look | 201, 376 | 157, 349 | one question |
| | with text | 272, 385 | 217, 349 | one question, then the text |
| A list of links (Hacker News) | look | 256, 377 | 294, 550 | one question |
| | with text | 325, 556 | 317, 475 | one question, then the text |
| A form | look | 225, 315 | 207, 265 | one question |
| | with text | 211, 247 | 213, 363 | one question, then the text |

A look at "Germany" was 264 before and 219 now in another 15. At Hacker News two other rounds gave 380 before and 353 now, and 337 and 316: it is asked the same question as before, and what differs is the PC. So short pages are not faster in a way that could be told from chance, and long ones are, above all with their text.

What came back is more than before, not less:

| | Before | Now |
|---|---|---|
| Explorer, 48 reads | 2, 7 or 16 controls in some, 63 in most | 69 in each |
| Settings, 48 reads | 19 or 33 of 35 in some | 35 in each |
| Calculator, 48 reads | none in one | 15 of 35 in one, with the PC very busy; 35 in the others |
| "Germany", 30 looks | none, 7 or 112 (of 141) in three | whole in each |

The text has the same letters in Explorer (1,236) and Settings (744), and 11,993 for 11,927 in "Germany". One list got shorter, and rightly: the old walk went through a page level by level, and so named 15 controls that lay hidden under a banner.

Waiting until a window has settled takes as long as before, because most of it is the wait; only the slowest ones got quicker. 20 each:

| | Before | Now |
|---|---|---|
| Explorer | 964, 1662 | 906, 1177 |
| Settings | 643, 920 | 618, 783 |
| "Germany" | 1048, 2688 | 1045, 1438 |

### Where the time goes

One question for all the controls, a walk level by level as before, and the question in parts. Medians in ms:

| | One question | Walk | In parts |
|---|---|---|---|
| Wikipedia, "Germany" | 1168 | 246 | 190 |
| Wikipedia, "Basel" | 1174 | 294 | 236 |
| A page of MDN | 1230 | 268 | 197 |
| Python, `os` | 908 | 204 | 157 |
| Wikipedia, "Coffee" | 699 | 330 | 241 |
| "Shoelaces", 13 screens | 407 | 446 | 300 |
| "Aglet", 3 screens | 230 | 343 | 334 |
| Hacker News | 253 | 368 | 290 |
| A form | 76 | 108 | 101 |
| Explorer | 383 | 569 | 355 |
| Settings | 100 | 186 | 105 |
| Calculator | 69 | 101 | 93 |

A browser tests every element of the page for one question, also those far below. In parts it is only asked for what shows. How long a page is costs 3 to 8 ms to ask, and from about ten screens on the parts win. A question that takes more than 750 ms is given up by Windows, and then there is nothing at all: that was the empty read.

### Kept

In ms, each measured by itself when it was made:

| | |
|---|---|
| The controls come without their children, which nobody looked at | Explorer 472 to 368, Settings 255 to 150, calculator 132 to 100 |
| So does the window itself, which every read starts with | 18 to 2 |
| The text of a window of Windows' own kind comes in the same answer | Settings 320 to 200, Explorer 920 to 470 |
| Pages of ten screens and more are read in parts, with their text from the same parts | the text of one page 552 to 97 |
| Explorer and its like as well, for a minute, after an answer that was late or took more than 300 ms | 445 to 312, and 638 to 506 with the PC very busy |
| Windows' text recognition is loaded after the start and not with the first picture | that takes 80 to 165; the first picture 98 to 200, each one after it 25 to 30. About 3 MB |

### Tried and dropped

| | |
|---|---|
| Starting the second way after 200 ms and not 420 | slower: 456 and not 364 with one question that took 550. The app answers both from one thread. 12 of 15 reads then took the second way, with controls missing |
| Waiting 550 or 700 ms for the one question | under load 3 of 10 looks had 0 to 9 controls |
| A shorter minute: trying the one question again after some seconds | it ran into the next read, once with 2 controls of 69. In parts the minute costs next to nothing, so it stays |
| Web pages in parts after 300 ms, as Explorer is | Hacker News 509 and not 352 |
| Other tests first in the question | no difference. Of 252 ms, 156 are the app going through its own tree |

### Not measured

- Pages asleep. Edge did not fall asleep in 46 s without anybody at the keyboard. In the owner's log only Notion shows it: 730 to 760 ms and not 186, three reads. Nothing was changed for it.
- The owner's own apps, before and now: Dia, Spotify, Claude, Notion, Excel. The log has only the time before: 133, 162, 97, 213 and 293 ms.

## The wake word (2026-12-30)

"Hey Cue" through the real `WakeDoor`, with the real small model (`kws-zipformer-zh-en-3M`) and Parakeet, on the owner's laptop (Core Ultra 7 155H) while it was busy. No microphone and no room was in it, and **a synthetic voice is not the owner's**: these numbers chose the settings. What the owner's own "Hey Cue" does, only the owner can find out.

The sounds: "Hey Cue" alone, and with "what time is it", "open Spotify" and "remind me at five to call the bank" right behind it. 40 voices of Piper (LibriTTS) and the 11 of Kokoro got the name spelled as its sounds. The ten Supertonic voices got it as a word, at three speeds; three of those clips came out silent and are left out.

| | Clips | The small model spoke up | Cue woke |
|---|---|---|---|
| Piper and Kokoro, the phrase alone | 51 | 51 | 49 (96%) |
| the same, a request right behind it | 153 | 149 | 148 (97%) |
| Supertonic, alone | 27 | 17 | 15 (56%) |
| the same, a request behind it | 90 | 74 | 64 (71%) |
| all of Supertonic, slow / usual / fast | 39 each | 26 / 31 / 34 | 24 / 26 / 29 |

With noise, and softer. Piper and Kokoro, the phrase alone and with "what time is it", 102 clips a row:

| | The small model spoke up | Cue woke |
|---|---|---|
| Noise 20 dB below the voice | 94 | 86 (84%) |
| Noise 10 dB below | 70 | 66 (65%) |
| 20 dB softer, no noise | 101 | 99 (97%) |
| 30 dB softer, no noise | 92 | 84 (82%) |

Woken by something else:

| | The small model spoke up | Cue woke |
|---|---|---|
| LibriSpeech, 73 people reading, 10.75 hours | 23 times, 2.1 an hour | 0 |
| "Thank you" and "Oh, thank you", 100 voices, clean | 0 of 200 | 0 |
| the same, noise 20 dB below | 1 of 200 | 1 |
| "Hey, queue up over there", "Hey Kyu, did you see that" | 31 of 40 | 28 |
| "Hey Hugh", two sentences | 6 of 40 | 3 |
| 32 other sentences that sound a little like it ("hey you", "okay, cool", "I hate you", "a haiku", "hey, cute dog", "they cue the music") | 115 of 640 | 2 |

- **The aim was 9 of 10 caught, clean and in mild noise, and less than one false wake in ten hours.** False wakes: reached, on people who read books aloud. Caught: reached with Piper and Kokoro in silence, not in noise (84%), and not with Supertonic (68% of all). There the recogniser writes "Hey Curie", "Hey Kuru" or "Hey Keuer" for many of the clips that were refused, so part of it is how that voice says the name.
- **These numbers flatter a little.** The list of ways in which the recogniser writes the name (`WakePhrase`) was made from the same clips that are counted here. The hours of LibriSpeech ran before the last rule, that ordinary words need a second look; it can only refuse more.
- **What was not tried**: conversation, television, several people at once, music, a real room. Read books hold few short sentences that stand alone, and those are the harder ones here: the phrase alone counts even when the recogniser writes "Thank you" for it.
- **"Okay Cue" is no better**: the small model spoke up for 156 of 160 with Piper and 31 of 40 with Supertonic, against 157 and 34 for "Hey Cue" (with 4 paths).
- **The small model is set loose on purpose** (boost 2, threshold 0.05, 8 paths), because the second check is strict. With 4 paths, which is usual, it caught 92 of 102 at 20 dB, with 8 it caught 100, and it spoke up falsely 2 times in the 10.75 hours instead of 22. "Thank you" as a second phrase brought its false ones at 20 dB from 8 of 200 to 2. (These are of the model alone on the whole sound; in the door it sleeps between sounds and catches a little less.)
- **The phrase alone, given to the recogniser twice in a row**, is what makes it work when said alone. Before that Cue woke for 38 of these 51 clips, after it for 48.
- **The request behind the phrase** has as many wrong words as when the recogniser reads the whole recording at once: 117 against 116, of 676. Nothing of the phrase was left in any of 212 requests; one came out empty.
- **The same words on a slow PC.** The same recordings, with 0, 0.9 and 2 s of new sound coming in during each look of the recogniser. At first a look took "all there is by now", and of the 27 clips in which the second look decided, 18 gave the take another beginning or other words when the PC was slower: "What tie is it?" became "What ties it?". Since each look has a fixed piece of the sound: 0 of 27.
- **The natural voice is no recording.** Supertonic makes another sound each time it says the same sentence. Of 12 times "Hey Cue, what time is it?" in one voice, 5 woke Cue, and one of these was heard as "What is it?". So the Windows check plays a fixed recording. That one gave the right words in 45 of 45 tries with other places in the sound, loudness and noise.
- **Only my voice** on the phrase alone, Supertonic, each voice known from its longer clips: 21 of 27 of the owner's let in, 8 of 243 of the others'. Whoever is refused is asked about again when they go on talking.

What it costs:

| | |
|---|---|
| Processor, in silence or steady noise | 0.02% of one core, because the small model sleeps |
| Processor, while somebody talks without a pause | 2% of one core; 3 to 5% on a busy PC |
| One look of the big recogniser | 0.14 s; 0.36 s on a busy PC |
| Memory | about 50 MB |
| The microphone's thread, for each 10 ms of sound | 0.3 µs on average, 2.6 ms at most: it only copies |
| From the end of the phrase until Cue shows that it listens | about 0.4 to 1 s, added up from the parts. The sound of that time is kept, so nobody has to wait for it |

The battery was not measured. The microphone itself, which is on all day, is not in these numbers.

## A head start, and the whole of one day's work (2026-12-30)

On the owner's laptop (Core Ultra 7 155H, 16 GB, Windows 11, one screen of 1920 x 1200 at 150 %), while other work loaded it heavily. Claude Code 2.1.358.

**The head start.** All of Cue with its real ears, a pretended microphone that speaks "Tell me something nice about Mondays." after a tap, and a pretended Claude that thinks for
500 ms (`WholeChecks.AHeadStartBeginsInThePause`), twice each way, in turn:

| | The answer stands, after the take has ended |
|---|---|
| With a head start, the take ends after 2 s of silence | 0 and 11 ms |
| Without | 506 and 519 ms |
| With a head start, the take ends after the usual 0.9 s | 198 and 484 ms |
| Without | 507 and 515 ms |

- With the usual silence the head start had 250 to 310 ms and not 500, because the decode of the pause took 450 to 620 ms on the loaded PC: the words of a pause are known that
  much after the last one, and Claude is asked only then. So what the head start gains is the silence after a tap less the decode of the pause, and every millisecond off that
  decode is one off every request. The first of the four was slower still: its first read of the screen took 277 ms.
- With a key that is held, the gain is the time between the decoded pause and the key coming up. It was not measured with a person.
- How often a head start is adopted, and how often two are thrown away in one take, will show in the owner's log ("ahead by", "head start dropped").

**The evals** (real Claude on the pretend desktop, 280 scenarios once each, `--parallel 6`, on the same loaded PC):

| | Passed | First step, middle | 9 of 10 within | Turns | For all |
|---|---|---|---|---|---|
| `main` before this day | 277 | 858 ms | 2087 ms | 2.6 | $1.78 |
| With the fixes, the head start and the second brain | 276 | 930 ms | 2009 ms | 2.7 | $1.61 |
| With everything | 277 | 763 ms | 1875 ms | 2.6 | $1.62 |

The differences are chance: the two that failed only in the second row passed 6 of 6 afterwards on both builds. Wrong in every row: the time "there" in "what's the capital of
Australia and what time is it there" (the router answers "what time is it in Canberra" by itself now, but not a question in two parts), and "what does this button do?", which is
hovered over first. The evals type their requests, so they say nothing about the head start.

**Real Claude, real Edge** (`LiveChecks.FiveInEdge`): five people from a list into a form, 5 of 5 right, the request took 32.6 s in 5 turns and 69 steps. Each look at the page
between two saves took 230 to 290 ms.

**Words that need no Claude, on a real page** (`WholeChecks.NamesAndNumbersNeedNoClaude`): "click Press me" 0.8 to 1.1 s the first time (the first read of a page) and "check Send
news" 0.2 to 0.6 s after it; "show numbers" 0.1 to 0.2 s for 27 numbers; the number of the box 0.2 to 0.3 s until the box is unticked; no turn of Claude. In the first picture of
the real page the numbers of the fields covered the last letters of the labels before them, so a field has its number inside now, at its right end.

**Not run on this laptop:** the checks that open Notepad. Windows 11's Notepad comes back with the owner's own unsaved tabs, and the fence refused to type into them, as it should.
`ScreenInputChecks.PagesOfACrowdedPage` fails here on `main` as well, 2 of 2: the window of the check is taller than this screen.

## Other speech models (2026-12-30)

Is another recogniser more accurate or faster than Parakeet TDT 0.6b v2 (int8), on this laptop, through sherpa-onnx? 1,060 clips: LibriSpeech test-clean and test-other, the
same with noise 10 dB below the voice, 80 command sentences in two synthetic voices with a noisy copy, the owner's three takes with words and their seventeen without. Wrong words
in percent; times with four threads, in turn with v2, on a PC at 1 to 100 % load.

| Model | Clean | Other | With noise | Commands | Words out of 17 silent takes | Time against v2 |
|---|---|---|---|---|---|---|
| **Parakeet v2 int8 (in use)** | 1.97 | 4.83 | 5.37 | 6.79 | 0 | 1 |
| Cohere Transcribe 2.0 Nano int8 | 2.02 | 5.50 | 4.99 | 6.37 | 0 | about 0.7 |
| Parakeet Unified, not streaming (368 clips) | 2.71 | 3.61 | 5.86 | 6.06 | 0 | |
| Parakeet Ultra (368) | 2.57 | 3.31 | 6.37 | 6.36 | 3 ("Oh") | |
| Parakeet v3 (368) | 3.14 | 3.91 | 6.22 | 6.67 | 0 | |
| Nemotron streaming, 560 ms (163) | 5.08 against 3.48 for v2 on the same clips | | | | | 0.34 after the pause, at three times the processor |
| Moonshine v2 base (368) | 7.85 | 18.80 | 18.01 | 7.88 | 0 | 0.36 |

- **v2 stays.** Clip by clip on real speech, Cohere is a tie (363 wrong words against 364), Unified and Ultra are no better within chance, v3 is worse, and the one true streaming
  model is clearly worse (1.6 points) and not instant: it needs 140 to 290 ms after the pause of a 3 s take, and a stream that was finished cannot go on when the owner does.
- **Two models**, a small one for the live words and the head start and v2 for the final ones, would throw away one head start in four or five: the small one gives v2's words in
  75 % of real utterances (Nemotron) or 51 % (Moonshine).
- **Cohere Nano** is worth another look once sherpa-onnx's package can load it (2.0.4 gives empty text): the same accuracy at about 0.7 of the time, for 0.4 GB more memory.
- **How long v2 takes here**, with the 0.82 s of silence that the listener puts around a clip, middle and best of 35 runs: 2 s of speech 494 and 286 ms, 3 s 660 and 399 ms,
  5 s 968 and 546 ms, 8 s 1265 and 874 ms. One run of 3 s took 3.2 s: the PC was that busy.
- **Hotwords** still need a beam search. With sherpa-onnx 2.0.4 that search invented words in 7 of 17 silent takes and wrote "Open Spotify. Open Spotify. Open Open Spotify." once.
- **Not measured:** the graphics chip and the NPU (sherpa-onnx's builds for Windows know only the processor and CUDA), Whisper turbo, Canary, v2 in 16 or 32 bits. A better int8 of
  v2, with its convolutions left in 32 bits as v3 and Ultra have them, is the best lead that nobody has tried: the project reports 5.41 to 4.49 % for v3 from that alone.
- A synthetic voice drops and slurs words itself, and three takes say little about the owner's voice. The harness and every transcript were kept outside the repository.

## Decoding faster (2026-12-30)

The owner's laptop: Core Ultra 7 155H, 6 fast cores with two logical processors each, 8 slow and 2 very slow ones, 16 GB, plugged in. Other programs kept it 30 to 100 % busy, except where a quiet PC is named, so old and new took turns, and the ratio is
always between runs of the same round. The program that measured had no window, and another program was in front (`GetForegroundWindow` was asked). The sound is real read speech (LibriSpeech) with the listener's silence around it.

**Before and after on a busy PC**, ten rounds, each with a recogniser loaded anew. Times are ms, median (best):

| Speech | Time before | after | after / before | Processor time before | after |
|---|---|---|---|---|---|
| 2 s | 434 (287) | 271 (210) | 0.60 | 4188 | 1554 |
| 3 s | 567 (451) | 326 (253) | 0.56 | 4312 | 1867 |
| 5 s | 849 (554) | 480 (399) | 0.59 | 5586 | 2836 |
| 8 s | 1266 (741) | 689 (591) | 0.52 | 7141 | 3961 |

The new way was faster in all 40 pairs.

**On a quiet PC the gain is small.** Later the other programs were nearly still (2 to 7 % busy, with the test itself 12 to 39 %), and the same was measured again, 10 to 28 pairs for each length:

| Speech | Time before | after | after / before | Processor time before | after |
|---|---|---|---|---|---|
| 2 s | 205 (189) | 177 (161) | 0.87 | 2430 | 1039 |
| 3 s | 256 (234) | 247 (218) | 0.93 | 2828 | 1250 |
| 5 s | 375 (349) | 330 (303) | 0.89 | 3640 | 1852 |
| 8 s | 535 (516) | 502 (449) | 0.95 | 4274 | 2641 |

The new way was faster in 54 of 64 pairs, for 3 s only in 19 of 28. So most of what is won is that other programs no longer hold a decode up, and that it needs 0.43 to 0.62 of the processor time. With four threads the short wait and the fast cores gain nothing here (1.03);
eight take 0.90 of the time of four.

**The words are the same in all 1,060 clips** (real speech, spoken commands, both with noise, silence). Three takes of the owner that have words, six times each through the whole listener with the old
and the new program: the last decode took 0.65, 0.66 and 0.70 of the time, with the same words. Twice each on the quiet PC it was 0.84 to 0.98.

**What the threads do while they wait.** The recogniser is three models, each with threads of its own, and ONNX Runtime's threads wait for work in a busy loop. One recogniser each, on the fast cores with priority, 3 s and 8 s of speech, against the old way:

| Wait | Threads | 3 s, processor time | Time, both lengths, against before |
|---|---|---|---|
| as installed | 4 | 4524 | 1.00 (Windows chooses the cores) |
| none | 4 | 1391 | 0.81 |
| until the model is done (`force_spinning_stop`) | 4 | 1578 | 0.73 |
| 1 ms | 4 | 1219 | 0.60 |
| **0.2 ms** | 4 | 1164 | 0.67 |
| none | 6 | 1133 | 0.63 |
| 0.2 ms | 6 | 1438 | 0.56 |
| none | 8 | 1250 | 0.56 |

- These are six rounds on a busy PC, so differences below 0.1 say nothing. 0.2 ms was taken because with four threads, which most PCs get, none at all was slower; with eight it makes no difference.
- **How many threads.** With the long wait more threads are worse: one clip of 3 s took 426 ms with four, 532 with eight, 968 with twelve and 15 s of processor time. With the short one eight took 0.74 of the time of four (ten rounds, four
  lengths) and 0.86 of the time of six (18 pairs). Twelve were no better than eight in the one round they had.

**Which cores.** One recogniser with four threads, switched between these ways in turn, ten rounds, the wait as installed:

| | Time against before |
|---|---|
| As before: Cue asks Windows for full speed (`Win32.FullSpeed`) | 1.00 |
| Windows decides for itself | 1.12 |
| The thrifty mode for programs in the background | 1.51 |
| Only the fast cores | 0.99 |
| Only one logical processor of each fast core | 1.25 |
| A little priority (`ABOVE_NORMAL`) for the recogniser's threads | 0.76 |
| **Priority and only the fast cores** | 0.64 |

- `Win32.FullSpeed` has been there since the first version and earns its keep. It says nothing about which cores: four busy threads of such a program ran on slow ones for 36 % of the time, and for 34 % in the other two modes.
- The fast cores alone gain nothing on a busy PC, because everybody wants those. With priority they take the four threads from 0.76 to 0.64. With six
  threads and the short wait it was 0.88 of the time on all cores, but the middle half of the pairs goes from 0.71 to 1.14.

**What it costs.** A thread with 9 ms of work every 16 ms, as a window that moves has, beside decodes without a break, three times 4 s: late in 8, 10 and 29 % of its turns with the new way, in 11, 43 and 44 % with the old one, and in 10, 12 and
20 % with no decode at all. The processor time of a decode is 0.37 to 0.55 of before. What that is in battery could not be measured: the chip's own counter showed about 33 W with decodes and without, and the difference for one decode came out
between -0.4 and 0.4 J the old way and between -0.2 and 2.6 J the new way. So nothing here shows that the new way takes less energy, and fast cores with priority may well take more for each second.

**A pause that waits.** While a decode for the live words ran, the one for a pause had to wait for it. By the listener's rules on 553 pauses of real speech that was so in 27 %, for 143 ms or more in one of ten (39 ms over all pauses). Now both
run at once, with eight threads and 3 s of speech, eight times each:

| The live decode is done to | Pause alone | after the other | beside the other | |
|---|---|---|---|---|
| 20 % | 337 | 651 | 422 | 0.65 |
| 50 % | 352 | 527 | 401 | 0.76 |
| 80 % | 346 | 430 | 362 | 0.84 |

By the same rules the words are there 364 ms after a pause instead of 397 on average, and in nine of ten within 507 instead of 568. The live decode itself takes a tenth longer. On the quiet PC (ten times each) the ratios are 0.81, 0.90 and 1.01:
there is less to wait for. A gap of one frame between two
words is now more often seen as a pause, because nothing holds the pause back: 280 of 3,000 made takes instead of 165 to 221. The words at the end were right in all of them.

**The silence around a clip.** Its 0.82 s cost 73 ms of 401 (3 s of speech, 16 rounds), as much for each second as speech does. With 250 ms before and 160 ms after the speech
instead of 500 and 320 a decode would take 346 ms instead of 401. On the 1,060 clips real speech has 358 wrong words of 8,304 instead of 364, but the spoken commands 132 of 1,884 instead of 130 (the 95 % range of the difference: 0.32
points better to 0.55 worse). Neither makes words from silence. That is not clearly as accurate, so the silence stays as it is.

**The natural voice** gains from the short wait too. Sixteen times each, a sentence of two words and one of sixteen, median ms:

| Threads, wait | Short | Long | Processor time, long |
|---|---|---|---|
| 2, as installed (before) | 408 | 909 | 3102 |
| 4, as installed | 569 | 1030 | 7062 |
| 2, 0.2 ms | 457 | 924 | 1398 |
| **4, 0.2 ms** | 301 | 627 | 2024 |

On the quiet PC the last row against the first is 120 against 145 for the short one and 228 against 323 for the long one. With priority and the fast cores it would be another tenth or so; that was not built. The voice gate and the speaker model have one thread, so there is nothing in them that waits.

**Tried and dropped**

- A second decode to warm the model: the first one after a load took 341 ms without any warming and the fourth 327.
- `session.dynamic_block_base=4`, meant for uneven cores: 0.99. `session.set_denormal_as_zero`, for the silence: 0.97. Both are noise.
- ONNX Runtime maps a model into memory only in its own file format, which would be another file to download. sherpa-onnx has no way to stop a decode, so one that is out of date runs to its end.
- The settings go to sherpa-onnx in a file, and it cannot open one whose path has other than ASCII letters: then the threads wait as installed. It does not find a model in such a folder either, with or without the settings (tried with
  `Jürgen`, `Łukasz` and `日本`), so there the words do not come at all, as before.
- **Not measured**: on battery, in Windows' saver mode, on a chip with one kind of core or with fewer fast ones, and with the real microphone. There the rules are the old four threads, with the short wait and the priority.
