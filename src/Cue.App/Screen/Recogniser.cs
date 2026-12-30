using System.Runtime.InteropServices.WindowsRuntime;
using Cue.Core;
using Cue.Core.Sight;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace Cue.App.Screen;

/// <summary>
/// The text recognition that comes with Windows. It runs on this PC and gives nothing to anybody. Without a language pack that can do it,
/// there is none, and then Cue does without.
/// </summary>
internal static class Recogniser
{
    private static readonly Lazy<OcrEngine?> Engine = new(() =>
    {
        try
        {
            var engine = OcrEngine.TryCreateFromUserProfileLanguages();
            Log.Info("recognise", engine is null ? "Windows has no text recognition for the owner's languages" : "ready");
            return engine;
        }
        catch (Exception e) { Log.Error("recognise", e); return null; }
    });
    private static readonly SemaphoreSlim One = new(1, 1);

    /// <summary>The first call loads it.</summary>
    public static bool There => Engine.Value is not null;

    /// <summary>
    /// Loads it, and lets it read an empty picture, for nobody. It takes a tenth of a second to load and nearly as long again for the first picture,
    /// and 3 MB of memory. Blocks, so only for a worker thread.
    /// </summary>
    public static void Warm() { if (There) Read(new Camera.Pixels(new byte[64 * 64 * 4], 64, 64, new Box(0, 0, 64, 64), 0), 2000); }

    /// <summary>The lines with a place on the screen for each word. Blocks, so only for a worker thread. Null: it could not be read, or not in time.</summary>
    public static IReadOnlyList<IReadOnlyList<Word>>? Read(Camera.Pixels picture, int mostMs)
    {
        if (Engine.Value is not { } engine || picture.W > OcrEngine.MaxImageDimension || picture.H > OcrEngine.MaxImageDimension || !One.Wait(mostMs)) return null;
        Task<OcrResult>? work = null;
        SoftwareBitmap? bitmap = null;
        // Everything from here on is inside: a turn that is never given back would end the recognition until Cue starts again.
        try
        {
            bitmap = SoftwareBitmap.CreateCopyFromBuffer(picture.Bgra.AsBuffer(), BitmapPixelFormat.Bgra8, picture.W, picture.H, BitmapAlphaMode.Premultiplied);
            work = engine.RecognizeAsync(bitmap).AsTask();
            if (!work.Wait(mostMs)) return null;
            var result = work.Result;
            // Turned text has its places in the turned picture. No window looks like that.
            if (result.TextAngle is { } angle && Math.Abs(angle) > 2) return [];
            double x = picture.Area.W / picture.W, y = picture.Area.H / picture.H;
            return [.. result.Lines.Select(l => (IReadOnlyList<Word>)[.. l.Words.Select(w => new Word(w.Text, new Box(picture.Area.X + w.BoundingRect.X * x, picture.Area.Y + w.BoundingRect.Y * y, w.BoundingRect.Width * x, w.BoundingRect.Height * y)))])];
        }
        catch (Exception e) { Log.Error("recognise", e is AggregateException { InnerException: { } inner } ? inner : e); return null; }
        finally
        {
            // One that takes too long still has the picture and its turn until it ends.
            if (work is null or { IsCompleted: true }) { try { bitmap?.Dispose(); } finally { One.Release(); } }
            else _ = work.ContinueWith(t => { _ = t.Exception; try { bitmap?.Dispose(); } finally { One.Release(); } }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }
}
