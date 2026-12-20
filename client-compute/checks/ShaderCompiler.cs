using System.Runtime.InteropServices;

// Build time only. The client DLL contains compiled bytecode and needs no HLSL compiler.
internal static class ShaderCompiler
{
    internal static void Compile(string input, string output)
    {
        byte[] source = File.ReadAllBytes(input);
        const uint strict = 1 << 11, optimize = 1 << 15, warningsAsErrors = 1 << 18;
        int status = D3DCompile(source, (UIntPtr)source.Length, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
            "Shade", "cs_5_0", strict | optimize | warningsAsErrors, 0, out IntPtr code, out IntPtr errors);
        try
        {
            if (status < 0)
            {
                string message = errors == IntPtr.Zero ? $"D3DCompile failed (0x{status:X8})."
                    : Marshal.PtrToStringAnsi(Pointer(errors));
                throw new InvalidDataException(message);
            }
            int length = checked((int)Method<GetSize>(code, 4)(code));
            byte[] data = new byte[length];
            Marshal.Copy(Pointer(code), data, 0, length);
            File.WriteAllBytes(output, data);
            Console.WriteLine($"Compiled {data.Length} bytes of cs_5_0 code.");
        }
        finally
        {
            if (code != IntPtr.Zero)
                Marshal.Release(code);
            if (errors != IntPtr.Zero)
                Marshal.Release(errors);
        }
    }

    private delegate IntPtr GetPointer(IntPtr blob);
    private delegate UIntPtr GetSize(IntPtr blob);
    private static IntPtr Pointer(IntPtr blob) => Method<GetPointer>(blob, 3)(blob);
    private static T Method<T>(IntPtr blob, int slot) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(blob), slot * IntPtr.Size));

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("d3dcompiler_47.dll", ExactSpelling = true, CharSet = CharSet.Ansi)]
    private static extern int D3DCompile([In] byte[] data, UIntPtr length, IntPtr name, IntPtr macros, IntPtr include,
        string entry, string profile, uint flags, uint effectFlags, out IntPtr code, out IntPtr errors);
}
