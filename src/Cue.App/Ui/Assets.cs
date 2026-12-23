using System.Resources;
using Cue.Core;

namespace Cue.App.Ui;

/// <summary>The files in Assets/, which Assets.resx puts inside the app: the title font, the icon and three sounds.</summary>
internal static class Assets
{
    private static readonly ResourceManager Files = new("Cue.App.Ui.Assets", typeof(Assets).Assembly);

    /// <summary>The bytes of one file, or null when it is missing. Callers have a plain fallback for each.</summary>
    public static byte[]? Bytes(string name)
    {
        try { return Files.GetObject(name) as byte[]; }
        catch (Exception e) { Log.Error("asset " + name, e); return null; }
    }
}
