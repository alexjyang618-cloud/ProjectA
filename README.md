# Cue

Hold a key, say what you want, and your Windows PC does it.

Cue opens apps, writes and sends mail, clicks through pages, finds files, answers questions, reads what is on the screen, and puts whole sets of windows on stage. It thinks with your own Claude plan through Claude Code, so there is no extra bill. If you have no plan, it thinks with an API key of yours instead, and you pay for each request. Your voice is turned into text on the PC and never leaves it.

## Set it up

You need Windows 11 (or 10), about 2 GB of free disk space, and a Claude plan **or** an API key for Claude.

1. Download `CueSetup.exe` from the [newest release](../../releases/latest).
2. Open it and choose **Install**. Windows may warn about an unknown publisher, because the program is not signed: choose **More info**, then **Run anyway**. Cue goes into your own programs folder (`%LOCALAPPDATA%\Programs\Cue`) and the Start menu, and starts.
3. The welcome window checks Claude Code, your microphone and the speech model (a 760 MB download, once). If Claude Code is missing or signed out, it says what to do. To go without Claude Code, choose **Use an API key instead** there and paste your key.

After that Cue sits by the clock. Settings has a switch to start it with Windows.

To update, open the `CueSetup.exe` of the [new release](../../releases): the running Cue closes, the new one starts, and your scenes, settings and speech model stay. An older `Cue.exe` that is still in Downloads never replaces a newer one. Every change on `main` that passes all checks becomes a release by itself. To remove Cue, use Windows' settings (Apps, Installed apps). It asks whether your scenes and settings should go as well, and keeps them unless you say yes.

### With an API key

You get a key at [platform.claude.com](https://platform.claude.com), where the account needs some credit first. Paste it in the welcome window, or later in Settings, This PC, under **Think with**, and press **Check**: that asks for nothing and costs nothing. Cue keeps a key that works on this PC, encrypted for your Windows account, and sends it to Anthropic only. "Remove the key" deletes it. Without a kept key, Cue takes the one in the variable `ANTHROPIC_API_KEY`, but only while "An API key" is chosen. You can go back to Claude Code at any time, and the next request already uses it.

This way is new. It was tested against a pretend server, **not yet against the real API**, so expect a rough edge there.

## Use it

| | |
|---|---|
| **Hold right Ctrl** (or the Copilot key, or Ctrl+Win), speak, let go | does what you said |
| **Tap** the same key, then speak | stops listening by itself when you do |
| **Say "Hey Cue"** and go on speaking | the same with no key, once you have switched it on (Settings, Talking, "Wake word") |
| **Hold Alt+Win**, speak, let go | types your words where the cursor is, without Claude unless you want it |
| **Ctrl+Alt+Space** | type instead of talking, or put right what Cue has just heard |
| **Esc**, or a click or a key in the window Cue works in | stops Cue at once |

Cue asks Claude as soon as you pause, so its first step often comes right after your last word; nothing happens before you are done, and if you go on talking, that answer is thrown away. That uses a little more of your plan, or costs a little more with an API key. Settings, Talking has a switch for it.

Cue comes down from the top of the screen, below the camera: an orb whose dots show what it is doing, and a line of text under it with your words and then each step. Point at the line to see the steps so far, or press its stop button. While Cue works, the border of the screen has a faint blue glow, and it works with a small blue pointer of its own. Yours stays with you: you can go on in any other window while Cue clicks and types in its own. A click or a key in the window Cue works in means that you take over, and it stops. For a few steps Cue needs that window in front; then it waits until you pause, brings it forward for about half a second and gives you yours back, with everything you typed meanwhile. Only for dragging something, and for menus that open when a pointer rests on them, does it borrow your pointer for a second or so, because Windows has no other. Click meanwhile and you have it back, and Cue tries again later. The blue pointer is there only while Cue acts or shows you something, and Settings, This PC has a switch for it. The orb and the text are of glass: what is behind them shows through, blurred. Windows does the blurring, and Cue does not look at your screen for it. With "Transparency effects" switched off in Windows they are plain. Light or dark follows Windows.

Things to say:

- "Open Spotify." "Volume 30." "Put Chrome on the left and Word on the right." "Close my browser."
- "Reply to Sam that I'm in, but later." "Archive the newsletters." "What does she want from me?"
- "Make this friendlier." with text selected. "Translate this into Spanish." "Put it back" brings back the text that Cue just replaced.
- "Play some Miles Davis on YouTube." "How much is the cheapest one here?" "Fill in this form with my details."
- "Show numbers", then "twelve": presses anything on the screen by its number, also what has no name. See below.
- "Show me how to make the margins narrow." "Where is the mute button?" "Walk me through exporting this as a PDF." Then you click and Cue shows you where: see below.
- Done at once, without Claude: "Click Save." "Open the File menu." "Check Remember me." "Press control C." "Print this." "New folder." "Open Spotify and Notion." A button is clicked by its name when exactly one has that name, and a risky one asks first as always.
- Answered at once: "What time is it in Tokyo?" "What's 72 Fahrenheit in Celsius?" "How many days until Christmas?" "Will it rain tomorrow?"
- "Do I need an umbrella tomorrow?" "How much space is left on my disk?" "Open the last thing I downloaded." "Select the first three files."
- "Remember that my sister is Anna." "Remind me at five to call the bank." "Remind me every weekday at nine to stretch." "Make it a quarter past."
- "Set a timer for ten minutes for the pasta." "Add two minutes to the pasta timer." "Pause the timer." "What did I miss?" A timer rings until you say "stop", "okay" or "snooze for ten", press Esc or click, and falls silent after ten minutes.
- While it works: "and open my calendar" is done as well, "no, tell Mia instead" corrects it, "wait" stops it. "Copy that" puts the last answer on the clipboard.
- When it is done: "also set them all to active", "add one more: Eastgate, Utah", "send the same to Mia". When it stopped halfway: "keep going".

If Cue misheard a word, press **Ctrl+Alt+Space** right after you spoke: the box holds what it heard, so fix the word and press Enter. Up and Down go through your last requests. When the name of an app sounds wrong, Cue asks "Did you mean Dia?", and after your second yes it knows. Settings, Talking lists these names, and you can remove them.

A name that you put right in that box is learned: change "tell Prea I am late" to "tell Priya I am late", and Cue writes Priya from now on and says so once. It learns only a word of three letters or more that is no ordinary English word, that sounds like what was heard, and that stands in otherwise the same request. It learns nothing from a line with a password or a key in it that Cue recognises. The word is then under **Your words** (Settings, Talking), where you can remove it or add others yourself.

If you switch on **Keep listening after an answer** (Settings, Talking), Cue listens for about six seconds after it has answered, and a follow-up such as "and send it to Mia too" or "make it shorter" needs no key. The answer stays, the orb swells slowly, and "Still listening" stands under it. If you say nothing, the microphone closes without a word. It listens for a voice that begins in those seconds and is about as loud as yours was just before, so a television across the room or quiet music does not count. But it knows how loud you are, not who you are: somebody who sits beside you, or a loud video, can be taken for you. **Only my voice**, the switch below it, is for that: a follow-up then also has to sound like you. Cue downloads a small model (29 MB) and learns from the requests you hold the key for. Very short follow-ups are then refused more often. Cue still asks before anything risky. It does not listen after a plain command such as "volume 30", after a typed request, or after you stopped it. Esc closes it, and Windows shows its microphone sign as long as it is open.

If you switch on **Wake word** (Settings, Talking), "Hey Cue" does what a tap on the key does: "Hey Cue, what time is it?" in one breath, or "Hey Cue", a pause, and then what you want. If nothing comes after it, Cue goes away without a word. The first time, Cue downloads a small model (5 MB). From then on the microphone is open while Cue waits, so Windows shows its microphone sign all day, and it takes a little of the battery. Cue does not wait for the phrase while it works, speaks or rings, while the typing box is open, in a call, while the PC is locked, or when the microphone is a Bluetooth headset's; Settings says so then. When Cue has asked you something, "Hey Cue, yes" answers it; the phrase itself is never a yes. Anybody's "Hey Cue" wakes it, also one from a video. With **Only my voice**, two switches below it, the voice has to sound like yours, as far as Cue can tell from two short words. "Hey, queue ..." sounds the same as its name, so it wakes Cue too.

While you talk, Cue turns the sound of other programs down, and back up when you are done. With a Bluetooth headset it listens through the laptop's own microphone, which is ready at once; to use the headset's, choose it in Settings. If Cue often mishears you, press **Try them** beside "Find the best sound" (Settings, Talking) and read a few sentences aloud: Cue tells you which of the microphone's three sounds it understood best, and changes nothing until you press the button for it.

If Cue cuts off your last word because you let go of the key early, turn on **Finish my word when I let go early** (Settings, Talking). Cue then listens until that word is over, for about half a second at most. A television in the room can then add a word.

### Dictation

Hold **Alt+Win** and speak, and your words are typed at the cursor. This costs nothing, unless you switch on tidying (below). Tap the key instead, and it ends when you stop talking or press it again. Say "new line" or "new paragraph" for a break. Cue puts in commas and full stops by itself; if you say them all the same ("comma", "question mark", "open quote ... close quote"), you get the sign, unless the word could be meant ("a comma", "the trial period"). "Dash" always stays a word. "Um", "er" and a word you said twice while thinking ("can we we meet") are left out. Say "scratch that" (or "delete that", "undo that", "take that back", "never mind") with the same key and nothing else, and what you dictated last goes away again; say it once more for the piece before. That works for five minutes, as long as the piece still stands right before the cursor as Cue wrote it, and not in a terminal or on a page that draws its own text, such as Google Docs. Right after a dictation "undo that", "scratch that" and "take that back" work with the talk key too. Where there is no text cursor, your words go on the clipboard and Cue says so. The key can be changed in Settings, Talking.

**Tidy what I dictate** (Settings, Talking, off at first) sends a dictation of more than six words to Claude before it is typed. False starts go, "at five, no, six" becomes "at six", and the punctuation is put right. It uses a little of your plan, or costs a little with an API key, and takes about half a second. If Claude needs more than two and a half seconds, or gives back something that is not surely your text, you get your words as Cue heard them. What you dictate is never followed as an order. A very long dictation, or one with a key or a password in it that Cue recognises, is not sent.

### Point and ask

Rest the mouse on something and say "what is this?", "how much is this one?" or "delete this". Selected text comes first. After "what does this button do?" Cue asks the button for its tip and tells you. It presses nothing.

### Numbers

Say "show numbers", and everything in the window that can be pressed or typed into gets a small blue number, also the icons that have no name. Then say one: "twelve", "double click 12" or "right click 12". Cue presses it at once, without Claude, and the numbers come back on the page as it is then, so you can go on: "seven", "three".

They go away when you say "hide numbers", press **Esc**, ask for anything else, click or type yourself, or say none for half a minute. A number on Delete, Send or Pay asks what Cue always asks there. If the page has changed since the numbers came up, Cue presses nothing and shows new ones. Password managers and programs that run as administrator get none. In a password manager Cue clicks nothing by its name either.

### Being shown

Ask to be shown how something is done, or where a button is, and Cue does not do it. It draws a soft blue line around what to click, along its shape where it can (the heart, not a box around the heart), with a few words beside it, and its blue pointer flies there. Click it, or type into it, and Cue shows the next one, until it says that this was it.

Your clicks do not stop Cue while a line is up. **Esc**, "stop" or any new request does. "I don't see it" gets another answer, and "done" or "what's next?" is as good as a click. If you do nothing for a minute, the line goes away by itself. Cue presses nothing meanwhile, so it never asks before it shows a button, whatever the button does. To have it done after all, say "no, you do it".

### Reading aloud

"Read this to me" reads what is selected, or else the page. While it reads, say "pause", "go on", "skip", "go back", "again", "faster", "slower" or "stop". "Read it to me" after a long answer reads the answer. A very long page is read as far as Cue can see it, and Cue says so at the end.

### Quick notes

Say "note: call the bank about the card", "jot down ..." or "add milk to my notes", and the line is at the end of today's daily note in your Obsidian vault, without Claude. "What did I note today?" reads them back, and "undo that note" takes the last one away. Choose the vault, any other folder, or off in Settings, Memory.

### Routines

A routine is one name for several requests: "When I say focus time, open my thesis scene, set the volume to 20 and turn on do not disturb." Cue shows the steps and saves them after your yes. Then "focus time" does them one after another. "Which routines do I have?", "what does focus time do?" and "delete the routine focus time" work too, and Settings, Memory lists them. To change a step, say the whole routine again.

### On a schedule

Cue can do things by itself at a set time: "Every weekday at nine, run focus time." "Run wind down at ten tonight." "Every Monday at 9, open my planning scene." "In twenty minutes, pause the music." It says once what it will do and when, and sets it after your yes. If you say "at seven", it asks whether you mean the morning or the evening.

At that time you hear a chime and see what is coming, "9:00 AM, Focus time". For four seconds Esc, "stop" or "not now" calls it off this once, "okay" starts it at once, and "later" or "in twenty minutes" puts it off. Then it goes as if you had just said the words.

- It waits while you talk or type to Cue, while a request runs, in a call and while the screen is locked. If it cannot begin within five minutes of its time, it does not run at all; the same goes for a PC that was asleep. "What did I miss?" tells you which ones did not run and why.
- Only your routines and plain commands can be set, such as "volume 20", "dark mode" or "open Spotify". For anything that needs Claude, such as "at five, reply to Sam", Cue offers a reminder instead. A routine may have steps that need Claude.
- A schedule is never a yes. What Cue asks about, it asks at that time, and there only a click or a spoken yes counts, not Enter, because you may be typing somewhere else. If nobody answers within two minutes, it is not done and the routine ends.
- It never restarts, shuts down, signs out, sleeps or locks the PC at a set time, with any permission: open work could be lost while nobody is there.
- "What is scheduled?", "skip focus time tomorrow", "cancel the nine o'clock focus time". Settings, Memory lists them too. Deleting a routine also removes its times.
- It can be every day, every weekday, once a week or once a month, and Cue has to be running.

### Switches

- "Wi-Fi off." "Is Bluetooth on?" "Airplane mode." "Turn on night light." "Do not disturb." "How much battery is left?"
- "Play through the speakers." "Use the Jabra." "Which outputs are there?"
- "Restart." "Shut down." "Sign out of Windows." "Hibernate." Each of these asks first, unless you have switched that off.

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
- **"Bring back the old version of my thesis scene"** undoes the last change to its windows.

The tabs of Dia come back too, as far as their names can be matched to pages you visited; Cue tells you when some could not be saved. A scene may set the volume or dark mode, and when you leave it both go back to how they were, unless you changed them yourself. "What does wind down change?" tells you, and "this scene should not change the volume" ends it. If you go on to other work without a wrap, the scene ends by itself after a while and stays as it was.

## What it costs

Plain commands ("volume 30", "open Spotify", "click Save", "how many feet in a mile", "open my thesis scene") are recognised on the PC and cost nothing. Everything else is one or two short questions to Claude, which count toward your plan like any other use of Claude Code. In 465 test requests on a pretend desktop, one came to less than $0.0005 at API prices, so a hundred a day are less than five cents' worth of a plan's limits. Longer or harder work moves to a stronger model, which costs about 13 times as much. A list that goes into a form starts there: the quick model saved a wrong box in about one such job of three. Thirty people came to about 13 cents at API prices. A web search costs about a cent. An answer that was begun in a pause and thrown away because you went on talking counts too, twice per request at most; "Start before I finish" in the settings switches that off. Settings shows what was used each day, and **Saver** never leaves the quick model.

With an API key the same requests are billed to your API account for real, at about those prices: a twentieth of a cent for a short one, about a cent for a web search, more when a stronger model has to help. Settings then shows dollars and cents. Cue reckons them from a price list of its own, so what counts is the bill at platform.claude.com, where you can also set a limit for each month. Getting ready, checking the key and waiting cost nothing.

## What it will not do without you

Before Cue sends, pays, deletes, installs or runs a command that changes something, it shows exactly what it is about to do and waits for a yes, by voice, click or Enter. That is **Careful**, and you can have more or less of it.

| Settings, Permission | Cue asks before |
|---|---|
| **Full access** | nothing |
| **Payments and sending** | it pays or sends |
| **Careful** | it pays, sends, deletes, installs or runs something, or touches security and accounts |
| **Ask every time** | all of that, and once per request before anything else it does |

Below them is one switch for each kind of action, so you can make your own mix. A step that is two things, such as a Submit button at a checkout, is asked about when either is switched on. With **Full access** a web page or a mail that manages to trick Cue is not stopped by a question either. What Cue refuses, it refuses with every one of them.

In a job with many items one yes holds for the same plain Submit button of that page until the job is over, as long as the form stays the same, and the question says so; buying, selling, paying, sending and deleting are asked about every time. It never types into password fields and never looks into a password manager. What a web page or a mail says is treated as text to read, not as instructions. These rules are code, not requests to the model.

**Ask every time** asks "Go ahead with ...?" before the first step that changes something, and then does the request to its end; what is risky in it still gets a question of its own. Looking, reading and answering need none, nor does a command that Cue carries out without Claude, such as "volume 40" or "open Spotify": there your words are the yes. A routine is asked about once and not at each step, and "keep going" goes on with the yes you gave.

Restarting, shutting down, signing out and hibernating need your own words and a yes, and then wait ten seconds more: say "stop" or press Esc to call it off. "Forget everything" asks as well, and "undo that" brings the facts back for five minutes. A routine is never a yes: each of its steps asks what it would have asked if you had said it now, also when it runs on a schedule. Without a question before deleting, the one before a restart goes too, but not the ten seconds, and your words then have to be plain: "restart" or "turn off the PC", not "turn it off".

So that you can add to a job without explaining it again, Cue keeps your last three jobs for an hour: your words, what it typed where, and what it answered. They are only in memory, never on the disk, and gone when Cue closes. Claude gets them with a request that seems to go on from one, and for ten minutes after a long job with any request. Card numbers, keys and passwords are left out. When you say "keep going" and something else was done since, Cue asks first whether you mean that job. "Forget what you did" clears them at once.

What Cue learns is kept on this PC, in files of its own: the facts you told it, your timers and what they rang for, your routines, what is scheduled, the names it misheard, the words you corrected (with your settings), and a note that could not be written yet. Claude sees the facts with your requests. Beside most of them lies the version before, as `.bak`, so that a damaged file is not the end of it; a fact you had forgotten is in there until the next change. **Only my voice** keeps numbers that describe your voice, no sound and no words, and switching it off deletes them. Your last twenty requests, for the typing box, are only in memory, and so are the text "put it back" needs, the last five pieces you dictated, for "scratch that", and the sentences you read to find the best sound.

The log (Settings, This PC) holds what happened and how long it took. It never holds your words or what was on the screen. There is no telemetry.

With **Wake word** on, the microphone is open all day, so here is what happens to the sound. It stays on this PC. The last fifteen seconds are in memory, where new sound writes over them, and they are never on the disk, in the log or sent anywhere. A small model listens for "Hey Cue" in them. When it thinks that it heard it, Cue's own speech recognition reads the last two seconds again; if that says no, its words are thrown away on the spot, and the log only counts that it happened. Claude gets words only after "Hey Cue", as it would after a tap. Off, which it is until you switch it on, nothing listens, and the small model is deleted.

Cue keeps no sound of you. One switch changes that, for finding out why it mishears: **Keep the last 20 requests** (Settings, Talking), off unless you turn it on. Then the sound of each request, dictations too, and the words Cue heard stay in a folder on this PC, and nowhere else. The oldest go by themselves, "Delete now" deletes them all, and so does switching it off. `Cue.exe --replay` with that folder plays them through the speech recognition again and writes what it hears now into `replay.txt` beside them.

## Known limits

- The newest parts were built and tested without a Windows PC at hand: dictation, reading aloud, quick notes, the switches, Dia's tabs, "Only my voice", "Hey Cue", the numbers, and the blue line among them. Expect a rough edge there.
- Speech recognition is English only.
- A job that only clicks through many things, with nothing typed or chosen, still stops after forty turns.
- A list in a spreadsheet that is wider or longer than its window is read through the clipboard: what you had copied is replaced by the list, and the list stays selected in the sheet. An empty row in the list is noticed; an empty column, or several empty rows together, can still cut it short, so compare the number Cue says at the end with your list.
- Long texts go in through the clipboard, and what you had copied comes back afterwards, a few seconds later if the app is busy. If it is too big to keep, Cue types the text where it can, or tells you. To see what is selected in Google Docs, Sheets or Slides, Cue copies it for a moment; that selection may show up in the Win+V history.
- After a part of a list ("the first five"), say "now do the rest". The whole order again enters everybody, also those five, unless the page shows who is in.
- In an app that shows Cue no names, such as Photoshop or a game, the blue line goes by a picture: it can be a little off, it stands still when the content under it moves, and it needs pictures switched on.
- Dia gives its tabs short names. When one fits two pages you visited lately, or none, that tab is left out of the scene. A tab Cue does not recognise may be opened twice.
- Correcting a request that is already done does not undo it: a timer that was misheard keeps running until you cancel it.
- "Shut down at eleven" does not work, on purpose: nothing that ends your session runs on a schedule. Cue says so and offers a reminder. Airplane mode, night light and do not disturb have no direct way in Windows, so Cue presses the switch in Windows' settings.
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

`tests/Cue.WindowsCheck` drives the real parts on a real desktop, and `tests/Cue.Evals` asks real Claude to use a pretend one, through Claude Code or, with `--api` and a key in `ANTHROPIC_API_KEY`, through the API. [How it is built](docs/ARCHITECTURE.md), [what was measured](docs/MEASUREMENTS.md), [how it looks and why](docs/DESIGN.md), [credits](NOTICES.md).
