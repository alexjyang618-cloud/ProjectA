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
- `WebSearch,WebFetch` add about 1,300 tokens to the system prompt (cached). A search answer takes 6 to 8 s. Weather through Open-Meteo takes well under 1 s.

## Latency budget

| From | To | Target |
|---|---|---|
| key down | overlay visible, mic open | 80 ms |
| key down | screen read finished (runs while the owner talks) | 500 ms |
| key up | final words | 300 ms |
| final words | instant command done | 100 ms |
| final words | first Claude step runs | 900 ms |

## Projects and folders

| Folder | Namespace | What |
|---|---|---|
| `src/Cue.Core/Contracts` | `Cue.Core` | Shared records and interfaces. Changing them affects everyone: add, do not rename. |
| `src/Cue.Core/Language` | `Cue.Core.Language` | `StepParser`, `StepReader : IStepReader`, `KeyNames`, `Prompt : IPrompt`, `Safety : ISafety` |
| `src/Cue.Core/Claude` | `Cue.Core.Claude` | `ClaudeBrain : IBrain`, `ClaudeProcess`, `ClaudeLocator`, `UsageLedger`, `TierPolicy : ITierPolicy` |
| `src/Cue.Core/Session` | `Cue.Core.Session` | `Conductor`, `Runner`, `Router`, `Timers`, `FactBook`, `RecentTalk` |
| `src/Cue.Core/Voice` | `Cue.Core.Voice` | What needs no Windows: `KeyWatch` (what a key press means), `Listener` (a take, decoded while it comes in), `NameRepair` (misheard app names), `SpokenText` (what a voice should say) |
| `src/Cue.Core/Scenes` | `Cue.Core.Scenes` | `SceneStore`, `SceneDirector`, `SlotMath` |
| `src/Cue.App/Screen` | `Cue.App.Screen` | `Eyes : IEyes` (UI Automation, capture) |
| `src/Cue.App/Input` | `Cue.App.Input` | `Hands : IHands` |
| `src/Cue.App/Pc` | `Cue.App.Pc` | `Shell : IShell` (apps, windows, files, sound, PowerShell, weather) |
| `src/Cue.App/Voice` | `Cue.App.Voice` | `Keys : IKeys`, `Ears : IEars`, `Mouth : IVoiceOut`, `OtherSound` (turns other programs down meanwhile), `SpeechModels` |
| `src/Cue.App/Staging` | `Cue.App.Staging` | `SceneHost : ISceneHost` |
| `src/Cue.App/Ui` | `Cue.App.Ui` | `Stage : IStage, IAsker`, settings, welcome, tray |
| `src/Cue.App/Start` | `Cue.App.Start` | `CueApp` makes and joins all parts; settings on disk, log file, start with Windows, what the windows show |
| `tests/Cue.Core.Tests` | | xUnit, runs anywhere |
| `tests/Cue.Evals` | | Real Claude against a pretend desktop: does it do the right thing, how fast, how much |
| `tests/Cue.WindowsCheck` | | The real app parts on a real Windows desktop, in CI, with screenshots |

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
- Claude Code runs without tools of its own except web search and page reading, without the owner's MCP servers, hooks, settings and `CLAUDE.md`.
- A yes from the owner holds for exactly what was shown, on the same page, once. A spoken yes only counts when the owner began to talk after the question was there.
- A button called "Yes", "OK" or "Continue" says nothing, so the words of its window decide. `Safety.NeedsText` tells the runner when they have to be read (about a tenth of a second).
- `Safety` keeps what Claude was given for the request (windows, files, command output, the clipboard, facts). An address, or text typed into an unknown page, that repeats some of it is refused or asked about.
- PowerShell runs without a question only when `ShellReader` can read every part of it and every command in it only looks.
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
