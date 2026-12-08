using System.Runtime.InteropServices;
using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader.Frames;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using WinRT;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using static Mining.Reader.Capture.NativeMethods;

namespace Mining.Reader.Capture;

/// <summary>
/// Captures the game window itself with Windows.Graphics.Capture (WGC), not the screen. Only the game's
/// own pixels are in these frames, so an overlay drawn on top of the game never reaches the reader.
/// The client area is cut out of the window frame, so the frame matches the GDI source's client pixels.
/// <see cref="GameWindow"/> is set whenever the game window is found, even when this source could not
/// deliver a frame: the caller then falls back to a screen copy for that tick.
/// Not thread-safe by itself: the caller serialises <see cref="Capture"/> and <see cref="CaptureRegion"/>.
/// </summary>
public sealed class WgcFrameSource : IGameFrames, IDisposable
{
    private static IGraphicsCaptureItemInterop? _itemFactory;
    private static readonly Guid GraphicsCaptureItemIid = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");
    private static readonly Guid Texture2DIid = new("6F15AAF2-D208-4E89-9AB4-489535D34F9C");
    private const int FramePoolBuffers = 2;
    private const int FirstFrameWaitMs = 500;

    private readonly Func<nint> _findWindow;
    private ID3D11Device? _d3d;
    private ID3D11DeviceContext? _context;
    private IDirect3DDevice? _device;
    private Direct3D11CaptureFramePool? _pool;
    private GraphicsCaptureSession? _session;
    private GraphicsCaptureItem? _item;
    private ID3D11Texture2D? _staging;
    private nint _hwnd;
    private SizeInt32 _poolSize;
    private bool _closed;
    private Frame? _client;
    private bool _awaitingFirstFrame; // only a new session waits for its first frame; a black frame must not stall every read
    private GameWindowInfo? _gameWindow;

    public WgcFrameSource(string processName = "StarCitizen")
        : this(() => GameProcess.MainWindow(GameProcess.Ids(processName)))
    {
    }

    /// <summary>Test seam: captures the window <paramref name="findWindow"/> returns (0 for none).</summary>
    internal WgcFrameSource(Func<nint> findWindow)
    {
        ArgumentNullException.ThrowIfNull(findWindow);
        _findWindow = findWindow;
    }

    /// <summary>The game window at the last <see cref="Capture"/>: null when it is absent, minimised or zero-sized.</summary>
    public GameWindowInfo? GameWindow => _gameWindow;

    /// <summary>
    /// The newest copy of the game's client area, or null when there is no frame yet, the window is absent,
    /// or the copy is all black. Never throws.
    /// </summary>
    public Frame? Capture()
    {
        try
        {
            using var dpi = PerMonitorDpiScope.Enter();
            var hwnd = _findWindow();
            if (hwnd == 0 || IsIconic(hwnd) || GdiFrameSource.LocateClient(hwnd) is not { } rect
                || !GdiFrameSource.IsCapturableSize(rect.Width, rect.Height))
            {
                _gameWindow = null;
                return null;
            }
            _gameWindow = new GameWindowInfo(rect, GdiFrameSource.MonitorName(hwnd), GdiFrameSource.MonitorScale(hwnd));

            if (hwnd != _hwnd || _closed)
                StartSession(hwnd);
            Pump(waitForFirst: _awaitingFirstFrame);
            return _client;
        }
        catch (Exception)
        {
            // The window is still there (GameWindow stays set), so the caller may use a screen copy this tick.
            StopSession();
            return null;
        }
    }

    /// <summary>
    /// A piece of the game's client area (client pixels) from the newest frame, for following the scan panel.
    /// Null when there is no frame, the piece is not wholly inside the client area, or the copy fails. Never throws.
    /// </summary>
    public Frame? CaptureRegion(PixelRect clientRegion)
    {
        try
        {
            if (_client is not { } client || _session is null) return null;
            if (!ClientRegionFits(clientRegion, client.Width, client.Height)) return null;
            Pump(waitForFirst: false);
            if (_client is not { } latest) return null;
            if (!ClientRegionFits(clientRegion, latest.Width, latest.Height)) return null;
            return CropClient(latest, clientRegion);
        }
        catch (Exception)
        {
            StopSession();
            return null;
        }
    }

    /// <summary>True when a client-pixel rectangle is at least 8 by 8 and wholly inside a client of the given size.</summary>
    public static bool ClientRegionFits(PixelRect region, int clientWidth, int clientHeight) =>
        region.Width >= 8 && region.Height >= 8 && region.X >= 0 && region.Y >= 0
        && region.X + region.Width <= clientWidth && region.Y + region.Height <= clientHeight;

    /// <summary>The client rectangle inside the window frame: the client origin minus the frame origin, client-sized.</summary>
    public static PixelRect ClientInFrame(PixelRect clientScreen, PixelRect frameScreen) =>
        new(clientScreen.X - frameScreen.X, clientScreen.Y - frameScreen.Y, clientScreen.Width, clientScreen.Height);

    /// <summary>Cuts a piece out of a client frame (BGRA, top-down). Pure.</summary>
    public static Frame CropClient(Frame client, PixelRect region)
    {
        var rowBytes = region.Width * 4;
        var bytes = new byte[rowBytes * region.Height];
        for (var y = 0; y < region.Height; y++)
        {
            Buffer.BlockCopy(client.Bgra, ((region.Y + y) * client.Width + region.X) * 4, bytes, y * rowBytes, rowBytes);
        }
        return new Frame(region.Width, region.Height, bytes);
    }

    public void Dispose()
    {
        StopSession();
        _device = null; // a Windows Runtime object: released when its wrapper is collected (it has no Dispose)
        _context?.Dispose();
        _context = null;
        _d3d?.Dispose();
        _d3d = null;
    }

    private void StartSession(nint hwnd)
    {
        StopSession();
        EnsureDevice();
        ItemFactory().CreateForWindow(hwnd, GraphicsCaptureItemIid, out var itemPointer);
        _item = MarshalInspectable<GraphicsCaptureItem>.FromAbi(itemPointer); // takes over the reference
        _item.Closed += (_, _) => _closed = true;
        _closed = false;

        _poolSize = _item.Size;
        _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_device!, DirectXPixelFormat.B8G8R8A8UIntNormalized, FramePoolBuffers, _poolSize);
        _session = _pool.CreateCaptureSession(_item);
        TrySet(() => _session.IsCursorCaptureEnabled = false);
        TrySet(() => HideBorder(_session)); // Windows 11: no yellow border round the game
        _session.StartCapture();
        _hwnd = hwnd;
        _client = null;
        _awaitingFirstFrame = true;
    }

    private void EnsureDevice()
    {
        if (_device is not null) return;
        D3D11.D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport,
            [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0], out _d3d, out _, out _context).CheckError();
        using var dxgi = _d3d!.QueryInterface<IDXGIDevice>();
        if (CreateDirect3D11DeviceFromDXGIDevice(dxgi.NativePointer, out var devicePointer) != 0)
            throw new InvalidOperationException("CreateDirect3D11DeviceFromDXGIDevice failed");
        _device = MarshalInspectable<IDirect3DDevice>.FromAbi(devicePointer); // takes over the reference
    }

    private static IGraphicsCaptureItemInterop ItemFactory()
    {
        if (_itemFactory is { } cached) return cached;
        const string className = "Windows.Graphics.Capture.GraphicsCaptureItem";
        Check(WindowsCreateString(className, className.Length, out var name));
        try
        {
            var iid = typeof(IGraphicsCaptureItemInterop).GUID;
            Check(RoGetActivationFactory(name, in iid, out var factory));
            try
            {
                _itemFactory = (IGraphicsCaptureItemInterop)Marshal.GetObjectForIUnknown(factory);
            }
            finally
            {
                Marshal.Release(factory);
            }
        }
        finally
        {
            WindowsDeleteString(name);
        }
        return _itemFactory;
    }

    /// <summary>Turns off the Windows 11 capture border (IGraphicsCaptureSession3); older Windows has no such property.</summary>
    private static void HideBorder(GraphicsCaptureSession session)
    {
        var session3 = (IGraphicsCaptureSession3)(object)session;
        var hr = session3.put_IsBorderRequired(false);
        if (hr != 0) Marshal.ThrowExceptionForHR(hr);
    }


    private static void Check(int hresult)
    {
        if (hresult != 0) Marshal.ThrowExceptionForHR(hresult);
    }

    private void StopSession()
    {
        _session?.Dispose();
        _session = null;
        _pool?.Dispose();
        _pool = null;
        _item = null;
        _hwnd = 0;
        _client = null;
        _staging?.Dispose();
        _staging = null;
    }

    /// <summary>Takes the newest frame that arrived, copying its client area into <see cref="_client"/>.</summary>
    private void Pump(bool waitForFirst)
    {
        if (_pool is null) return;
        var deadline = DateTime.UtcNow.AddMilliseconds(waitForFirst ? FirstFrameWaitMs : 0);
        Direct3D11CaptureFrame? newest = null;
        while (true)
        {
            var next = _pool.TryGetNextFrame();
            if (next is not null)
            {
                newest?.Dispose(); // drain the queue: only the newest frame is copied
                newest = next;
                continue;
            }
            if (newest is not null || DateTime.UtcNow >= deadline) break;
            Thread.Sleep(5);
        }

        if (newest is null) return;
        _awaitingFirstFrame = false; // a frame arrived, whatever it shows
        try
        {
            var size = newest.ContentSize;
            if (size.Width != _poolSize.Width || size.Height != _poolSize.Height)
            {
                _pool.Recreate(_device!, DirectXPixelFormat.B8G8R8A8UIntNormalized, FramePoolBuffers, size);
                _poolSize = size;
                return; // the next frame comes at the new size
            }
            CopyClient(newest);
        }
        finally
        {
            newest.Dispose();
        }
    }

    private void CopyClient(Direct3D11CaptureFrame frame)
    {
        var access = frame.Surface.As<IDirect3DDxgiInterfaceAccess>();
        access.GetInterface(Texture2DIid, out var texturePointer);
        using var texture = new ID3D11Texture2D(texturePointer);
        var desc = texture.Description;

        if (GdiFrameSource.LocateClient(_hwnd) is not { } clientScreen) return;
        if (!DwmFrameBounds(_hwnd, out var frameScreen)) return;
        var inFrame = ClientInFrame(clientScreen, frameScreen);
        if (!ClientRegionFits(inFrame, (int)desc.Width, (int)desc.Height)) return;

        EnsureStaging(desc);
        _context!.CopyResource(_staging!, texture);
        var mapped = _context.Map(_staging!, 0, MapMode.Read);
        try
        {
            var bytes = new byte[inFrame.Width * inFrame.Height * 4];
            var rowBytes = inFrame.Width * 4;
            for (var y = 0; y < inFrame.Height; y++)
            {
                var source = mapped.DataPointer + (nint)((inFrame.Y + y) * (long)mapped.RowPitch + inFrame.X * 4L);
                Marshal.Copy(source, bytes, y * rowBytes, rowBytes);
            }
            var colour = 0;
            for (var i = 0; i < bytes.Length; i += 4)
            {
                colour |= bytes[i] | bytes[i + 1] | bytes[i + 2];
                bytes[i + 3] = 255;
            }
            _client = colour == 0 ? null : new Frame(inFrame.Width, inFrame.Height, bytes);
        }
        finally
        {
            _context.Unmap(_staging!, 0);
        }
    }

    private void EnsureStaging(Texture2DDescription source)
    {
        if (_staging is { } existing && existing.Description.Width == source.Width && existing.Description.Height == source.Height)
            return;
        _staging?.Dispose();
        _staging = _d3d!.CreateTexture2D(new Texture2DDescription
        {
            Width = source.Width,
            Height = source.Height,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Staging,
            BindFlags = BindFlags.None,
            CPUAccessFlags = CpuAccessFlags.Read,
            MiscFlags = ResourceOptionFlags.None,
        });
    }

    private static void TrySet(Action set)
    {
        try
        {
            set();
        }
        catch (Exception)
        {
            // Optional behaviour that this Windows build does not offer.
        }
    }

    private static bool DwmFrameBounds(nint hwnd, out PixelRect bounds)
    {
        var hr = DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out var rect, (uint)Marshal.SizeOf<RECT>());
        bounds = new PixelRect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
        return hr == 0 && bounds.Width > 0 && bounds.Height > 0;
    }

    [DllImport("d3d11.dll", ExactSpelling = true)]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgiDevice, out nint graphicsDevice);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int RoGetActivationFactory(nint activatableClassId, in Guid iid, out nint factory);

    [DllImport("combase.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string sourceString, int length, out nint hstring);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int WindowsDeleteString(nint hstring);

    /// <summary>windows.graphics.capture.interop.h: creates a capture item for a window or monitor (an IUnknown interface).</summary>
    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGraphicsCaptureItemInterop
    {
        void CreateForWindow(nint window, in Guid iid, out nint result);
        void CreateForMonitor(nint monitor, in Guid iid, out nint result);
    }

    /// <summary>windows.graphics.directx.direct3d11.interop.h: the DXGI texture behind a capture frame's surface (an IUnknown interface).</summary>
    [ComImport, Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDirect3DDxgiInterfaceAccess
    {
        void GetInterface(in Guid iid, out nint result);
    }

    /// <summary>
    /// windows.graphics.capture.idl: IGraphicsCaptureSession3 (the Windows 11 border setting). It derives from
    /// IInspectable, so the three IInspectable slots come first; .NET cannot marshal IInspectable interfaces itself.
    /// </summary>
    [ComImport, Guid("F2CDD966-22AE-5EA1-9596-3A289344C3BE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGraphicsCaptureSession3
    {
        void GetIids(out uint count, out nint iids);
        void GetRuntimeClassName(out nint name);
        void GetTrustLevel(out int level);
        [PreserveSig] int get_IsBorderRequired(out bool value);
        [PreserveSig] int put_IsBorderRequired(bool value);
    }
}
