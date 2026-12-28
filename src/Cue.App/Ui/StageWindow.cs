// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Cue.Core;
using static Cue.App.Ui.UiNative;

namespace Cue.App.Ui;

/// <summary>
/// The window that everything hangs in: a clear strip at the upper middle of one monitor. It is made once and only shown and
/// hidden after that, so the first frame needs no new window. It does not take the focus unless something is typed in it.
/// </summary>
internal sealed class StageWindow : Window
{
    private nint hwnd;
    private bool through = true, typing;
    /// <summary>The monitor it stands on. Follows when screens come or go.</summary>
    public Area? Where { get; private set; }

    public StageView View { get; } = new();
    /// <summary>Windows leaves this window out of screenshots, so what is behind it can be read while it is up.</summary>
    public bool Unseen { get; private set; }
    /// <summary>Monitors came, went or changed their size.</summary>
    public event Action? Moved;
    /// <summary>It is in its place and shows in a moment: the last chance to see what is behind it.</summary>
    public event Action? Coming;

    public StageWindow()
    {
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; Topmost = true;
        ShowInTaskbar = false; ShowActivated = false; ResizeMode = ResizeMode.NoResize; SizeToContent = SizeToContent.Manual;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Width = 10; Height = 10; Left = -32000; Top = -32000;
        Title = "Cue";
        FocusVisualStyle = null;
        Content = View;
        SourceInitialized += (_, _) =>
        {
            hwnd = new WindowInteropHelper(this).Handle;
            Restyle();
            HwndSource.FromHwnd(hwnd)?.AddHook(OnMessage);
        };
        IsVisibleChanged += (_, _) => { if (!IsVisible) Lens?.Hide(); };
        new WindowInteropHelper(this).EnsureHandle();
    }

    public nint Handle => hwnd;

    /// <summary>Lets the pointer through to the app below.</summary>
    public bool Through
    {
        get => through;
        set { if (value == through) return; through = value; Restyle(); }
    }

    /// <summary>While something is typed here the window may have the focus.</summary>
    public bool Typing
    {
        get => typing;
        set { if (value == typing) return; typing = value; if (value) through = false; Restyle(); }
    }

    private void Restyle()
    {
        if (hwnd == 0) return;
        var ex = (long)GetWindowLongPtr(hwnd, GWL_EXSTYLE) | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_TOPMOST;
        ex = through ? ex | WS_EX_TRANSPARENT : ex & ~WS_EX_TRANSPARENT;
        ex = typing ? ex & ~WS_EX_NOACTIVATE : ex | WS_EX_NOACTIVATE;
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, (nint)ex);
    }

    private nint OnMessage(nint h, int message, nint w, nint l, ref bool handled)
    {
        switch (message)
        {
            case WM_MOUSEACTIVATE when !typing:
                handled = true;
                return MA_NOACTIVATE;
            case WM_DPICHANGED:
                // WPF resizes the window to Windows' suggestion. Put it back where it belongs afterwards.
                Dispatcher.BeginInvoke(() => { if (Where is { } a) { Place(a, true); if (View.Opacity > 0) Follow(); } });
                break;
            case WM_DISPLAYCHANGE:
                Dispatcher.BeginInvoke(() => { if (IsVisible) { Place(Area.OfFront(), true); if (View.Opacity > 0) Follow(); } Moved?.Invoke(); });
                break;
            case WM_SETTINGCHANGE or WM_POWERBROADCAST:
                // Light or dark, transparency, another high contrast theme, or Windows saves energy. It tells every window, also a hidden one.
                Dispatcher.BeginInvoke(Theme.Recheck);
                break;
        }
        return 0;
    }

    /// <summary>The window right behind this one, in which Windows blends the glass and the orb. Null: all of it is drawn here.</summary>
    public Lens? Lens { get; set { field = value; View.Lens = value; covers = []; } }

    /// <summary>Shows the strip on this monitor, above everything. Safe to call when it is already there.</summary>
    /// <param name="rehearsal">Nothing of it is to be seen.</param>
    public void Appear(Area where, bool rehearsal = false)
    {
        Unseen = UiNative.Hide(hwnd, Stage.HideFromCapture);
        Place(where);
        if (!IsVisible)
        {
            // The orb needs nothing of WPF, whose first picture takes a while. It sets off at once.
            if (!rehearsal) Follow();
            Coming?.Invoke();
            Show();
            Place(where);       // WPF may have moved it to where it thinks the window is
        }
        if (!rehearsal) Follow();
    }

    /// <summary>Has the window with the glass stand right behind this one, whatever came between them.</summary>
    public void Follow()
    {
        if (Lens is null || Where is not { } at || !GetWindowRect(hwnd, out var me)) return;
        Lens.Come(hwnd, me, at.Scale);
    }

    /// <summary>The strip in physical pixels, so every monitor scale works.</summary>
    private void Place(Area where, bool force = false)
    {
        Where = where;
        var work = where.Work;
        var width = Math.Min(work.Width, (int)Math.Ceiling((StageView.Wide + 2 * Glass.Shade + 24) * where.Scale));
        // Three quarters of the screen are enough for any card; a small screen gives all it has.
        var height = Math.Min(work.Height, (int)Math.Ceiling(Math.Clamp(work.Height / where.Scale * 0.76, 460, 860) * where.Scale));
        int x = work.Left + (work.Width - width) / 2, y = work.Top;
        GetWindowRect(hwnd, out var me);
        if (!force && me.Left == x && me.Top == y && me.Width == width && me.Height == height)
            SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        else SetWindowPos(hwnd, HWND_TOPMOST, x, y, width, height, SWP_NOACTIVATE);
    }

    private List<Cue.Core.Box> covers = [];

    /// <summary>Tells whoever looks at the screen for changes where the overlay draws: what moves there is not the app below.</summary>
    public void Cover()
    {
        if (!IsVisible || !GetWindowRect(hwnd, out var me)) return;
        var now = View.Covers(new(me.Left, me.Top, me.Width, me.Height), VisualTreeHelper.GetDpi(View).DpiScaleX);
        if (now.SequenceEqual(covers)) return;
        covers = now;
        Screen.Camera.WithoutUs.Covers(hwnd, now);
        if (Lens is { } lens) Screen.Camera.WithoutUs.Covers(lens.Handle, now);
    }

    /// <summary>A place of the view in screen pixels.</summary>
    public RECT OnScreen(Rect place)
    {
        if (place.IsEmpty || !GetWindowRect(hwnd, out var me)) return default;
        var scale = VisualTreeHelper.GetDpi(View).DpiScaleX;
        return new() { Left = me.Left + (int)Math.Floor(place.Left * scale), Top = me.Top + (int)Math.Floor(place.Top * scale), Right = me.Left + (int)Math.Ceiling(place.Right * scale), Bottom = me.Top + (int)Math.Ceiling(place.Bottom * scale) };
    }

    /// <summary>A place on the screen in the view's units.</summary>
    public Rect OnView(RECT place)
    {
        if (place.Width <= 0 || !GetWindowRect(hwnd, out var me)) return Rect.Empty;
        var scale = VisualTreeHelper.GetDpi(View).DpiScaleX;
        return new((place.Left - me.Left) / scale, (place.Top - me.Top) / scale, place.Width / scale, place.Height / scale);
    }

    /// <summary>Whether the pointer is over the text (or the message).</summary>
    public (bool Panel, bool Note) Pointer()
    {
        if (!IsVisible || !GetCursorPos(out var p) || !GetWindowRect(hwnd, out var me) || p.X < me.Left || p.X >= me.Right || p.Y < me.Top || p.Y >= me.Bottom) return default;
        var scale = VisualTreeHelper.GetDpi(View).DpiScaleX;
        var at = new Point((p.X - me.Left) / scale, (p.Y - me.Top) / scale);
        return (View.Up && View.Panel.Contains(at), View.NoteUp && View.Note.Contains(at));
    }

    /// <summary>Takes the focus for typing. False when Windows did not allow it; a click on the box still works then.</summary>
    /// <param name="how">For the log: which way it took.</param>
    public bool TakeFocus(out string how)
    {
        Typing = true;
        var got = Raise(hwnd, out how);
        Activate();
        return got;
    }
}
