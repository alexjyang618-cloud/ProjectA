# Cue: how it looks and moves

## The idea

**The bottom of your screen is the lip of a stage, and Cue is its footlights.**

One row of small lamps runs along the bottom edge of everything Cue shows. The lamps say what is going on; there are no
spinners, no waveform graphic, no progress bar and no countdown next to them, because the row is all of these.

| State | What the lamps do |
|---|---|
| Listening | Your voice comes up in the middle and runs outwards |
| Thinking | One soft follow spot moves slowly along the row |
| Acting | A chase runs along the row; when a scene is building, the row fills from left to right |
| Answer | All lit. They go out from the ends inwards as the answer's time runs out, and come back when the pointer is over it |
| Asking | All lit, breathing. They go out from the ends inwards over the 45 seconds |
| Error | A few lamps in the middle, red |

The same row is the microphone meter in settings, the download progress in the welcome window, and the line under a
scene's name. The usage chart is seven lamps with beams. A lit lamp means on or ready, a dark one means not yet, a red one
means trouble, everywhere.

What we do not do: glass, blur, gradients for their own sake, velvet, masks, drapery ornaments, pulsing orbs, emoji.

## Light

Stages are lit warm from one side and cool from the other. So the surfaces are the blue-black of a stage between scenes and
the only accent is one warm gel, after Rosco 02 "bastard amber", the colour that makes faces look alive.

| Name | Value | Use |
|---|---|---|
| Blackout | `#10131A` | the stage panel, window ground |
| Wings | `#191E28` | raised areas: code, table heads, fields |
| Raised | `#232A37` | hover, chips |
| Rail | `#2C3442` | hairlines |
| Edge | `#6B7486` | outlines of controls that must be seen (3:1) |
| Limelight | `#F4EFE6` | text |
| Dimmer | `#ABB2C0` | second-rank text |
| Dust | `#949CAC` | hints, only on Blackout and Wings |
| Amber | `#FFBE86` | the lamps, links, the one main button, the selected thing |
| Standby | `#FF9384` | trouble. Always with words, never alone |

Every text colour has at least 4.5:1 on the surfaces it is used on. The light lies in front of the words, as light does, and
is thin where words are, so second-rank text keeps 4.5:1 at full voice. Cue is dark on every desktop: a lit stage needs a dark house, and one look means
one thing to get right. In high contrast mode every colour comes from Windows and the wash is off.

## Type

| Face | Where |
|---|---|
| **Cue Marquee** (League Gothic, OFL, shipped inside the app) | theatre signs: a scene's name on its title card, page titles, big numbers. Never under 22, never for sentences |
| **Segoe UI Variable** (Segoe UI before Windows 11) | everything that is read |
| **Cascadia Mono** (Consolas) | exact things: commands, code, addresses |

Sizes: 12 hint, 13 second rank, 14.5 body, 20 the line, 34 page title, up to 168 on a title card. Line height 1.42 for body, 1.28 for
the line. Sentences, no capitals for effect except the scene name on its card, which is set as a theatre sets it.

## Space and shape

Steps of 4: 4, 8, 12, 16, 22, 32, 48. The stage panel is always 560 wide, 720 when it holds a card or an exact text; a fixed width
means live words never push the panel around. It stands 20 above the taskbar in the middle of the monitor with the front window.
Corners: 18 at the top, 8 at the bottom, because the lower edge is the stage's lip. Controls 8, chips 6.
Settings use hairlines between rows, not boxes in boxes.

## Marks

The app icon is the stage while someone speaks: the dark panel, five lamps, a dome of light (`Assets/make_icon.py`). By the clock there
is only room for the round shoulders and three lamps, in the taskbar's own ink; paused turns it down, trouble adds a red lamp.
Beams of light over dots were tried for both and read as "!!!" at 16 pixels.

## Motion

Light moves, furniture does not. One thing moves at a time, and it moves for a reason.

| What | How |
|---|---|
| Panel comes and goes | opacity and 10 units of rise, 50 ms spring (gone in about 150 ms) |
| Panel changes height | critically damped spring, 85 ms time constant, no overshoot, can be redirected at any moment |
| Text changes | old out in 80 ms, new in over 140 ms, no slide |
| Lamps | rise in 45 ms, fall in 160 ms, like a warm filament |
| Title card | house down 160 ms, name up 220 ms, hold until 1.1 s, then the dark parts in the middle over 480 ms (cubic in and out) |

Only opacity, transforms, clips and the lamps are animated; text is laid out once per change. With reduced motion nothing
travels: things appear and leave at once, the lamps show level and time without loops.

## Behaviour

- The overlay never takes focus. Only the typed box and a question that needs a typed answer do, and they give it back.
- It lets the pointer through everywhere, except on a card, a question or a toast while the pointer is on it. While Cue acts it lets
  everything through, so Cue's own clicks land on the app below.
- It is left out of screenshots and recordings (`Stage.HideFromCapture`), so Claude never reads Cue's own words back.
- Yes is never a slip: Enter counts only when the question has been up for 0.6 s and nothing else was typed just before. No, Esc and
  silence all mean no.
- The exact thing to be approved is shown whole, in the mono face, with invisible characters made visible.

## Sound

Three soft cues made by `src/Cue.App/Ui/Assets/make_sounds.py`: a lamp coming on (listen), a settling fifth (done), two rising notes
(ask). Under a third of a second, about -26 dB, off with one switch.
