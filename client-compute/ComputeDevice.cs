using System;
using System.IO;
using System.Runtime.InteropServices;

namespace ComputeShaders;

// A private D3D11 device. No swap chain, Unity device pointers or rendering hooks.
internal sealed partial class ComputeDevice : IDisposable
{
    private IntPtr device, context, shader, constants, output, readback, view;
    private int byteCount;
    private UpdateSubresource update;
    private Dispatch dispatch;
    private CopyResource copy;
    private Map map;
    private Unmap unmap;

    internal void Open(int driver)
    {
        const uint featureLevel11 = 0xb000;
        uint level = featureLevel11;
        Check(D3D11CreateDevice(IntPtr.Zero, driver, IntPtr.Zero, 0, ref level, 1, 7,
            out device, out uint actualLevel, out context), "CreateDevice");
        if (actualLevel != featureLevel11 || device == IntPtr.Zero || context == IntPtr.Zero)
            throw new NotSupportedException("D3D feature level 11.0 is unavailable.");

        byte[] code;
        using (var resource = typeof(ComputeDevice).Assembly.GetManifestResourceStream("OrbitalLighting.cso"))
        using (var stream = new MemoryStream())
        {
            resource.CopyTo(stream);
            code = stream.ToArray();
        }
        Check(Method<CreateComputeShader>(device, 18)(device, code, (UIntPtr)code.Length,
            IntPtr.Zero, out shader), "CreateComputeShader");
        const uint bindConstantBuffer = 4;
        Create(new BufferDesc { Bytes = 48, Bind = bindConstantBuffer }, out constants);
        Method<CSSetShader>(context, 69)(context, shader, IntPtr.Zero, 0);
        Method<CSSetConstantBuffers>(context, 71)(context, 0, 1, ref constants);
        update = Method<UpdateSubresource>(context, 48);
        dispatch = Method<Dispatch>(context, 41);
        copy = Method<CopyResource>(context, 47);
        map = Method<Map>(context, 14);
        unmap = Method<Unmap>(context, 15);
    }

    private void Create(BufferDesc desc, out IntPtr buffer) =>
        Check(Method<CreateBuffer>(device, 3)(device, ref desc, IntPtr.Zero, out buffer), "CreateBuffer");

    private void Resize(int bytes)
    {
        if (byteCount == bytes)
            return;
        const uint bindUav = 0x80, structured = 0x40, staging = 3, read = 0x20000;
        Release(ref view);
        Release(ref output);
        Release(ref readback);
        Create(new BufferDesc { Bytes = (uint)bytes, Bind = bindUav, Misc = structured, Stride = 4 }, out output);
        Create(new BufferDesc { Bytes = (uint)bytes, Usage = staging, CpuAccess = read }, out readback);
        var desc = new UavDesc { Dimension = 1, Count = (uint)bytes / 4 };
        Check(Method<CreateUnorderedAccessView>(device, 8)(device, output, ref desc, out view), "CreateUAV");
        Method<CSSetUnorderedAccessViews>(context, 68)(context, 0, 1, ref view, IntPtr.Zero);
        byteCount = bytes;
    }

    internal void Render(Lighting frame, byte[] pixels)
    {
        if (checked(frame.Width * frame.Height * 4) != pixels.Length)
            throw new ArgumentException("Incorrect lighting buffer size.");
        Resize(pixels.Length);
        update(context, constants, 0, IntPtr.Zero, ref frame, 0, 0);
        dispatch(context, (uint)(frame.Width + 7) / 8, (uint)(frame.Height + 7) / 8, 1);
        copy(context, readback, output);
        const uint mapRead = 1;
        Check(map(context, readback, 0, mapRead, 0, out Mapped data), "Map");
        try
        {
            // This is a buffer, so the whole map is one contiguous row.
            if (data.Pointer == IntPtr.Zero || data.RowPitch < byteCount)
                throw new InvalidDataException("Invalid lighting readback buffer.");
            Marshal.Copy(data.Pointer, pixels, 0, byteCount);
        }
        finally
        {
            unmap(context, readback, 0);
        }
    }

    public void Dispose()
    {
        if (context != IntPtr.Zero)
            Method<ClearState>(context, 110)(context);
        ReleaseKernels();
        Release(ref view);
        Release(ref output);
        Release(ref readback);
        Release(ref constants);
        Release(ref shader);
        Release(ref context);
        Release(ref device);
    }

    private static void Release(ref IntPtr value)
    {
        if (value != IntPtr.Zero)
            Method<ReleaseObject>(value, 2)(value);
        value = IntPtr.Zero;
    }

    private static void Check(int hr, string operation)
    {
        if (hr < 0)
            throw new ExternalException($"D3D11 {operation} failed (0x{hr:X8}).", hr);
    }

    // Slots are zero-based from IUnknown, using the SDK's original
    // ID3D11Device and ID3D11DeviceContext interfaces and Windows calling convention.
    private static T Method<T>(IntPtr instance, int slot) where T : Delegate
    {
        if (instance == IntPtr.Zero)
            throw new InvalidOperationException("Missing D3D11 object.");
        IntPtr table = Marshal.ReadIntPtr(instance);
        if (table == IntPtr.Zero)
            throw new InvalidOperationException("Missing D3D11 interface.");
        return Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(table, slot * IntPtr.Size));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BufferDesc { internal uint Bytes, Usage, Bind, CpuAccess, Misc, Stride; }
    [StructLayout(LayoutKind.Sequential)]
    private struct UavDesc { internal uint Format, Dimension, First, Count, Flags; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Mapped { internal IntPtr Pointer; internal uint RowPitch, DepthPitch; }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("d3d11.dll", ExactSpelling = true)]
    private static extern int D3D11CreateDevice(IntPtr adapter, int driver, IntPtr software, uint flags,
        ref uint levels, uint count, uint sdk, out IntPtr device, out uint selected, out IntPtr context);

    private delegate uint ReleaseObject(IntPtr self);
    private delegate int CreateBuffer(IntPtr self, ref BufferDesc desc, IntPtr data, out IntPtr buffer);
    private delegate int CreateUnorderedAccessView(IntPtr self, IntPtr resource, ref UavDesc desc, out IntPtr uav);
    private delegate int CreateComputeShader(IntPtr self, [In] byte[] code, UIntPtr size, IntPtr linkage, out IntPtr result);
    private delegate void CSSetShader(IntPtr self, IntPtr shader, IntPtr classes, uint count);
    private delegate void CSSetConstantBuffers(IntPtr self, uint slot, uint count, ref IntPtr buffer);
    private delegate void CSSetUnorderedAccessViews(IntPtr self, uint slot, uint count, ref IntPtr uav, IntPtr counts);
    private delegate void UpdateSubresource(IntPtr self, IntPtr dst, uint index, IntPtr box, ref Lighting src, uint row, uint depth);
    private delegate void Dispatch(IntPtr self, uint x, uint y, uint z);
    private delegate void CopyResource(IntPtr self, IntPtr dst, IntPtr src);
    private delegate int Map(IntPtr self, IntPtr resource, uint index, uint type, uint flags, out Mapped data);
    private delegate void Unmap(IntPtr self, IntPtr resource, uint index);
    private delegate void ClearState(IntPtr self);
}
