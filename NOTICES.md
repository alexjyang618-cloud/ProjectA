# Notices

Cue is a personal project. These projects are used or adapted in it.

- **OsmoDive** (https://github.com/shreyvaughn/osmodive), MIT License, Copyright (c) 2026 Shrey Vaughn. Files that adapt its Windows code say so at the top.
- **Thinking Orbs** 0.1.2 (`@yogesharc/thinking-orbs`), MIT License, Copyright (c) 2026 Yogesh. The looks of the orb in `src/Cue.Core/Look` are adapted from it; its licence is in `src/Cue.Core/Look/thinking-orbs-LICENSE.txt`.
- **FlaUI** (MIT), **NAudio** (MIT), **sherpa-onnx** (Apache-2.0), **SharpCompress** (MIT), **Anthropic** (the Anthropic C# SDK, MIT) with **Microsoft.Extensions.AI.Abstractions** (MIT): NuGet packages.
- **Inter** by The Inter Project Authors (SIL Open Font License 1.1), from the npm package `@fontsource-variable/inter` 5.2.8, cut into fixed weights and renamed "Cue Inter"; its licence is in `src/Cue.App/Ui/Assets/inter-LICENSE.txt`.
- **Parakeet TDT 0.6B v2** by NVIDIA (CC-BY-4.0): the speech model, downloaded on first use.
- **Silero VAD** (MIT): notices when someone speaks; downloaded with the speech model.
- **WeSpeaker CAM++** trained on VoxCeleb, by the WeSpeaker authors (CC-BY-4.0): tells one voice from another; downloaded only when "Only my voice" is switched on.
- **sherpa-onnx keyword spotting model** `kws-zipformer-zh-en-3M-2025-12-20` by the k2-fsa / sherpa-onnx authors (Apache-2.0): listens for "Hey Cue"; downloaded only when "Wake word" is switched on.
- **Supertonic** (MIT licence in the download): the natural voice, downloaded on first use.
- **SCOWL** (http://wordlist.aspell.net), Copyright 2000-2016 by Kevin Atkinson, from the npm package `wordlist-english` 1.2.1: its common words (levels 10 to 35), small letters only, are `src/Cue.Core/Voice/ordinary.txt`; its licence is in `ordinary.LICENSE.txt` beside it.
