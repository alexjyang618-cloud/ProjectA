using System.Runtime.InteropServices;
using Windows.Graphics.DirectX;
using Windows.Graphics.Effects;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;

namespace Cue.App.Ui;

/// <summary>What Windows' compositor needs beside its WinRT face: a target in a plain window, pictures from memory, and effects by their number.</summary>
internal static unsafe class LensNative
{
    [StructLayout(LayoutKind.Sequential)] private struct QueueOptions { public int Size, Thread, Apartment; }
    [StructLayout(LayoutKind.Sequential)] private struct Part { public uint Left, Top, Front, Right, Bottom, Back; }
    [StructLayout(LayoutKind.Sequential)] public struct MSG { public nint Hwnd; public uint Message; public nint W, L; public uint Time; public int X, Y; }
    // Only what stands first in DWM_TIMING_INFO is read, so only that is described. Windows wants the size of all of it.
    [StructLayout(LayoutKind.Sequential, Pack = 1, Size = 328)] private struct Timing { public uint Size, Rate, Per; public ulong Refresh; }

    [DllImport("CoreMessaging.dll")] private static extern int CreateDispatcherQueueController(QueueOptions options, out nint controller);
    [DllImport("d3d11.dll")] private static extern int D3D11CreateDevice(nint adapter, int driver, nint software, uint flags, nint levels, uint count, uint sdk, out nint device, out int level, out nint context);
    [DllImport("dcomp.dll")] private static extern uint DCompositionWaitForCompositorClock(uint count, nint handles, uint ms);
    [DllImport("dwmapi.dll")] private static extern int DwmFlush();
    [DllImport("dwmapi.dll")] private static extern int DwmGetCompositionTimingInfo(nint hwnd, ref Timing info);
    [DllImport("user32.dll")] public static extern bool PeekMessageW(out MSG message, nint hwnd, uint first, uint last, uint remove);
    [DllImport("user32.dll")] public static extern nint DispatchMessageW(ref MSG message);
    [DllImport("user32.dll")] public static extern uint MsgWaitForMultipleObjectsEx(uint count, nint* handles, uint ms, uint mask, uint flags);

    private static nint Slot(nint of, int index) => ((nint*)*(nint*)of)[index];
    private static nint Native(object of) => ((WinRT.IWinRTObject)of).NativeObject.ThisPtr;
    private static void Need(int result) => Marshal.ThrowExceptionForHR(result);

    /// <summary>The compositor works for the thread that makes it, and needs this queue there.</summary>
    public static void Queue() => Need(CreateDispatcherQueueController(new() { Size = sizeof(QueueOptions), Thread = 2, Apartment = 0 }, out _));

    // ---- whether Windows really blurs ----

    // The beginning of DXGI_ADAPTER_DESC1 is the name, and what lies between the numbers and the flags is not needed.
    [StructLayout(LayoutKind.Explicit, Size = 312)] private struct Card { [FieldOffset(256)] public uint Maker; [FieldOffset(304)] public uint Flags; }

    [DllImport("dxgi.dll")] private static extern int CreateDXGIFactory1(in Guid iid, out nint factory);
    private static nint cards;

    /// <summary>The graphics cards, the one with the main screen first, and Windows' own stand-in for one. For one thread. Quick after the first time, as long as none comes or goes.</summary>
    public static List<(uint Maker, uint Flags)> Cards()
    {
        if (cards != 0 && ((delegate* unmanaged<nint, int>)Slot(cards, 13))(cards) == 0) { Marshal.Release(cards); cards = 0; }
        if (cards == 0) Need(CreateDXGIFactory1(new Guid("770aae78-f26f-4dba-a829-253c83d1b387"), out cards));
        var all = new List<(uint, uint)>();
        nint one;
        while (all.Count < 16 && ((delegate* unmanaged<nint, uint, nint*, int>)Slot(cards, 12))(cards, (uint)all.Count, &one) == 0)
        {
            Card card;
            try { Need(((delegate* unmanaged<nint, Card*, int>)Slot(one, 10))(one, &card)); } finally { Marshal.Release(one); }
            all.Add((card.Maker, card.Flags));
        }
        return all;
    }

    /// <summary>Windows' own word on its effects, for a window of the calling thread. Apps from the Store ask for their view, and Cue has none.</summary>
    public static CompositionCapabilities Abilities(nint hwnd)
    {
        using var maker = WinRT.ActivationFactory.Get("Windows.UI.Composition.CompositionCapabilities", new Guid("2C9DB356-E70D-4642-8298-BC4AA5B4865C"));
        nint made;
        Need(((delegate* unmanaged<nint, nint, nint*, int>)Slot(maker.ThisPtr, 6))(maker.ThisPtr, hwnd, &made));
        try { return CompositionCapabilities.FromAbi(made); } finally { Marshal.Release(made); }
    }

    private static bool noClock;

    /// <summary>Waits until Windows begins its next picture of the screen.</summary>
    public static void NextFrame()
    {
        if (!noClock)
        {
            const uint failed = uint.MaxValue;
            try { if (DCompositionWaitForCompositorClock(0, 0, 100) == failed) Thread.Sleep(16); return; }
            catch (EntryPointNotFoundException) { noClock = true; }
        }
        // With no screen to draw for, both come back at once, and whoever asks again and again must not spin.
        if (DwmFlush() != 0) Thread.Sleep(16);
    }

    /// <summary>Seconds from one refresh to the next.</summary>
    public static double Refresh()
    {
        var info = new Timing { Size = (uint)sizeof(Timing) };
        return DwmGetCompositionTimingInfo(0, ref info) == 0 && info.Refresh > 0 ? info.Refresh / (double)System.Diagnostics.Stopwatch.Frequency : 1.0 / 60;
    }

    public static DesktopWindowTarget Target(Compositor compositor, nint hwnd)
    {
        Need(Marshal.QueryInterface(Native(compositor), new Guid("29E691FA-4567-4DCA-B319-D0F207EB6807"), out var desktop));
        try
        {
            nint made;
            Need(((delegate* unmanaged<nint, nint, int, nint*, int>)Slot(desktop, 3))(desktop, hwnd, 1, &made));
            try { return DesktopWindowTarget.FromAbi(made); } finally { Marshal.Release(made); }
        }
        finally { Marshal.Release(desktop); }
    }

    /// <summary>Takes pictures from memory to the compositor. They are painted by the processor already, so a device without a graphics card does: it needs no driver in Cue, no memory for one, and cannot be lost.</summary>
    public sealed class Easel
    {
        private readonly nint context;
        private readonly CompositionGraphicsDevice graphics;

        public Easel(Compositor compositor)
        {
            const int warp = 5;
            const uint bgra = 0x20, sdk = 7;
            Need(D3D11CreateDevice(0, warp, 0, bgra, 0, 0, sdk, out var device, out _, out context));
            Need(Marshal.QueryInterface(Native(compositor), new Guid("25297D5C-3AD4-4C9C-B5CF-E36A38512330"), out var maker));
            nint made;
            Need(((delegate* unmanaged<nint, nint, nint*, int>)Slot(maker, 5))(maker, device, &made));
            graphics = CompositionGraphicsDevice.FromAbi(made);
            foreach (var one in new[] { made, maker, device }) Marshal.Release(one);
        }

        public Canvas Make(int wide, int high) => new(context, graphics.CreateDrawingSurface(new(wide, high), DirectXPixelFormat.B8G8R8A8UIntNormalized, DirectXAlphaMode.Premultiplied), wide, high);
    }

    /// <summary>A picture that the compositor shows.</summary>
    public sealed class Canvas : IDisposable
    {
        private readonly nint context, surface;
        private readonly int wide, high;
        public CompositionDrawingSurface Surface { get; }

        internal Canvas(nint context, CompositionDrawingSurface made, int wide, int high)
        {
            (this.context, this.wide, this.high, Surface) = (context, wide, high, made);
            Need(Marshal.QueryInterface(Native(made), new Guid("FD04E6E3-FE0C-4C3C-AB19-A07601A576EE"), out surface));
        }

        public void Dispose() { Marshal.Release(surface); Surface.Dispose(); }

        /// <summary>Puts a picture on it, or only the middle of one.</summary>
        /// <param name="edge">So many pixels on each side are as they were.</param>
        public void Put(byte[] pixels, int edge = 0)
        {
            var part = new UiNative.RECT { Left = edge, Top = edge, Right = wide - edge, Bottom = high - edge };
            var texture = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
            nint into;
            UiNative.POINT at;
            Need(((delegate* unmanaged<nint, UiNative.RECT*, Guid*, nint*, UiNative.POINT*, int>)Slot(surface, 3))(surface, &part, &texture, &into, &at));
            var box = new Part { Left = (uint)at.X, Top = (uint)at.Y, Right = (uint)(at.X + part.Width), Bottom = (uint)(at.Y + part.Height), Back = 1 };
            fixed (byte* from = pixels) ((delegate* unmanaged<nint, nint, uint, Part*, byte*, uint, uint, void>)Slot(context, 48))(context, into, 0, &box, from + (edge * wide + edge) * 4, (uint)wide * 4, 0);
            Marshal.Release(into);
            Need(((delegate* unmanaged<nint, int>)Slot(surface, 4))(surface));
        }
    }

    // ---- shapes ----

    [DllImport("d2d1.dll")] private static extern int D2D1CreateFactory(int kind, in Guid iid, nint options, out nint factory);
    private static nint shapes;

    [ComImport, Guid("0657AF73-53FD-47CF-84FF-C8492D2A80A3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShapeNative
    {
        [PreserveSig] int GetGeometry(out nint geometry);
        [PreserveSig] int TryGetGeometryUsingFactory(nint factory, out nint geometry);
    }

    /// <summary>A path of Direct2D as the compositor wants it handed over.</summary>
    private sealed class Shape(nint geometry) : Windows.Graphics.IGeometrySource2D, IShapeNative, ICustomQueryInterface
    {
        private static readonly Guid Face = typeof(IShapeNative).GUID;

        CustomQueryInterfaceResult ICustomQueryInterface.GetInterface(ref Guid iid, out nint face)
        {
            face = iid == Face ? Marshal.GetComInterfaceForObject(this, typeof(IShapeNative), CustomQueryInterfaceMode.Ignore) : 0;
            return face == 0 ? CustomQueryInterfaceResult.NotHandled : CustomQueryInterfaceResult.Handled;
        }

        public int GetGeometry(out nint of) { Marshal.AddRef(of = geometry); return 0; }
        public int TryGetGeometryUsingFactory(nint factory, out nint of) { of = 0; return unchecked((int)0x80004001); }
        ~Shape() => Marshal.Release(geometry);
    }

    [StructLayout(LayoutKind.Sequential)] private struct Curve { public System.Numerics.Vector2 A, B, C; }

    /// <summary>A closed line of curves, each given by its two handles and its end.</summary>
    public static CompositionPath Path(System.Numerics.Vector2 start, ReadOnlySpan<System.Numerics.Vector2> curves)
    {
        if (shapes == 0) Need(D2D1CreateFactory(0, new Guid("06152247-6f50-465a-9245-118bfd3b6007"), 0, out shapes));
        nint path, sink;
        Need(((delegate* unmanaged<nint, nint*, int>)Slot(shapes, 10))(shapes, &path));
        Need(((delegate* unmanaged<nint, nint*, int>)Slot(path, 17))(path, &sink));
        ((delegate* unmanaged<nint, System.Numerics.Vector2, int, void>)Slot(sink, 5))(sink, start, 0);
        fixed (System.Numerics.Vector2* all = curves) ((delegate* unmanaged<nint, Curve*, uint, void>)Slot(sink, 7))(sink, (Curve*)all, (uint)curves.Length / 3);
        ((delegate* unmanaged<nint, int, void>)Slot(sink, 8))(sink, 1);
        Need(((delegate* unmanaged<nint, int>)Slot(sink, 9))(sink));
        Marshal.Release(sink);
        return new(new Shape(path));
    }

    // ---- effects ----

    private const string Saturation = "5CB2D9CF-327D-459F-A0CE-40C0B2086BF7", Flood = "61C23C20-AE69-4D8E-94CF-50078DF638F2", Blend = "81C5B77B-13F8-4CDD-AD20-C890547AC65D";
    private const uint Multiply = 0, Screen = 1, Darken = 2, Lighten = 3;

    /// <summary>The screen behind the window, blurred by Windows, with <see cref="Core.Look.GlassTone"/> over it. Cue never gets to see it.</summary>
    public static CompositionBrush Behind(Compositor compositor, bool dark)
    {
        static Effect Grey(double v) => new(Flood, [new[] { (float)v, (float)v, (float)v, 1f }]);
        var colour = new Effect(Saturation, [(float)Core.Look.GlassTone.Colour], new CompositionEffectSourceParameter("behind"));
        // To screen with a grey lifts towards white by that much, to multiply by one lowers towards black.
        var lifted = new Effect(Blend, [dark ? Multiply : Screen], colour, Grey(dark ? 1 - Core.Look.GlassTone.Lift : Core.Look.GlassTone.Lift));
        var all = new Effect(Blend, [dark ? Darken : Lighten], lifted, Grey(dark ? Core.Look.GlassTone.Ceiling : Core.Look.GlassTone.Floor));
        var brush = compositor.CreateEffectFactory(all).CreateBrush();
        brush.SetSourceParameter("behind", compositor.CreateHostBackdropBrush());
        return brush;
    }

    [ComImport, Guid("2FC57384-A068-44D7-A331-30982FCF7177"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEffectNative
    {
        [PreserveSig] int GetEffectId(out Guid id);
        [PreserveSig] int GetNamedPropertyMapping([MarshalAs(UnmanagedType.LPWStr)] string name, out uint index, out int mapping);
        [PreserveSig] int GetPropertyCount(out uint count);
        [PreserveSig] int GetProperty(uint index, out nint value);
        [PreserveSig] int GetSource(uint index, out nint source);
        [PreserveSig] int GetSourceCount(out uint count);
    }

    /// <summary>One of Direct2D's effects as the compositor wants it described: its number, its values in their order, and what goes into it.</summary>
    private sealed class Effect(string id, object[] values, params IGraphicsEffectSource[] sources) : IGraphicsEffect, IGraphicsEffectSource, IEffectNative, ICustomQueryInterface
    {
        private static readonly Guid Face = typeof(IEffectNative).GUID, Value = new("4BD682DD-7554-40E9-9A9B-82654EDE7E62"), Source = new("2D8F9DDC-4339-4EB9-9216-F9DEB75658A2");
        public string Name { get; set; } = "";

        // The WinRT half of this object is .NET's affair. This half is plain COM, and has to be handed out by hand.
        CustomQueryInterfaceResult ICustomQueryInterface.GetInterface(ref Guid iid, out nint face)
        {
            face = iid == Face ? Marshal.GetComInterfaceForObject(this, typeof(IEffectNative), CustomQueryInterfaceMode.Ignore) : 0;
            return face == 0 ? CustomQueryInterfaceResult.NotHandled : CustomQueryInterfaceResult.Handled;
        }

        private static int As(object what, Guid iid, out nint face)
        {
            var of = WinRT.MarshalInspectable<object>.FromManaged(what);
            try { return Marshal.QueryInterface(of, in iid, out face); } finally { Marshal.Release(of); }
        }

        public int GetEffectId(out Guid number) { number = new(id); return 0; }
        public int GetNamedPropertyMapping(string name, out uint index, out int mapping) { (index, mapping) = (0, 0); return unchecked((int)0x80070057); }
        public int GetPropertyCount(out uint count) { count = (uint)values.Length; return 0; }
        public int GetProperty(uint index, out nint value) => As(values[index], Value, out value);
        public int GetSource(uint index, out nint source) => As(sources[index], Source, out source);
        public int GetSourceCount(out uint count) { count = (uint)sources.Length; return 0; }
    }
}
