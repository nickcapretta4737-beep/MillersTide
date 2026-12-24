using System;
using System.IO;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace ComputeShaders;

// Owned by the effects thread, separate from the v1 compatibility worker.
// Cache the native buffers by size so alternating passes do not cause reallocations.
internal sealed partial class ComputeDevice
{
    private readonly IntPtr[] programs = new IntPtr[7];
    private readonly Dictionary<int, Buffers> targets = new();
    private readonly float[] parameters = new float[4 + 64 * 4];
    private IntPtr uniform, disjoint, start, end;
    private UpdateParameters setParameters;
    private CSSetShader bindKernel;
    private CSSetUnorderedAccessViews bindView;
    private MarkQuery beginQuery, endQuery;
    private GetTimestamp timestamp;
    private GetPeriod period;
    private struct Buffers { internal IntPtr Output, Readback, View; }
    [StructLayout(LayoutKind.Sequential)]
    private struct QueryDesc { internal uint Kind, Misc; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Period { internal ulong Frequency; internal int Invalid, Padding; }

    private delegate void UpdateParameters(IntPtr self, IntPtr dst, uint index, IntPtr box,
        [In] float[] src, uint row, uint depth);
    private delegate int CreateQuery(IntPtr self, ref QueryDesc desc, out IntPtr query);
    private delegate void MarkQuery(IntPtr self, IntPtr query);
    private delegate int GetTimestamp(IntPtr self, IntPtr query, out ulong data, uint size, uint flags);
    private delegate int GetPeriod(IntPtr self, IntPtr query, out Period data, uint size, uint flags);

    private void Prepare()
    {
        Create(new BufferDesc { Bytes = 1040, Bind = 4 }, out uniform);
        Method<CSSetConstantBuffers>(context,71)(context,0,1,ref uniform);
        setParameters = Method<UpdateParameters>(context,48);
        bindKernel = Method<CSSetShader>(context,69);
        bindView = Method<CSSetUnorderedAccessViews>(context,68);
        var query = Method<CreateQuery>(device,24);
        var desc = new QueryDesc { Kind = 2 };
        if (query(device,ref desc,out start) < 0 || query(device,ref desc,out end) < 0) return;
        desc.Kind = 3;
        if (query(device,ref desc,out disjoint) < 0) return;
        beginQuery = Method<MarkQuery>(context,27);
        endQuery = Method<MarkQuery>(context,28);
        timestamp = Method<GetTimestamp>(context,29);
        period = Method<GetPeriod>(context,29);
    }

    private void SelectProgram(int index)
    {
        if (programs[index] == IntPtr.Zero)
        {
            string name = index switch { 1 => "Water.cso", 2 => "Sky.cso", 3 => "Particles.cso", 4 => "Orbit.cso",
                5 => "WorldColor.cso",
                6 => "Visibility.cso",
                _ => throw new ArgumentOutOfRangeException(nameof(index)) };
            using var resource = typeof(ComputeDevice).Assembly.GetManifestResourceStream(name);
            using var stream = new MemoryStream();
            resource.CopyTo(stream);
            byte[] code = stream.ToArray();
            Check(Method<CreateComputeShader>(device,18)(device,code,(UIntPtr)code.Length,
                IntPtr.Zero,out programs[index]), "Load " + name);
        }
        bindKernel(context,programs[index],IntPtr.Zero,0);
    }

    private Buffers SelectBuffers(int bytes)
    {
        if (!targets.TryGetValue(bytes,out var target))
        {
            Resize(bytes);
            target = new Buffers { Output = output, View = view, Readback = readback };
            output = view = readback = IntPtr.Zero;
            byteCount = 0;
            targets.Add(bytes,target);
        }
        else bindView(context,0,1,ref target.View,IntPtr.Zero);
        return target;
    }

    internal double Run(int pass, int quality, int width, int height, Vector4[] args, byte[] pixels)
    {
        if (width < 1 || height < 1 || width > 2048 || height > 2048 ||
            pixels.Length != width * height * 4 || args.Length > 64 || quality < 1 || quality > 3)
            throw new ArgumentException("Invalid effect dimensions or constants.");
        if (uniform == IntPtr.Zero) Prepare();
        SelectProgram(pass / 10);
        var target = SelectBuffers(pixels.Length);
        parameters[0] = BitConverter.Int32BitsToSingle(width);
        parameters[1] = BitConverter.Int32BitsToSingle(height);
        parameters[2] = BitConverter.Int32BitsToSingle(pass);
        parameters[3] = BitConverter.Int32BitsToSingle(quality);
        for (int i = 0, j = 4; i < args.Length; ++i)
        {
            parameters[j++] = args[i].x; parameters[j++] = args[i].y;
            parameters[j++] = args[i].z; parameters[j++] = args[i].w;
        }
        if (args.Length < 64) Array.Clear(parameters, 4 + args.Length * 4, (64 - args.Length) * 4);
        setParameters(context,uniform,0,IntPtr.Zero,parameters,0,0);
        if (beginQuery != null)
        {
            beginQuery(context,disjoint);
            endQuery(context,start);
        }
        // Particle records occupy four words each. Launch only enough rows
        // to cover those records, including any partially filled final row.
        uint rows = (uint)(pass == 30 || pass == 31 ? (height+3)/4 : height);
        dispatch(context,(uint)(width+7)/8,(rows+7)/8,1);
        if (beginQuery != null)
        {
            endQuery(context,end);
            endQuery(context,disjoint);
        }
        // Only the packed final output crosses the device boundary. A slow
        // readback can stall this thread alone. The client keeps its last frame.
        copy(context,target.Readback,target.Output);
        Check(map(context,target.Readback,0,1,0,out Mapped data),"Effect readback");
        try
        {
            if (data.Pointer == IntPtr.Zero || data.RowPitch < pixels.Length)
                throw new InvalidDataException("Incomplete effect buffer.");
            Marshal.Copy(data.Pointer,pixels,0,pixels.Length);
        }
        finally { unmap(context,target.Readback,0); }
        // Do not flush or wait for instrumentation. Drop invalid/disjoint samples.
        if (beginQuery == null || period(context,disjoint,out var clock,16,1) != 0 ||
            clock.Invalid != 0 || clock.Frequency == 0 ||
            timestamp(context,start,out ulong from,8,1) != 0 || timestamp(context,end,out ulong to,8,1) != 0 ||
            to < from) return -1;
        return (to - from) * 1000.0 / clock.Frequency;
    }

    private void ReleaseKernels()
    {
        Release(ref start); Release(ref end); Release(ref disjoint);
        Release(ref uniform);
        for (int i=0; i<programs.Length; i++) Release(ref programs[i]);
        foreach (var item in targets.Values)
        {
            var b = item;
            Release(ref b.View); Release(ref b.Readback); Release(ref b.Output);
        }
        targets.Clear();
    }
}
