namespace Cue.Core.Session;

/// <summary>What may be the name of a routine, and what may be in one. Every answer is a sentence for the owner, or null when it is fine.</summary>
internal static class RoutineRules
{
    /// <summary>Screens on which commands work that need one, so that "go back" and "maximize" are known as commands wherever the owner is.</summary>
    private static readonly ScreenState[] Anywhere = [Front("chrome.exe"), Front("winword.exe"), Front("explorer.exe")];

    private static ScreenState Front(string exe) => new() { App = "App", Exe = exe, Title = "Title", Handle = 1, Windows = [new OpenWindow(1, 1, "App", "Title", new Box(0, 0, 100, 100), Front: true)] };

    /// <summary>These mean something only sometimes: after a scroll, or once something was done.</summary>
    private static readonly HashSet<string> Sometimes = ["more", "again", "undo", "redo", "copythat", "copy", "paste", "save", "next", "done", "yes", "no", "back", "play", "pause", "help", "cue", "routine", "routines", "scene", "scenes", "keepgoing"];

    /// <param name="old">The name it has now, when it is being renamed.</param>
    public static string? Name(string name, Router router, RoutineBook book, string? old = null)
    {
        var key = RoutineWords.Key(name);
        if (key.Length < 2 || !name.Any(char.IsLetter)) return "A routine needs a name of a word or two, such as “focus time”.";
        if (name.Length > RoutineBook.LongestName || Spoken.Tokens(name).Length > 5) return "That name is too long to say each time. Give it one of a few words.";
        if (Sometimes.Contains(key) || Router.IsStop(name, busy: true) || Router.IsNod(name) || Router.YesOrNo(name) is not null || FollowUp.GoOn(name, out _) || Language.ShowMe.Next(name) || Voice.HeardText.SaysNothing(name)
            || RoutineWords.Read(name, book) is not null || Plain(name, router))
            return $"“{name}” means something to me already. Give the routine another name.";
        if (Spoken.Tokens(name).Last() is "scene" or "scenes") return "A name that ends with “scene” sounds like a scene. Give the routine another name.";
        // What "open ..." and "start ..." find: a scene, an app, a site or a folder.
        foreach (var verb in (string[])["open", "start"])
            if (router.Match($"{verb} {name}", null) is { } found)
                return found.Steps is [Step.Scene] ? $"You have a scene called {name}. Give the routine another name." : $"“{name}” is something I open. Give the routine another name.";
        // Then that other routine could not do its step any more.
        if (book.All.FirstOrDefault(r => (old is null || RoutineWords.Key(r.Name) != RoutineWords.Key(old)) && RoutineWords.Key(r.Name) != key && r.Steps.Any(s => RoutineWords.Key(s) == key)) is { } uses)
            return $"“{name}” is a step of your routine {uses.Name}, and a routine cannot start another one. Give it another name.";
        return null;
    }

    private static bool Plain(string words, Router router) => router.Match(words, null) is not null || Anywhere.Any(s => router.Match(words, s) is not null);

    public static string? Steps(string name, IReadOnlyList<string> steps, RoutineBook book)
    {
        if (steps.Count == 0) return "I did not catch what it should do. Say it like this: when I say focus time, open Spotify and set the volume to 20.";
        if (steps.Count > RoutineBook.MostSteps) return $"That is {steps.Count} steps, and {RoutineBook.MostSteps} is the most for one routine. Make it shorter, or make two.";
        foreach (var step in steps)
        {
            if (step.Length > RoutineBook.LongestStep) return $"“{Words.Cut(step, 40)}” is too long for one step. Say it in fewer words.";
            if (FactBook.LooksSecret(step)) return FactBook.NoSecrets;
            if (Starts(step, book) || RoutineWords.Key(step) == RoutineWords.Key(name)) return $"“{Words.Cut(step, 40)}” is about a routine, and a routine cannot start or change one. Say its steps instead.";
            if (Router.IsStop(step) || Router.IsNod(step) || FollowUp.GoOn(step)) return $"“{Words.Cut(step, 40)}” is nothing I can do by itself. Leave it out, or say what you want done.";
        }
        return null;
    }

    /// <summary>Whether this step is a routine, or about routines. Asked again when it runs, because the file can be edited and names come later.</summary>
    public static bool Starts(string step, RoutineBook book) => RoutineWords.Read(step, book) is not null || RoutineWords.Find(step, book, _ => false) is not null;
}
