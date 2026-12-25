using Cue.App.Voice;
using Cue.Core.Voice;

// Kept takes, or any .wav files, through the real recogniser on any machine:
//   dotnet run --project tests/Cue.Replay -c Release -- --models DIR FOLDER-OR-WAV [--whole] [--threads N] [--out FILE] [--beam] [--hotwords "Dia/Outlook" [--hot-score N]]
if (ReplayOptions.Parse(args) is not { } options) { Console.Error.WriteLine(ReplayOptions.Usage); return 2; }
return await ReplayTool.RunAsync(options, null, null, Console.Write);
