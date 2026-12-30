using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Cue.Core;

namespace Cue.App.Ui;

/// <summary>The API key: a field to paste it in, the button that tries it, and how it stands. In the settings and in the first step of the welcome window.</summary>
internal sealed class ApiKeyBox : StackPanel
{
    public const string Cost = "Each request is billed to your API account, about a twentieth of a cent for a short one.";

    private readonly IClaudeModel model;
    private readonly PasswordBox key = new() { MaxLength = 400 };
    private readonly TextBlock ghost = Parts.Note("");
    private readonly Button check, remove;
    private readonly Border state = new() { Margin = new(0, 13, 0, 0) };
    /// <summary>What came of a key that was not kept. It stands until the next try.</summary>
    private string? refused;
    private bool checking;
    private (string, bool?)? shown;

    public ApiKeyBox(IClaudeModel model)
    {
        this.model = model;
        AutomationProperties.SetName(key, "API key");
        ghost.IsHitTestVisible = false;
        ghost.VerticalAlignment = VerticalAlignment.Center;
        ghost.Margin = new(12, 0, 12, 0);
        ghost.TextWrapping = TextWrapping.NoWrap;
        ghost.TextTrimming = TextTrimming.CharacterEllipsis;
        key.PasswordChanged += (_, _) => Ghost();
        key.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Try(); e.Handled = true; } };
        check = Parts.Button("Check", Try);
        check.MinWidth = 96;
        check.Margin = new(10, 0, 0, 0);
        check.HorizontalAlignment = HorizontalAlignment.Left;
        remove = Parts.Sure("Remove the key", "Remove it?", () => Parts.Run(async () => { refused = null; await model.RemoveApiKeyAsync(); Fill(); }));
        remove.Margin = new(-10, 6, 0, -6);          // its words begin where the lines begin
        remove.HorizontalAlignment = HorizontalAlignment.Left;
        Children.Add(Parts.AtMost(340, new Grid { Children = { key, ghost } }, check));
        Children.Add(state);
        Children.Add(remove);
        Fill();
    }

    /// <summary>How it stands now. Again whenever the model changed.</summary>
    public void Fill()
    {
        remove.Visibility = model.ApiKey == ApiKeyFrom.Here ? Visibility.Visible : Visibility.Collapsed;
        Ghost();
        // "Check it in Settings": the owner is there.
        var h = model.Claude;
        var words = refused ?? SettingsWindow.ClaudeWords(h, true);
        if ((refused is not null || h.State is BrainState.SignedOut) && words.IndexOf(". ", StringComparison.Ordinal) is > 0 and var cut) words = words[..(cut + 1)];
        (string, bool?) now = checking ? ("Checking the key.", null)
            : refused is not null ? (words, false)
            // No key yet is a step to do, not a fault.
            : (words, h.State switch { BrainState.Ready => true, BrainState.Starting => null, BrainState.SignedOut when model.ApiKey == ApiKeyFrom.Nowhere => null, _ => false });
        check.IsEnabled = !checking;
        if (now == shown) return;
        shown = now;
        state.Child = Parts.Marked(now.Item1, now.Item2);
    }

    private void Ghost()
    {
        ghost.Text = model.ApiKey switch { ApiKeyFrom.Here => "Kept on this PC. Paste to replace it.", ApiKeyFrom.Environment => "From ANTHROPIC_API_KEY", _ => "Paste your key" };
        ghost.Visibility = key.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetHelpText(key, ghost.Text);
    }

    /// <summary>A new key is tried and kept when it works. Without one, the key that is there is tried again.</summary>
    private void Try()
    {
        if (checking) return;
        checking = true;
        refused = null;
        Fill();
        Parts.Run(async () =>
        {
            try
            {
                if (key.Password.Trim() is { Length: > 0 } fresh)
                {
                    refused = await model.UseApiKeyAsync(fresh);
                    if (refused is null) key.Clear();
                }
                else await model.CheckClaudeAsync();
            }
            finally { checking = false; Fill(); }
        });
    }
}
