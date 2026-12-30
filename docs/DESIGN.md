# Cue: how it looks and moves

## The idea

**A small round pane of glass drops out of the camera, with dots in it, and a line of text hangs under it.**

No panel, no window, nothing that looks like an app. The orb says what is going on, by what its dots do. The text says it in
words. Both are gone when the work is done. It is meant to sit on the owner's screen like a part of macOS would: clean, quiet, and made
of what is behind it.

| State | The orb | The text |
|---|---|---|
| Listening | The dots swell with your voice | Your words as you say them |
| Dictating | The same | "Cue types what you say at the cursor." until words come, then the words; "Typed." for a moment at the end. No voice |
| Thinking | A spark hops from dot to dot | Your words, softer |
| Reading the screen, a page, the clipboard | A beam of light goes round | "Reading the screen" |
| Searching the web or files | A lens looks here and there | "Searching the web" |
| Clicking, dragging | The strong dots stand together as a pointer and click | "Clicking “Reply”" |
| Typing, pressing keys | The strong dots stand as three lines of text and are typed again | "Typing into “Message”" |
| Opening, moving, settings | A ring of light runs down | "Opening Spotify" |
| Running a command | A spinning top | "Running a command" |
| A scene opens or is put away | Eight spiral arms; while it opens, the ring around the orb fills | "Setting up Thesis", the parts under the pointer |
| The owner is shown where to click | As at a question: a comet goes round, because Cue waits | "Your turn"; the words of the ring while that is out of sight |
| A routine runs | As each of its steps would look | Its name, how far it is and the step where your words stand: "Focus time, 2 of 3: volume 20". At the end "Focus time is done.", or the one answer; several answers are on a card |
| Claude is slow, or Cue waits for a page | It turns, stops and springs back | "Claude is slow to answer. Still waiting" |
| A question | A comet goes round; the ring is the time that is left | A card with Yes and No |
| An answer | It rests and blinks; the ring is the time that is left | The answer, or a card |
| A text is read aloud | It rests and blinks, as when Cue speaks; the ring is how far the text is | "Reading aloud" with the stop button; "Paused. Say “go on”" |
| The microphone is open after an answer | A slow, small swell goes over the dots, as if somebody breathed; the ring is the time until it closes | The answer stays, with "Still listening" under it |
| A timer or a reminder rings | As it was | A message under the orb with Stop and Snooze 5 minutes, until somebody answers |
| Trouble | The orb is red | What to do about it |

**It is always the same 240 dots.** When the state changes, the strong ones travel to where strength is needed next: the cluster
of a search flows into a pointer, the pointer into lines of text. Nothing is swapped, nothing fades in. 24 of them, the crew, make
the pointer and the lines.

The same orb is the microphone meter in settings and in the welcome window, and with its ring the progress of a download.

**No painted glare, anywhere.** No highlight, no hot spot, no crescent, no gloss, no fake reflection, no shade that makes a ball of the orb,
no line that is brighter on the side of a pretended lamp. The first glass orb had them, and the owner found them cheap. The glass is real:
it shows what is behind it, blurred. Everything else on it is flat and the same all over. `OrbBodyTests` keeps the orb that way.

What else we do not do: colour on the orb except the red of trouble, glows on things, theatre, spinners beside the orb, emoji. Two things have a faint light of their own, because they
lie on other programs' windows and have to be found there: the ring's line and Cue's pointer.

## The glow

While Cue thinks or does something, a very faint light blue glow lies on the border of the screen, on all four sides. It comes and
goes over 0.7 s and does not move. It is not there while you talk, while a question or an answer is up, on an error, while a text is read aloud, or from the first ring to the end of a walk: then the PC is yours. It says "Cue has
the PC now" at the edge of the eye, and never more than that.

## The ring

"Where is the like button?" is answered by a soft blue line around it, and a few words beside it. The line says where, the words say what to do there, and
Cue's own pointer stands beside it. Nothing else is drawn: no veil over the rest, no pulse.

- **The line** follows the shape of the thing itself: the heart, not a box around the heart. It is 2.5 thick and its middle runs 3 off the shape. It is Accent, the
  light one on dark and the dark one on light, by what lies under it. A hairline of Paper on either side sets it apart on a blue button or a photo. A faint light of
  the same blue falls outwards, never on what is shown. In high contrast it is Ink and Paper, without light. Lines are whole pixels at any scale.
- Where no shape can be trusted (only words, a wild photo, a field, a row), near a password, or with pictures switched off, it is a rounded box 4 off the
  control. Its corners have a radius of 18, as the pill's, so around a small button it is all but a circle.
- It draws itself once round in 0.4 s and rests. When the shape changes, the new line fades in over the old one in 0.2 s.
- **The words** stand on the glass of the pill: 14 / 20 Medium, radius 18, padding 8 and 16, up to 320 wide, then up to three lines. They hang 8 under the
  middle of the ring; above it, to the right or to the left where there is no room; and in it, at its foot, when the control fills the screen. They keep
  8 to the edge of the screen.
- It goes where its control goes, and is there only while the control can be seen. While that is scrolled away or under another window, the same words
  stand under the orb.
- With the click it is gone, before anything opens where it was.
- Where the orb would hang over what is shown, or over its words, the orb and its text go up, and come back when the walk goes on elsewhere or ends.
  There is no stop button then. Esc works.
- A minute without a click, a key or the wheel, and the ring and the orb go, without a sound or a word. So they do after 20 minutes in any case.

`RingSpot` works out the places, `Tracer` finds the shape, `RingView` draws, `Ring` is the window. Not seen on a Windows PC yet.

## Cue's pointer

Cue has a cursor of its own, and the owner's stays with the owner. It is an arrow with round corners in the strong blue, 24 long and 20 wide, its back cut in by 6,
with a white edge of 1.25 and a soft light of the same blue: the shape says that it is a pointer, the colour whose. At a ring it takes the ring's blue: the light one
on dark ground, the dark one on light ground, by what lies under the control. In high contrast it is Ink and Paper, as the ring is, and there is no light. It is there
only while Cue acts or shows something.

- **It is what Cue clicks with.** Its tip is on the very point of the click, and it lies below that to the right, as every cursor does; on another side where the
  screen ends. It glides there in 0.08 to 0.24 s, by the way it has to go, and the press waits until it has arrived. With the press it gets smaller by a sixth and
  back, its tip on the point, and a ripple of 17 goes out in 0.32 s. It stays at the field while Cue types, goes along with a drag, goes to what is scrolled, and
  rests until the next step.
- **Two hands, one screen.** The owner can move, scroll, click and type in any other window meanwhile. Only a click or a key in the very window that Cue works in
  means "let me", and Esc, the stop button and "stop" end it from anywhere. Now and then a step needs the front: then that window comes forward for about half a
  second once the owner's hands rest, and goes back. Nothing else of it is shown and nothing is asked, because it would be over before it was read.
- **It points at what is shown.** It comes from under the orb in a gentle arc, 0.35 to 0.6 s, leans into its way by up to 28 degrees, goes 2.5 too far and
  settles. It sets off with the ring. It stands by the shape that was traced, not by the control's box, never on the words, and holds still. When a better shape is found while it flies, it
  turns there; once it rests, it moves only if the new line would run through it. From there it flies to the next ring, and at the end back to the orb.
- After the last click it stands 0.4 s and fades. On Esc, when the owner takes over and at the lock screen it goes at once.
- It never follows, moves or hides the owner's pointer. (Two things Windows does only with the one real pointer: dragging, and resting on a control for a menu that
  opens like that. For these Cue borrows it and gives it back, at once when they press a button.) It takes no click and no focus, and is left out of screenshots. Where Windows cannot leave it out, it
  does not come. It has no label: the ring's words do that.
- With reduced motion it is there or not, without flight or ripple. Frames are drawn only while it moves or is about to fade. It can be switched off in the
  settings, under This PC.

`PointerSpot` works out the places, `Flight` the way, `PointerMotion` when it comes and goes; `CuePointerView` draws, `CuePointer` is the window.

## The numbers

After "show numbers" everything that can be pressed has a badge: 20 units high, corners of 32 % of that, `Palette.Light.Accent` with white Inter SemiBold in both sets of colours, because the page under it is
nobody's theme (5.1 to 1 for the figures). A white line of one pixel keeps it apart from dark and blue pages, and a breath of shade outside that from white ones. In high contrast it is Ink and Paper.

- All figures have the same room, so 11 is as wide as 88. They are centred by their ink. Lines and feet lie on whole pixels.
- It stands on the upper edge of a button or an icon, at the left, 6 units into it. Not out over the corner: between two icons nobody could tell whose it is. Under it at the top of the screen. At a field, a row or
  a link it stands at the left end, so that the label above a field and the first letter of a link can be read. Two never touch. Small things choose their place before large ones.
- They come together in 0.12 s, without movement, and go at once, because something is pressed there in the next moment. With reduced motion there is no fade. The stage looks as when a ring is up: "Say a number".

`NumberChoice` says what gets one, `NumberSpots` where it stands, `NumbersView` draws, `Numbers` is the window. Not seen on real programs yet.

## Colour

Cue follows Windows' light or dark mode for apps, while it runs too. In high contrast every colour comes from Windows, and there is no glass and no
glow. Brushes are in `Theme.cs` under the names below.

| Name | Light | Dark | Use |
|---|---|---|---|
| Page | `#F2F4F7` | `#1B1E24` | the ground of a window |
| Card | `#FFFFFF` | `#262A33` | what belongs together on a page |
| Side | `#E8ECF2` | `#23272F` | the pane with the list of pages: solid, or as a veil of 69 % (dark: 72 %) over Windows' glass |
| Ground | `#FFFFFF` | `#1B1E24` | fields |
| Sheet | `#FFFFFF` | `#282C35` | lists and tooltips that open above |
| Fill | navy 7% | white 10% | quiet buttons, lists, segments |
| Raised | `#FFFFFF` | `#5A6270` | the chosen segment |
| Off, On | `#D3D9E2`, `#1068D8` | `#434A57`, `#3585EA` | the slot of a switch; On is the slider's too |
| Field | navy 6% | white 8% | fields, code, the exact text of a question |
| Hover | navy 10% | white 14% | under the pointer, quiet buttons |
| Line | `#E4E8EE` | `#363C47` | hairlines in windows; on glass navy 14% and white 16%  |
| Edge | `#8490A1` | `#7A8596` | outlines of controls that must be seen (3:1) |
| Ink | `#11151C` | `#F3F5F8` | text |
| Soft | `#4A5463` | `#B9C1CD` | second rank |
| Faint | `#5F6B7B` | `#9AA3B0` | hints, only on Ground and Side |
| Main | ink | paper | the one main button |
| Accent | `#1068D8` | `#6CB0FF` | on, ticked, chosen, focus. Small things only |
| Chosen | navy 11% | white 15% | the page that is chosen |
| On glass | Soft `#333C49`, Link `#0A4CA6` | Soft `#CDD4DE`, Link `#9CCBFF` | closer to the ink, because what is behind may shine through |
| Trouble | `#C4302B` | `#FF8A80` | always with words |

Every text colour has at least 4.5:1 where it is used, on glass over anything too. How that is made sure of stands below.

## Glass

The orb, the text, the cards, the messages and the words of the ring are of one material: what is behind it, blurred; an even tint; a hairline
that is as strong at the top as at the foot; a soft shadow. Nothing else. Think of a tile of macOS' Control Center, or its Dock.

| | Light | Dark |
|---|---|---|
| What is behind | blurred, colours 1.8 times as strong, lifted 42 % towards white, nothing darker than 58 % | the same towards black, nothing lighter than 42 % |
| Tint | `#FBFCFE` 58 %, the orb 50 % | `#181C24` 58 %, the orb 55 % |
| Line inside the edge, and outside | white 55 %, navy 12 % | white 15 %, black 40 % |
| Shadow | a wide one, 10 down, navy 17 %, and a small one close to the edge, 13 % | black 40 % and 34 % |
| Dots | `#101828` | white |

**It can be read over anything**, because of the limit on what is behind it: "nothing darker than 58 %" is a floor under the text, whatever is on the
screen. The least contrast is 4.7:1 (light) and 5.0:1 (dark) over any colour there is, 5.2:1 and 5.3:1 for real texts over eleven grounds. The sum is in
`GlassTone`, and the check `GlassCanBeRead` does it for every act.

**Windows does the blurring** (Windows 11). Right behind the overlay's clear window stands another one (`Lens`) that Windows' own compositor fills: it
blurs what is behind it at the full rate of the screen, and Cue never looks at the screen for it. A thread of its own draws the orb there, one picture for
each refresh. Whatever moves is one thing: while a pane drops or leaves, the compositor carries a picture of its words too, because what WPF draws is on the
screen two or three frames later. The window is left out of screenshots like the overlay itself, and lets every click through.

**Only where Windows really blurs.** On a machine without a graphics card Windows gave black instead of its blur and told nobody, so the glass was one flat
grey. To save energy it may leave the blur out too, and over a remote connection nothing is certain. `GlassWay` decides, each time something comes up: no remote connection, no saving of energy, a real graphics card,
and Windows' own word that its effects are there and fast (`CompositionCapabilities`). What is up stays as it is until it goes. The log says which it is, and why.

Everywhere else, and on Windows 10, Cue draws the glass itself: it takes a picture of the small piece of screen behind it, blurs and tones that by the
same sum (`Frost`), and hardly looks while the orb turns, since each look costs Windows a frame. The picture stays in memory for a moment, goes nowhere, and
Claude never gets it.

With transparency effects off the glass is plain paper, and in high contrast a plain box with a line. The orb has the same dots everywhere.

**Corners** flow: the sides begin to bend before the corner and bend more and more, as on Apple's things (`GlassLine`). Where there is no room for that, at the ends
of a pill, they are circles.

## Type

Inter, from the npm package `@fontsource-variable/inter` 5.2.8, as files inside the app (`Assets/make_fonts.py`). What Inter does not have
comes from Segoe UI. Exact things (commands, code, addresses) are set in Cascadia Mono.

| Where | Size / line, weight |
|---|---|
| The pill | 14 / 20 Medium |
| An answer of a few lines | 15 / 23 Regular |
| A question, the head of a card | 16 / 22 and 18 / 25 SemiBold |
| Cards, settings | 14 / 22 and 14.5 / 21; names SemiBold |
| Notes | 13 / 19 in Soft |
| Page titles | 28 / 34 Inter Display SemiBold |
| A scene's name | 76 / 84 Inter Display SemiBold, smaller when it is long |

Sentences, no capitals for effect. Three weights: Regular, Medium, SemiBold.

## Space and shape

The orb is 60 wide and stands 14 under the top edge of the free part of the screen, in the middle, on the monitor with the front window. The text starts 8 under it.

- The orb is a flat round pane. With the ring it is 76 across, and the ring runs inside its edge.
- **Pill**: 36 high, radius 18, as wide as its text up to 400. More text makes it a box of 400 with the same radius.
- **Card**: radius 22, padding 18; 400 wide for a question, 440 when it shows a command, 520 for more than 600 characters of it, 480 for an answer.
- A message hangs 8 under the text. A long card gets lower to make room for it, because cards can be scrolled and the message has to be seen.
- Buttons on cards are capsules of 36. Icon buttons are circles of 28 with a drawing of 16. The stop button is a circle of 20.
- In windows, what belongs together stands on a card with a radius of 12, a hairline between its rows, a small heading above it where that helps. Controls have a
  radius of 8, what stands in them 6. The list of pages floats at the left as a pane of its own, 8 from the edge of the window, radius 14.

## Motion

The orb and the text are two things. Each moves by itself.

| What | How |
|---|---|
| Coming | The orb drops from above the edge, goes about 7 too far and settles: a spring with a damping of 0.66. The text follows 75 ms later from behind the orb, damping 0.70 |
| Going | A dip of a few units, then up in 0.33 s. The text goes first, the orb 80 ms later |
| Trouble | The orb turns red in 0.2 s |
| A new state | The dots travel for about half a second. The pill finds its new width in 0.3 s; new words rise 9 units into place |
| Pill to card and back | The box grows from the pill; what is in it comes in 0.26 s |
| The ring | The line goes once round in 0.4 s. Its words slide 10 out from behind it, 75 ms later. Both go in 0.2 s, at once with the click. When the control moves they follow in about 0.15 s |
| Steps so far | Point at the pill while Cue works, and it opens to show them |
| A scene | A veil over the screen, the name for a moment, gone. A click or Esc ends it, in 0.3 s |

Every movement can turn round halfway and keeps its speed. With reduced motion (Cue's own setting, or Windows') nothing travels: things
appear and leave at once, and the orb holds still but still shows its state, the time and your voice.

What drops or leaves is drawn once and then only moved, by parts of a pixel. The orb sets off with the key, before WPF has its first picture.

**The orb never stutters.** While it turns there is a new picture for each refresh of the screen, and each is as far from the last as a refresh is long, however
late its thread woke up (`OrbBeat`). While Cue only rests with something up, every other refresh has one; what rang long ago is drawn four times a second; and
nothing is drawn in the dark. When the overlay goes, the log says how many pictures there were and how many came late.

Frames of WPF are only drawn while something of the text moves.

## Behaviour

- The overlay never takes focus. Only the typed box and a question that needs a typed answer do, and they give it back.
- It lets the pointer through everywhere, except on an answer, a question or a toast while the pointer is on it. While Cue works it lets
  everything through, so Cue's own clicks land on the app below. The stop button works all the same: the keyboard and mouse hook sees your click on it, keeps it from the app
  below, and stops Cue as Esc does. Reaching for it does not open the pill, and where it was in the last half second still counts, so it cannot run away
  from the pointer. A finger on a touch screen may reach the app below instead: Windows does not always tell the hook. Esc and the talk key always work.
- The ring never takes a click, the keyboard or the front, and is left out of screenshots like the overlay.
- The typed box opens with the words Cue has just heard, the cursor behind them and nothing selected, so one word can be fixed. Over a question it takes the
  question's place; closed without sending, the question comes back. The overlay has no hint for this: the welcome window and the settings say it.
- What rings stays under the orb with its two buttons. Other messages come over it for their time, then it is back. After ten minutes it says when it rang, makes
  no sound and is hardly redrawn.
- When something the owner had copied could not be given back after a paste, a message titled "Clipboard" says so.
- An answer stays as long as the pointer is on it, whatever its time says, and leaves with Esc. A pointer that only happened to lie there
  before the answer came, that was just used for the stop button, or that nobody has touched for a minute, does not count.
- The ring shows the time that is really left before something goes by itself.
- The open microphone after an answer (off unless the owner wants it) is listening, only calmer. The answer keeps its place. The swell is the one of
  listening at about a third of its size and a quarter of its pace, so it flows into the real one when the owner starts to talk; the orb does not blink meanwhile,
  which is how it differs from rest. "Still listening" stands under the answer in Soft, 13 / 18. There is no sound, neither when it opens nor when words come.
  When nobody speaks, a short answer leaves with it, as any answer does. A longer one or a card stays for the time it still has, and the room of
  the small line stays with it, so that nothing moves under the eyes of whoever reads.
- The talk key answers a question. The orb follows the voice, the words show beside the buttons, and the question's time waits.
- It is left out of screenshots and recordings (`Stage.HideFromCapture`), its glass too, so Claude never reads Cue's own words back.
- Yes is never a slip: Enter counts only when the question has been up for 0.6 s and nothing else was typed just before. No, Esc and
  silence all mean no.
- The exact thing to be approved is shown whole, in the mono face, with invisible characters made visible.

## Windows

Settings, Welcome and "Find the best sound" are of the same family. The page and the title bar are one quiet surface. The list of pages stands on a pane of glass:
Windows' acrylic, blurred by Windows, under a veil that keeps its words at 4.5:1 or better over any desktop. Where there is no acrylic (Windows 10, transparency
effects off, saving energy, a remote connection, high contrast, or Windows refuses), the pane has a solid colour, and everything stays in its place. The signs of the pages are
lines in the accent colour. A switch is a white knob in a slot; the chosen segment is raised; a radio card has a ring around it and a tick in its circle; keys and
words are drawn as caps, so that nobody takes them for buttons. The focus of the keyboard is a ring of 2, 1 off the control.

## Settings

What has a row of its own, and why it looks as it does:

- **Talking.** "Dictation keys" stands below the talk keys and works like them. "Find the best sound" opens a small window over the settings: the orb follows the
  voice, the sentence stands under it in 18 / 25 SemiBold, and the result is a row for each sound. It has one main button, and only when another sound is really
  better. Its sentences are not announced to a screen reader, which would talk into the microphone. "Only my voice" is there only while "Keep listening after
  an answer" or "Wake word" is on, and says how far Cue is with learning. The text of "Wake word" says what it costs: the microphone sign of Windows all day, and some battery.
  While its model comes, and when it cannot work, a line under the text says so, as with "Only my voice". The stage shows nothing while Cue waits for the phrase. "Names Cue mishears" is a row of chips below the owner's own words, hidden while it is empty.
  "Finish my word when I let go early" stands after "Keep listening after an answer" and is off at first. "Start before I finish" follows it and is on: its text says
  what it costs.
- **Permission.** Four cards as on Power, from the freest to the strictest, each with one sentence that says what Cue asks before. Below them, under "Ask me before", a switch for each kind of action,
  nearer together than other rows. A card sets the switches, and a switch moves the choice to the card that fits. "Custom" is a fifth card, there only while none does; when it comes or goes above
  the switches, the page scrolls by as much, so they stay under the hand. The card for Full access says what it costs. What Cue refuses in any case stands once, below the switches.
- **Scenes.** The open scene says "Open now" and has "Wrap up". A line under a scene says what it does to sound and dark mode, with "Switch this off". The menu
  by the clock begins its scenes with "Thesis is open" and "Wrap up".
- **Memory.** "Quick notes" offers the vaults that were found, "Another folder…" and "Off". The first note in a new place says where it went; after that Cue only
  says "Noted." The routines stand below the facts.
- **This PC.** "Show Cue's pointer".

## Marks

The icon is the orb as a mark: a dark disc with white dots. An icon has nothing behind it to be glass over. By the clock it is the same disc in the taskbar's own ink; paused turns it down, trouble adds a red dot. It is laid
out in whole pixels for each size Windows asks for, so it is as sharp at 125 and 150 % as at 100 %.

## Sound

Three soft cues made by `src/Cue.App/Ui/Assets/make_sounds.py`: one for listening, a settling fifth (done), two rising notes
(ask). Under a third of a second, about -26 dB, off with one switch. What rings uses the third one, every 10 s for a minute and then once a minute.
