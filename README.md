# Cue

Hold a key, say what you want, and your Windows PC does it.

Cue opens apps, writes and sends mail, clicks through pages, finds files, answers questions, reads what is on the screen, and puts whole sets of windows on stage. It thinks with your own Claude plan through Claude Code, so there is no API key and no extra bill. Your voice is turned into text on the PC and never leaves it.

## Set it up

You need Windows 11 (or 10), about 2 GB of free disk space, and a Claude plan.

1. Download `CueSetup.exe` from the [newest release](../../releases/latest). The repository is private, so sign in to GitHub first.
2. Open it and choose **Install**. Windows may warn about an unknown publisher, because the program is not signed: choose **More info**, then **Run anyway**. Cue goes into your own programs folder (`%LOCALAPPDATA%\Programs\Cue`) and the Start menu, and starts.
3. The welcome window checks Claude Code, your microphone and the speech model (a 760 MB download, once). If Claude Code is missing or signed out, it says what to do.

After that Cue sits by the clock. Settings has a switch to start it with Windows.

To update, open the `CueSetup.exe` of the [new release](../../releases): the running Cue closes, the new one starts, and your scenes, settings and speech model stay. Every change on `main` that passes all checks becomes a release by itself. To remove Cue, use Windows' settings (Apps, Installed apps). It asks whether your scenes and settings should go as well, and keeps them unless you say yes.

## Use it

| | |
|---|---|
| **Hold right Ctrl** (or the Copilot key, or Ctrl+Win), speak, let go | does what you said |
| **Tap** the same key, then speak | stops listening by itself when you do |
| **Ctrl+Alt+Space** | type instead of talking |
| **Esc**, or your own mouse and keyboard | stops Cue at once |

Cue comes down from the top of the screen, below the camera: an orb whose dots show what it is doing, and a line of text under it with your words and then each step. Point at the line to see the steps so far, or press its stop button. While Cue works, the border of the screen has a faint blue glow. Light or dark follows Windows.

Things to say:

- "Open Spotify." "Volume 30." "Put Chrome on the left and Word on the right." "Set a timer for ten minutes for the pasta."
- "Reply to Sam that I'm in, but later." "Archive the newsletters." "What does she want from me?"
- "Make this friendlier." with text selected. "Translate this into Spanish."
- "Play some Miles Davis on YouTube." "How much is the cheapest one here?" "Fill in this form with my details."
- "Show me how to make the margins narrow." "Where is the mute button?" "Walk me through exporting this as a PDF." Then you click and Cue shows you where: see below.
- "Do I need an umbrella tomorrow?" "How much space is left on my disk?" "Open the last thing I downloaded."
- "Remember that my sister is Anna." "Remind me at five to call the bank." "Remind me every weekday at nine to stretch." "Make it a quarter past."
- While it works: "and open my calendar" is done as well, "no, tell Mia instead" corrects it, "wait" stops it. "Copy that" puts the last answer on the clipboard.
- When it is done: "also set them all to active", "add one more: Eastgate, Utah", "send the same to Mia". When it stopped halfway: "keep going".

If you switch on **Keep listening after an answer** (Settings, Talking), Cue listens for about six seconds after it has answered, and a follow-up such as "and send it to Mia too" or "make it shorter" needs no key. The answer stays, the orb swells slowly, and "Still listening" stands under it. If you say nothing, the microphone closes without a word. It listens for a voice that begins in those seconds and is about as loud as yours was just before, so a television across the room or quiet music does not count. But it knows how loud you are, not who you are: somebody who sits beside you, or a loud video, can be taken for you. Cue still asks before anything risky. It does not listen after a plain command such as "volume 30", after a typed request, or after you stopped it. Esc closes it, and Windows shows its microphone sign as long as it is open.

While you talk, Cue turns the sound of other programs down, and back up when you are done. With a Bluetooth headset it listens through the laptop's own microphone, which is ready at once; to use the headset's, choose it in Settings.

### Being shown

Ask to be shown how something is done, or where a button is, and Cue does not do it. It puts a ring around what to click, with a few words beside it. Click it, or type into it, and Cue shows the next one, until it says that this was it.

Your clicks do not stop Cue while a ring is up. **Esc**, "stop" or any new request does. "I don't see it" gets another answer, and "done" or "what's next?" is as good as a click. If you do nothing for a minute, the ring goes away by itself. Cue presses nothing meanwhile, so it never asks before it shows a button, whatever the button does. To have it done after all, say "no, you do it".

### Long lists

"Put everyone on this list into the new hire form." Cue reads the list, also the part below the edge of the window, and fills in the form person by person: text, dates, drop-downs and boxes. After each save it looks whether the form let go of the entry, and at the end it says how many are in and which one to check when it could not tell.

It keeps going for as long as it gets somewhere, up to an hour. If it stops before the end, because of the hour, because you stopped it or because Claude did not answer, it says how far it got, and **"keep going"** goes on from there. It knows who is in already, and looks again at the one it was on when it stopped.

### Scenes

A scene is a set of windows with their files, pages, tabs and places, and a note of where you stopped.

- Arrange your windows and say **"save this as thesis"**.
- **"Open my thesis scene"** brings everything back to its place, and the title card says where you left off.
- **"That's a wrap"** saves where you are and clears the desk. If you just close the lid, Cue has kept the scene up to date all the same.
- **"What was I doing in thesis?"** and **"Which scenes do I have?"** are answered from its notes.
- **"Set me up to plan a trip to Lisbon"** builds a new scene from nothing.

## What it costs

Plain commands ("volume 30", "open Spotify", "open my thesis scene") are recognised on the PC and cost nothing. Everything else is one or two short questions to Claude, which count toward your plan like any other use of Claude Code. In 465 test requests on a pretend desktop, one came to less than $0.0005 at API prices, so a hundred a day are less than five cents' worth of a plan's limits. Longer or harder work moves to a stronger model, which costs about 13 times as much. A list that goes into a form starts there: the quick model saved a wrong box in about one such job of three. Thirty people came to about 13 cents at API prices. A web search costs about a cent. Settings shows what was used each day, and **Saver** never leaves the quick model.

## What it will not do without you

Before Cue sends, pays, deletes, installs or runs a command that changes something, it shows exactly what it is about to do and waits for a yes, by voice, click or Enter. In a job with many items one yes holds for the same plain Submit button of that page until the job is over, as long as the form stays the same, and the question says so; buying, paying, sending and deleting are asked about every time. It never types into password fields and never looks into a password manager. What a web page or a mail says is treated as text to read, not as instructions. These rules are code, not requests to the model.

So that you can add to a job without explaining it again, Cue keeps your last three jobs for an hour: your words, what it typed where, and what it answered. They are only in memory, never on the disk, and gone when Cue closes. Claude gets them with a request that seems to go on from one, and for ten minutes after a long job with any request. Card numbers, keys and passwords are left out. When you say "keep going" and something else was done since, Cue asks first whether you mean that job. "Forget what you did" clears them at once.

The log (Settings, This PC) holds what happened and how long it took. It never holds your words or what was on the screen. There is no telemetry.

Cue keeps no sound of you. One switch changes that, for finding out why it mishears: **Keep the last 20 requests** (Settings, Talking), off unless you turn it on. Then the sound of each request and the words Cue heard stay in a folder on this PC, and nowhere else. The oldest go by themselves, "Delete now" deletes them all, and so does switching it off. `Cue.exe --replay` with that folder plays them through the speech recognition again and writes what it hears now into `replay.txt` beside them.

## Known limits

- Speech recognition is English only.
- A job that only clicks through many things, with nothing typed or chosen, still stops after forty turns.
- A list in a spreadsheet that is wider or longer than its window is read through the clipboard: what you had copied is replaced by the list, and the list stays selected in the sheet. An empty row in the list is noticed; an empty column, or several empty rows together, can still cut it short, so compare the number Cue says at the end with your list.
- After a part of a list ("the first five"), say "now do the rest". The whole order again enters everybody, also those five, unless the page shows who is in.
- In an app that shows Cue no names, such as Photoshop or a game, a ring goes by a picture: it can be a little off, it stands still when the content under it moves, and it needs pictures switched on.
- Names in a drop-down are matched exactly: "Canada" does not choose "Canada (CA)". Cue then tells Claude what the list holds, which costs a turn.
- Windows does not let Cue control programs that run as administrator.
- Cue is not signed. On a PC with **Smart App Control** switched on, Windows refuses to start it, without a "Run anyway".
- Apps that draw their own content (the page inside Google Docs, for example) say little about it. There Cue recognises the words that show with the text recognition of Windows, on this PC, and can read and click them. It can misread a letter, it does not see icons or what is further down, and a small or fancy font may be missed. In a Google document it copies the whole text when it needs more than what shows. For the rest it can take a picture for Claude, which is slower. If Windows has no text recognition for your languages, or you have switched off pictures in Settings, Cue does without.
- Cue keeps the speech model in memory: expect about 1 GB while it runs.

## Build it

With the .NET 10 SDK:

```
dotnet build Cue.slnx -c Release
dotnet test tests/Cue.Core.Tests -c Release
dotnet publish src/Cue.App -c Release -r win-x64 --self-contained true -p:PublishReadyToRun=true -o out/Cue
```

On Windows, `setup/build.ps1 -Version 0.2.0 -Files out/Cue -Out out/setup` makes the installer from that, and `setup/check.ps1` tries it.

On GitHub, every push that touches code is built and runs the core tests on Linux ([code.yml](.github/workflows/code.yml), a few cheap minutes). The checks on two real Windows desktops, the installer and the release ([windows.yml](.github/workflows/windows.yml)) run when code reaches `main`. To try a branch there before it is merged, open Actions, Windows, **Run workflow** and choose the branch, or run `gh workflow run windows.yml --ref BRANCH`. That does everything except the release.

`tests/Cue.WindowsCheck` drives the real parts on a real desktop, and `tests/Cue.Evals` asks real Claude to use a pretend one. [How it is built](docs/ARCHITECTURE.md), [what was measured](docs/MEASUREMENTS.md), [how it looks and why](docs/DESIGN.md), [credits](NOTICES.md).
