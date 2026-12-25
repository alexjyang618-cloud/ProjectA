using Cue.App.Voice;
using Cue.Core.Voice;

// Kept takes, or any .wav files, through the real recogniser on any machine:
//   dotnet run --project tests/Cue.Replay -c Release -- --models DIR FOLDER-OR-WAV [--whole] [--threads N] [--out FILE] [--beam] [--hotwords "Dia/Outlook" [--hot-score N]]
//   and to compare settings of the listener: [--run-on 280,700,1100] [--pause 130,200] [--front 500,1000] [--behind 320,1000]. A .txt beside a .wav says what was really said.
if (ReplayOptions.Parse(args) is not { } options) { Console.Error.WriteLine(ReplayOptions.Usage); return 2; }
return await ReplayTool.RunAsync(options, null, null, Console.Write);
