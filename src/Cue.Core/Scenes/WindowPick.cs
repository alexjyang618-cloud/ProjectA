namespace Cue.Core.Scenes;

/// <summary>A top-level window as the scene host sees it while it waits for one to open.</summary>
/// <param name="New">It was not there before the item was opened.</param>
/// <param name="Aumid">The app id Windows groups it by, when it has one.</param>
public sealed record SeenWindow(long Handle, string Exe, string Class, string Title, bool New, bool Front = false, string Aumid = "");

/// <summary>What the opened app is expected to be called. Empty parts are unknown.</summary>
public sealed record Expected(string Exe = "", string Aumid = "", string AppName = "");

/// <summary>
/// Decides which window belongs to something that was just opened. Apps differ a lot: most show a new window, some reuse
/// the one they have, some start through a helper with another name. So sure signs count at once and weak ones only later.
/// </summary>
public static class WindowPick
{
    private static readonly HashSet<string> Splash = new(StringComparer.OrdinalIgnoreCase) { "MsoSplash", "SplashScreenClass", "SplashWindow", "AVSplashScreen", "TSplashForm", "SunAwtSplash" };

    public static long? Choose(SceneItem item, Expected expected, IEnumerable<SeenWindow> windows, TimeSpan waited)
    {
        SeenWindow? best = null;
        var bestScore = 0;
        foreach (var w in windows)
        {
            if (Splash.Contains(w.Class) || w.Title.StartsWith("Opening - ", StringComparison.OrdinalIgnoreCase)) continue;
            var score = Score(item, expected, w, waited.TotalMilliseconds);
            // New ones first among equals, then the front one, then the topmost.
            if (score > bestScore || (score == bestScore && score > 0 && best is not null && Rank(w) > Rank(best))) { best = w; bestScore = score; }
        }
        return best?.Handle;
    }

    private static int Rank(SeenWindow w) => (w.New ? 2 : 0) + (w.Front ? 1 : 0);

    private static int Score(SceneItem item, Expected e, SeenWindow w, double ms)
    {
        var ours = Is(e, w);
        switch (item.Kind)
        {
            case PutKind.Url or PutKind.Web:
                if (ours && w.New) return 4;
                // The browser put the page into a window it had.
                if (ours && w.Front && ms >= 2500) return 2;
                return w.New && ms >= 2500 && Titles.IsBrowser(w.Exe) ? 1 : 0;
            case PutKind.File:
                var shows = Titles.Shows(w.Title, item.What);
                if (ours && shows) return 5;
                // The file opened in another app than expected, for example after the owner changed the default.
                if (shows && w.New) return ms >= 300 ? 4 : 0;
                // It became a tab in a window that was there, as Notepad and others do.
                if (shows && ms >= 1200) return 3;
                if (ours && w.New) return ms >= 2000 ? 3 : 0;
                if (e.Exe.Length == 0 && w.New) return ms >= 3000 ? 2 : 0;
                return ours && w.Front && ms >= 4000 ? 1 : 0;
            default:
                if (ours && w.New) return 4;
                if (ours) return ms >= 700 ? 3 : 0;
                if (w.New && Named(e.AppName, w)) return ms >= 500 ? 2 : 0;
                return w.New && ms >= 4000 ? 1 : 0;
        }
    }

    /// <summary>The window belongs to the expected app.</summary>
    public static bool Is(Expected e, SeenWindow w) =>
        (e.Aumid.Length > 0 && e.Aumid.Equals(w.Aumid, StringComparison.OrdinalIgnoreCase)) || (e.Exe.Length > 0 && e.Exe.Equals(w.Exe, StringComparison.OrdinalIgnoreCase));

    private static bool Named(string app, SeenWindow w)
    {
        if (app.Length < 3) return false;
        var name = app.Replace(" ", "");
        var exe = w.Exe.Replace(".exe", "", StringComparison.OrdinalIgnoreCase);
        return w.Title.Contains(app, StringComparison.OrdinalIgnoreCase) || (exe.Length >= 3 && (exe.Contains(name, StringComparison.OrdinalIgnoreCase) || name.Contains(exe, StringComparison.OrdinalIgnoreCase)));
    }
}
