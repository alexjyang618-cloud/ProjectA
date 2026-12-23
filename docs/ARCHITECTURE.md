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
| `src/Cue.Core/Scenes` | `Cue.Core.Scenes` | `SceneStore`, `SceneDirector`, `SlotMath` |
| `src/Cue.App/Screen` | `Cue.App.Screen` | `Eyes : IEyes` (UI Automation, capture) |
| `src/Cue.App/Input` | `Cue.App.Input` | `Hands : IHands` |
| `src/Cue.App/Pc` | `Cue.App.Pc` | `Shell : IShell` (apps, windows, files, sound, PowerShell, weather) |
| `src/Cue.App/Voice` | `Cue.App.Voice` | `Keys : IKeys`, `Ears : IEars`, `Mouth : IVoiceOut`, `SpeechModels` |
| `src/Cue.App/Staging` | `Cue.App.Staging` | `SceneHost : ISceneHost` |
| `src/Cue.App/Ui` | `Cue.App.Ui` | `Stage : IStage, IAsker`, settings, welcome, tray |
| `tests/Cue.Core.Tests` | | xUnit, runs anywhere |
| `tests/Cue.Evals` | | Real Claude against a pretend desktop: does it do the right thing, how fast, how much |
| `tests/Cue.WindowsCheck` | | The real app parts on a real Windows desktop, in CI, with screenshots |

`Cue.Core` never touches a Windows API, so everything that thinks can be tested on any machine.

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
