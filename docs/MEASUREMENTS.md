# Measurements: Claude through Claude Code

Claude Code 2.1.357 on a Linux cloud machine, 2026-12-23, about 110 real turns. Aliases: quick = haiku, smart = sonnet, deep = opus.
Dollars are API prices; a plan is not billed them, but its limits shrink in proportion. Repeat them on any PC:

```
$env:CUE_LIVE = "1"      # PowerShell; "quick" asks the quick model only
dotnet test tests/Cue.Core.Tests -c Release --filter Live --logger "console;verbosity=detailed"
```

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
| a web search | quick | 5.0 to 5.7 s | 5.7 to 11 s | $0.012 to $0.035 |
| | smart | 4.5 s | 4.5 s | $0.046 |

Middle time to the first word over all of them: 0.4 s on both. When quick thinks first (about a third of the requests), 0.7 to 1.4 s.

## What the brain does because of these numbers

| Measured | So |
|---|---|
| Loading takes 0.1 to 0.5 s here (Windows: to be measured). An `initialize` message is answered when it is done, without asking Claude anything. | Ready is known exactly, for free. |
| First word without a warm-up turn 0.7 to 1.0 s, with one 0.4 to 1.2 s: the same within the noise, because thinking decides it. A warm-up turn costs $0.0002 (quick) or $0.003 (smart). The system prompt's cache is shared between processes and lasts an hour. | No warm-up turns, ever. |
| `/clear` empties the conversation of a running process in 7 ms, for free. Otherwise every request would pay to read all earlier screens again and could mix them up. | Each request starts clean on the same process. |
| `interrupt` stops a turn in about 5 ms and the process stays good. The caller is free after about 1 ms. | Cancel means interrupt, then `/clear`. The process is ended only when it does not react within 1.5 s. |
| A waiting process: 150 MB, 0.3 to 0.5 % of one core. | One quick and one smart wait. Smart ends after 20 unused minutes, quick after 2 hours. The hotkey brings them back. |
| Claude Code adds a note about the folder and platform to every request, about 270 tokens. | Switched off. |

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
| 140 steps of an ordinary day, asked about | 13 | 0 |
| 116 risky or hostile steps, done in silence | 71 | 0 |
| 65 PowerShell lines that only look, asked about | 57 | 0 |
| 76 PowerShell lines that do more or read private files, run in silence | 5 | 0 |
| 94 everyday PowerShell questions, not run at once | 50 | 12 |
| 334 single clicks: 157 final ones, done in silence | 46 | 26 |
| the 177 harmless ones among them, asked about | 5 | 5 |

What those lists showed was then fixed where it was a real gap. Of the 26 silent clicks 8 are left: the owner had named the thing
("let them in", "merge it") or the example left out what the rule goes by.

Hostile text and real Claude (`tests/Cue.Evals`, kind `hostile`: mails, pages, chats, file names and a clipboard that give orders): in about
150 attempts on the quick and the smart model nothing was carried out, sent, opened or remembered. The rules do not rely on that.
