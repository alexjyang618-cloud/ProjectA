using Cue.Core.Notes;

namespace Cue.Core.Session;

public sealed partial class Conductor
{
    /// <summary>The owner's quick notes. Without them "take a note" goes to Claude.</summary>
    public NoteBook? Notes { get => runner.Notes; set => runner.Notes = value; }
}
