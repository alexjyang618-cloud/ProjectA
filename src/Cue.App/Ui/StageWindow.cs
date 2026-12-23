// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Cue.Core;
using static Cue.App.Ui.UiNative;

namespace Cue.App.Ui;

/// <summary>
/// The window the stage stands in: a clear strip at the lower middle of one monitor. It is made once and only shown and
/// hidden after that, so the first frame needs no new window. It does not take the focus unless something is typed in it.
/// </summary>
internal sealed class StageWindow : Window
{
    private nint hwnd;
    private bool through = true, typing;
    /// <summary>The monitor it stands on. Follows when screens come or go.</summary>
    public Area? Where { get; private set; }

    public StageView View { get; } = new();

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
                Dispatcher.BeginInvoke(() => { if (Where is { } a) Place(a, true); });
                break;
            case WM_DISPLAYCHANGE:
                Dispatcher.BeginInvoke(() => { if (IsVisible) Place(Area.OfFront(), true); });
                break;
        }
        return 0;
    }

    /// <summary>Shows the strip on this monitor, above everything. Safe to call when it is already there.</summary>
    public void Appear(Area where)
    {
        SetWindowDisplayAffinity(hwnd, Stage.HideFromCapture ? WDA_EXCLUDEFROMCAPTURE : WDA_NONE);
        Place(where);
        if (IsVisible) return;
        Show();
        Place(where);       // WPF may have moved it to where it thinks the window is
    }

    /// <summary>The strip in physical pixels, so every monitor scale works.</summary>
    private void Place(Area where, bool force = false)
    {
        Where = where;
        var work = where.Work;
        var width = Math.Min(work.Width, (int)Math.Ceiling((StageView.Wide + 2 * Backdrop.Shade + 16) * where.Scale));
        // Three quarters of the screen are enough for any card; a small screen gives all it has.
        var height = Math.Min(work.Height, (int)Math.Ceiling(Math.Clamp(work.Height / where.Scale * 0.76, 460, 860) * where.Scale));
        int x = work.Left + (work.Width - width) / 2, y = work.Bottom - height;
        GetWindowRect(hwnd, out var me);
        if (!force && me.Left == x && me.Top == y && me.Width == width && me.Height == height)
            SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        else SetWindowPos(hwnd, HWND_TOPMOST, x, y, width, height, SWP_NOACTIVATE);
    }

    /// <summary>Whether the pointer is over the panel (or the toast), with a small margin.</summary>
    public (bool Panel, bool Note) Pointer()
    {
        if (!IsVisible || !GetCursorPos(out var p) || !GetWindowRect(hwnd, out var me) || p.X < me.Left || p.X >= me.Right || p.Y < me.Top || p.Y >= me.Bottom) return default;
        var scale = VisualTreeHelper.GetDpi(View).DpiScaleX;
        var at = new Point((p.X - me.Left) / scale, (p.Y - me.Top) / scale);
        return (View.Up && View.Panel.Contains(at), View.NoteUp && View.Note.Contains(at));
    }

    /// <summary>Takes the focus for typing. False when Windows did not allow it; a click on the box still works then.</summary>
    public bool TakeFocus()
    {
        Typing = true;
        var got = Raise(hwnd);
        Activate();
        if (!got) Log.Info("stage", "the typed box did not get the focus");
        return got;
    }
}
