using System.Runtime.InteropServices;
using System.Text;

namespace LocalWallpaper;

/// <summary>
/// The few Direct3D 11 calls this app needs, made straight into the copy that ships with Windows.
/// The numbers are each method's position in its COM interface.
/// </summary>
internal static unsafe class D3D
{
    public const uint FormatBgra8 = 87, FormatRg8 = 49, FormatR8 = 61, FormatRgba16Float = 10;
    public const uint BindRead = 0x8, BindDraw = 0x20;
    public const int DeviceRemoved = unchecked((int)0x887A0005), DeviceReset = unchecked((int)0x887A0007), StillDrawing = unchecked((int)0x887A000A);

    [StructLayout(LayoutKind.Sequential)]
    public struct TextureDesc { public uint Width, Height, Mips, ArraySize, Format, Samples, Quality, Usage, Bind, Cpu, Misc; }
    [StructLayout(LayoutKind.Sequential)]
    public struct BufferDesc { public uint Bytes, Usage, Bind, Cpu, Misc, Stride; }
    [StructLayout(LayoutKind.Sequential)]
    public struct SamplerDesc { public uint Filter, U, V, W; public float LodBias; public uint Anisotropy, Compare; public fixed float Border[4]; public float MinLod, MaxLod; }
    [StructLayout(LayoutKind.Sequential)]
    public struct SwapDesc { public uint Width, Height, Format; public int Stereo; public uint Samples, Quality, Usage, Buffers, Scaling, Effect, Alpha, Flags; }
    [StructLayout(LayoutKind.Sequential)]
    public struct Mapped { public byte* Data; public uint RowPitch, DepthPitch; }

    [DllImport("d3d11")]
    private static extern int D3D11CreateDevice(nint adapter, int driver, nint software, uint flags, uint* levels, uint levelCount, uint sdk, nint* device, uint* level, nint* context);
    [DllImport("d3dcompiler_47")]
    private static extern int D3DCompile(byte* src, nuint length, [MarshalAs(UnmanagedType.LPStr)] string name, nint defines, nint include,
        [MarshalAs(UnmanagedType.LPStr)] string entry, [MarshalAs(UnmanagedType.LPStr)] string target, uint flags1, uint flags2, nint* code, nint* errors);

    public static void* Method(nint obj, int slot) => (*(void***)obj)[slot];
    public static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }

    public static void Release(ref nint obj)
    {
        if (obj != 0) ((delegate* unmanaged<nint, uint>)Method(obj, 2))(obj);
        obj = 0;
    }

    public static nint Query(nint obj, Guid iid)
    {
        nint result;
        Check(((delegate* unmanaged<nint, Guid*, nint*, int>)Method(obj, 0))(obj, &iid, &result));
        return result;
    }

    private static readonly Guid DxgiDevice = new("77db970f-6276-48ba-ba28-070143b4392c"); // IDXGIDevice1

    public static (nint Device, nint Context) CreateDevice()
    {
        const uint bgra = 0x20, video = 0x800;
        uint level = 0xb000; // feature level 11_0
        nint device, context;
        if (D3D11CreateDevice(0, 1, 0, bgra | video, &level, 1, 7, &device, null, &context) < 0)
            Check(D3D11CreateDevice(0, 1, 0, bgra, &level, 1, 7, &device, null, &context));

        // Windows decodes videos on its own threads, using this same device.
        nint locks = Query(context, new Guid("9b7e4e00-342c-4106-a19f-4f2704f689f0")); // ID3D10Multithread
        ((delegate* unmanaged<nint, int, int>)Method(locks, 5))(locks, 1);
        Release(ref locks);

        // Everything else that wants the graphics card goes first.
        nint dxgi = Query(device, DxgiDevice);
        ((delegate* unmanaged<nint, int, int>)Method(dxgi, 10))(dxgi, -7);
        // All monitors share this limit on waiting frames, so a low one lets the first monitor drawn shut out the others.
        // Each monitor's own two buffers already keep its queue short.
        const uint most = 16;
        ((delegate* unmanaged<nint, uint, int>)Method(dxgi, 12))(dxgi, most);
        Release(ref dxgi);
        return (device, context);
    }

    public static byte[] Compile(string source, string name, string entry, string target)
    {
        byte[] text = Encoding.UTF8.GetBytes(source);
        nint code = 0, errors = 0;
        int hr;
        fixed (byte* p = text) hr = D3DCompile(p, (nuint)text.Length, name, 0, 0, entry, target, 1 << 15, 0, &code, &errors);
        string message = errors != 0 ? Encoding.UTF8.GetString(Blob(errors)).TrimEnd('\0') : "";
        Release(ref errors);
        if (hr < 0) throw new InvalidOperationException($"Shader {name} did not compile:\n{message}");
        byte[] result = Blob(code).ToArray();
        Release(ref code);
        return result;
    }

    private static ReadOnlySpan<byte> Blob(nint blob) => new(
        ((delegate* unmanaged<nint, void*>)Method(blob, 3))(blob),
        (int)((delegate* unmanaged<nint, nuint>)Method(blob, 4))(blob));

    public static nint CreateVertexShader(nint device, byte[] code) => CreateShader(device, 12, code);
    public static nint CreatePixelShader(nint device, byte[] code) => CreateShader(device, 15, code);
    private static nint CreateShader(nint device, int slot, byte[] code)
    {
        nint shader;
        fixed (byte* p = code)
            Check(((delegate* unmanaged<nint, byte*, nuint, nint, nint*, int>)Method(device, slot))(device, p, (nuint)code.Length, 0, &shader));
        return shader;
    }

    public static nint CreateConstantBuffer(nint device, int bytes)
    {
        var desc = new BufferDesc { Bytes = (uint)bytes, Bind = 0x4 };
        nint buffer;
        Check(((delegate* unmanaged<nint, BufferDesc*, void*, nint*, int>)Method(device, 3))(device, &desc, null, &buffer));
        return buffer;
    }

    public static nint CreateSampler(nint device, uint addressMode)
    {
        var desc = new SamplerDesc { Filter = 0x15, U = addressMode, V = addressMode, W = addressMode, Anisotropy = 1, Compare = 1, MaxLod = float.MaxValue };
        nint sampler;
        Check(((delegate* unmanaged<nint, SamplerDesc*, nint*, int>)Method(device, 23))(device, &desc, &sampler));
        return sampler;
    }

    public static nint CreateTexture(nint device, TextureDesc desc)
    {
        nint texture;
        Check(((delegate* unmanaged<nint, TextureDesc*, void*, nint*, int>)Method(device, 5))(device, &desc, null, &texture));
        return texture;
    }

    /// <summary>Uploads an image and returns a view the shader can read. The view keeps the texture alive.</summary>
    public static nint CreateImage(nint device, nint context, byte[] pixels, int width, int height, uint format, int bytesPerPixel, bool mips)
    {
        nint texture = CreateTexture(device, new TextureDesc
        {
            Width = (uint)width, Height = (uint)height, Mips = mips ? 0u : 1u, ArraySize = 1, Format = format, Samples = 1,
            Bind = mips ? 0x28u : 0x8u, Misc = mips ? 1u : 0u,
        });
        fixed (byte* p = pixels) UpdateSubresource(context, texture, p, (uint)(width * bytesPerPixel));
        nint view = CreateReadView(device, texture);
        if (mips) ((delegate* unmanaged<nint, nint, void>)Method(context, 54))(context, view);
        Release(ref texture);
        return view;
    }

    public static nint CreateReadView(nint device, nint texture)
    {
        nint view;
        Check(((delegate* unmanaged<nint, nint, void*, nint*, int>)Method(device, 7))(device, texture, null, &view));
        return view;
    }

    public static nint CreateTargetView(nint device, nint texture)
    {
        nint view;
        Check(((delegate* unmanaged<nint, nint, void*, nint*, int>)Method(device, 9))(device, texture, null, &view));
        return view;
    }

    public static nint CreateSwapChain(nint device, nint hwnd, int width, int height)
    {
        nint dxgi = Query(device, DxgiDevice);
        nint adapter = 0, factory = 0;
        try
        {
            Check(((delegate* unmanaged<nint, nint*, int>)Method(dxgi, 7))(dxgi, &adapter));
            Guid iid = new("50c83a1c-e072-4c48-87b0-3630fa36a6d0"); // IDXGIFactory2
            Check(((delegate* unmanaged<nint, Guid*, nint*, int>)Method(adapter, 6))(adapter, &iid, &factory));
            var desc = new SwapDesc
            {
                Width = (uint)width, Height = (uint)height, Format = FormatBgra8, Samples = 1,
                Usage = 0x20, Buffers = 2, Scaling = 0, Effect = 4 /* flip discard */, Alpha = 3 /* ignore */,
            };
            nint chain;
            Check(((delegate* unmanaged<nint, nint, nint, SwapDesc*, void*, nint, nint*, int>)Method(factory, 15))(factory, device, hwnd, &desc, null, 0, &chain));
            ((delegate* unmanaged<nint, nint, uint, int>)Method(factory, 8))(factory, hwnd, 1 | 2 | 4); // no Alt+Enter handling
            return chain;
        }
        finally { Release(ref factory); Release(ref adapter); Release(ref dxgi); }
    }

    public static nint BackBuffer(nint chain)
    {
        Guid iid = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c"); // ID3D11Texture2D
        nint texture;
        Check(((delegate* unmanaged<nint, uint, Guid*, nint*, int>)Method(chain, 9))(chain, 0, &iid, &texture));
        return texture;
    }

    /// <summary>Shows the finished frame, or skips it when the graphics card is busy, so the desktop never waits on us.</summary>
    public static int Present(nint chain) => ((delegate* unmanaged<nint, uint, uint, int>)Method(chain, 8))(chain, 0, 0x8);

    public static void UpdateSubresource(nint context, nint resource, void* data, uint rowPitch) =>
        ((delegate* unmanaged<nint, nint, uint, void*, void*, uint, uint, void>)Method(context, 48))(context, resource, 0, null, data, rowPitch, 0);

    public static void BindPipeline(nint context, nint vs, nint ps, nint constants, ReadOnlySpan<nint> images, ReadOnlySpan<nint> samplers)
    {
        ((delegate* unmanaged<nint, uint, void>)Method(context, 24))(context, 4); // triangle list
        ((delegate* unmanaged<nint, nint, void*, uint, void>)Method(context, 11))(context, vs, null, 0);
        ((delegate* unmanaged<nint, nint, void*, uint, void>)Method(context, 9))(context, ps, null, 0);
        ((delegate* unmanaged<nint, uint, uint, nint*, void>)Method(context, 7))(context, 0, 1, &constants);
        ((delegate* unmanaged<nint, uint, uint, nint*, void>)Method(context, 16))(context, 0, 1, &constants);
        fixed (nint* p = images) ((delegate* unmanaged<nint, uint, uint, nint*, void>)Method(context, 8))(context, 0, (uint)images.Length, p);
        fixed (nint* p = samplers) ((delegate* unmanaged<nint, uint, uint, nint*, void>)Method(context, 10))(context, 0, (uint)samplers.Length, p);
    }

    /// <summary>Must come before the images are bound: Direct3D refuses to read an image that is still being drawn to.</summary>
    public static void SetTarget(nint context, nint target, int width, int height)
    {
        float* viewport = stackalloc float[6] { 0, 0, width, height, 0, 1 };
        ((delegate* unmanaged<nint, uint, float*, void>)Method(context, 44))(context, 1, viewport);
        ((delegate* unmanaged<nint, uint, nint*, nint, void>)Method(context, 33))(context, 1, &target, 0);
    }

    public static void DrawFullScreen(nint context) => ((delegate* unmanaged<nint, uint, uint, void>)Method(context, 13))(context, 3, 0);

    public static void CopyResource(nint context, nint to, nint from) =>
        ((delegate* unmanaged<nint, nint, nint, void>)Method(context, 47))(context, to, from);

    public static Mapped MapForReading(nint context, nint resource)
    {
        Mapped mapped;
        Check(((delegate* unmanaged<nint, nint, uint, uint, uint, Mapped*, int>)Method(context, 14))(context, resource, 0, 1, 0, &mapped));
        return mapped;
    }

    public static void Unmap(nint context, nint resource) =>
        ((delegate* unmanaged<nint, nint, uint, void>)Method(context, 15))(context, resource, 0);

    /// <summary>Drops every binding and finishes pending releases, so an old swap chain really lets go of its window.</summary>
    public static void ClearAndFlush(nint context)
    {
        ((delegate* unmanaged<nint, void>)Method(context, 110))(context);
        ((delegate* unmanaged<nint, void>)Method(context, 111))(context);
    }
}
