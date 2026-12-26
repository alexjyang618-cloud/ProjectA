# Cue: how it looks and moves

## The idea

**A small dark orb drops out of the camera, and a line of text hangs under it.**

No panel, no window, nothing that looks like an app. The orb says what is going on, by what its dots do. The text says it in
words. Both are gone when the work is done. The drawings that this was built from, live and with every state, are the canvas
"Cue overlay redesign".

| State | The orb | The text |
|---|---|---|
| Listening | The dots swell with your voice | Your words as you say them |
| Thinking | A spark hops from dot to dot | Your words, softer |
| Reading the screen, a page, the clipboard | A beam of light goes round | "Reading the screen" |
| Searching the web or files | A lens looks here and there | "Searching the web" |
| Clicking, dragging | White dots stand together as a pointer and click | "Clicking “Reply”" |
| Typing, pressing keys | White dots stand as three lines of text and are typed again | "Typing into “Message”" |
| Opening, moving, settings | A ring of light runs down | "Opening Spotify" |
| Running a command | A spinning top | "Running a command" |
| A scene opens or is put away | Eight spiral arms; while it opens, the ring around the orb fills | "Setting up Thesis", the parts under the pointer |
| The owner is shown where to click | As at a question: a comet goes round, because Cue waits | "Your turn"; the words of the ring while that is out of sight |
| Claude is slow, or Cue waits for a page | It turns, stops and springs back | "Claude is slow to answer. Still waiting" |
| A question | A comet goes round; the ring is the time that is left | A card with Yes and No |
| An answer | It rests and blinks; the ring is the time that is left | The answer, or a card |
| The microphone is open after an answer | A slow, small swell goes over the dots, as if somebody breathed; the ring is the time until it closes | The answer stays, with "Still listening" under it |
| Trouble | The orb is red | What to do about it |

**It is always the same 240 dots.** When the state changes, the white ones travel to where white is needed next: the cluster
of a search flows into a pointer, the pointer into lines of text. Nothing is swapped, nothing fades in. 24 of them, the crew, make
the pointer and the lines.

The same orb is the microphone meter in settings and in the welcome window, and with its ring the progress of a download.

What we do not do: gradients, colour on the orb, glows on things, theatre, spinners beside the orb, emoji.

## The glow

While Cue thinks or does something, a very faint light blue glow lies on the border of the screen, on all four sides. It comes and
goes over 0.7 s and does not move. It is not there while you talk, while a question or an answer is up, on an error, or from the first ring to the end of a walk: then the PC is yours. It says "Cue has
the PC now" at the edge of the eye, and never more than that.

## The ring

"Where is the mute button?" is answered by a ring around the button, and a few words beside it. The ring says where, the words say what to do there, and nothing else
is drawn: no arrow, no veil over the rest, no pulse, no colour.

- **The ring** is one line of Ink, 2.5 thick, with a line of Paper, 1 thick, on either side, so that it is seen on any app whatever its colours. It stands
  4 off the control. Its corners have a radius of 18, as the pill's, so around a small button it is all but a circle. Lines are whole pixels at any scale.
- **The words** stand on the glass of the pill: 14 / 20 Medium, radius 18, padding 8 and 16, up to 320 wide, then up to three lines. They hang 8 under the
  middle of the ring; above it, to the right or to the left where there is no room; and in it, at its foot, when the control fills the screen. They keep
  8 to the edge of the screen.
- It goes where its control goes, and is there only while the control can be seen. While that is scrolled away or under another window, the same words
  stand under the orb.
- With the click it is gone, before anything opens where it was.
- Where the orb would hang over what is shown, or over its words, the orb and its text go up, and come back when the walk goes on elsewhere or ends.
  There is no stop button then. Esc works.
- A minute without a click, a key or the wheel, and the ring and the orb go, without a sound or a word. So they do after 20 minutes in any case.

`RingSpot` works out the places, `RingView` draws, `Ring` is the window.

## Colour

Cue follows Windows' light or dark mode for apps, while it runs too. In high contrast every colour comes from Windows, and there is no glass and no
glow. Brushes are in `Theme.cs` under the names below.

| Name | Light | Dark | Use |
|---|---|---|---|
| Ground | `#FFFFFF` | `#1B1E24` | windows |
| Side | `#F4F6F9` | `#16181D` | the list of pages |
| Sheet | `#FFFFFF` | `#282C35` | lists and tooltips that open above |
| Field | navy 6% | white 8% | fields, code, the exact text of a question |
| Hover | navy 10% | white 14% | under the pointer, quiet buttons |
| Line | `#E3E8EF` | `#30353F` | hairlines |
| Edge | `#8490A1` | `#7A8596` | outlines of controls that must be seen (3:1) |
| Ink | `#11151C` | `#F3F5F8` | text |
| Soft | `#4A5463` | `#B9C1CD` | second rank |
| Faint | `#5F6B7B` | `#9AA3B0` | hints, only on Ground and Side |
| Main | ink | paper | the one main button |
| Accent | `#1068D8` | `#6CB0FF` | on, ticked, chosen, focus. Small things only |
| Tint | `#DFEAFA` | `#25354B` | the page that is chosen |
| Trouble | `#C4302B` | `#FF8A80` | always with words |

The orb is `#11151C` with white dots in both. On a dark desktop a thin light line keeps it visible. Every text colour has at least 4.5:1 where
it is used, on glass over any window too: that is what the 80% of milk is for.

## Glass

The text stands on frosted glass: what is behind it, blurred, under 80% of white (dark: 86% of near-black), a bright line inside the edge, a
dark hairline outside, and a soft shadow. WPF cannot blur what other programs show. But Cue's overlay is left out of screenshots, so Cue takes a picture of the small piece of
screen behind it, blurs that itself and draws it into the glass (`Glass.cs`). The picture stays in memory for a moment, goes nowhere, and Claude never gets it.
Where that cannot work (transparency effects off, a screen that cannot be read), the glass is plain paper.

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

- **Pill**: 36 high, radius 18, as wide as its text up to 400. More text makes it a box of 400 with the same radius.
- **Card**: radius 22, padding 18; 400 wide for a question, 440 when it shows a command, 520 for more than 600 characters of it, 480 for an answer.
- A message hangs 8 under the text. A long card gets lower to make room for it, because cards can be scrolled and the message has to be seen.
- Buttons on cards are capsules of 36. Icon buttons are circles of 28 with a drawing of 16. The stop button is a circle of 20.
- In windows, controls have a radius of 8 and hairlines stand between rows, not boxes in boxes.

## Motion

The orb and the text are two things. Each moves by itself.

| What | How |
|---|---|
| Coming | The orb drops from above the edge, goes about 7 too far and settles: a spring with a damping of 0.66. The text follows 75 ms later from behind the orb, damping 0.70 |
| Going | A dip of a few units, then up in 0.33 s. The text goes first, the orb 60 ms later |
| A new state | The dots travel for about half a second. The pill finds its new width in 0.3 s; new words rise 9 units into place |
| Pill to card and back | The box grows from the pill; what is in it comes in 0.26 s |
| The ring | It comes from 14 further out, draws in half a unit too tight and lets go: damping 0.70. Its words slide 10 out from behind it, 75 ms later. Both go in 0.2 s, at once with the click. When the control moves they follow in about 0.15 s |
| Steps so far | Point at the pill while Cue works, and it opens to show them |
| A scene | A veil over the screen, the name for a moment, gone. A click or Esc ends it, in 0.3 s |

Every movement can turn round halfway and keeps its speed. With reduced motion (Cue's own setting, or Windows') nothing travels: things
appear and leave at once, and the orb holds still but still shows its state, the time and your voice.

What drops or leaves is drawn once and then only moved, by parts of a pixel, and the glass keeps its picture until it hangs still. The movement
starts when the window's first picture is on the screen. The log says how evenly each drop ran.

Frames are only drawn while something moves. The orb is drawn 60 times a second while Cue listens or works, 30 times while something is only up, and
not at all in the dark.

## Behaviour

- The overlay never takes focus. Only the typed box and a question that needs a typed answer do, and they give it back.
- It lets the pointer through everywhere, except on an answer, a question or a toast while the pointer is on it. While Cue works it lets
  everything through, so Cue's own clicks land on the app below. The stop button works all the same: the keyboard and mouse hook sees your click on it, keeps it from the app
  below, and stops Cue as Esc does. Reaching for it does not open the pill, and where it was in the last half second still counts, so it cannot run away
  from the pointer. A finger on a touch screen may reach the app below instead: Windows does not always tell the hook. Esc and the talk key always work.
- The ring never takes a click, the keyboard or the front, and is left out of screenshots like the overlay.
- An answer stays as long as the pointer is on it, whatever its time says, and leaves with Esc. A pointer that only happened to lie there
  before the answer came, that was just used for the stop button, or that nobody has touched for a minute, does not count.
- The ring shows the time that is really left before something goes by itself.
- The open microphone after an answer (off unless the owner wants it) is listening, only calmer. The answer keeps its place. The swell is the one of
  listening at about a third of its size and a quarter of its pace, so it flows into the real one when the owner starts to talk; the orb does not blink meanwhile,
  which is how it differs from rest. "Still listening" stands under the answer in Soft, 13 / 18. There is no sound, neither when it opens nor when words come.
  When nobody speaks, a short answer leaves with it, as any answer does. A longer one or a card stays for the time it still has, and the room of
  the small line stays with it, so that nothing moves under the eyes of whoever reads.
- The talk key answers a question. The orb follows the voice, the words show beside the buttons, and the question's time waits.
- It is left out of screenshots and recordings (`Stage.HideFromCapture`), so Claude never reads Cue's own words back.
- Yes is never a slip: Enter counts only when the question has been up for 0.6 s and nothing else was typed just before. No, Esc and
  silence all mean no.
- The exact thing to be approved is shown whole, in the mono face, with invisible characters made visible.

## Marks

The icon is the orb: a dark disc with white dots. By the clock it is the same disc in the taskbar's own ink; paused turns it down, trouble adds a red dot. It is laid
out in whole pixels for each size Windows asks for, so it is as sharp at 125 and 150 % as at 100 %.

## Sound

Three soft cues made by `src/Cue.App/Ui/Assets/make_sounds.py`: one for listening, a settling fifth (done), two rising notes
(ask). Under a third of a second, about -26 dB, off with one switch.
