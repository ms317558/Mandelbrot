using System.Runtime.InteropServices;

namespace MandelApp
{
    /// <summary>
    /// C# declarations of the functions exported by MandelCore.dll.
    /// Must match mandel.h exactly: same names, same parameter order, same types.
    /// </summary>
    internal static class NativeMethods
    {
        private const string Dll = "MandelCore.dll";

        // int* buffer -> int[] (P/Invoke pins the array and passes a pointer for the duration of the call)
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void RenderMandelbrotCpp(
            int[] buffer, int width, int height,
            double xMin, double xMax, double yMin, int maxIter);

        // Same signature, implemented in mandel.asm (exported via mandel.def).
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void RenderMandelbrotAsm(
            int[] buffer, int width, int height,
            double xMin, double xMax, double yMin, int maxIter);

        // Vector versions (mandel_avx2.asm / mandel_avx512.asm). Call only when the CPU supports
        // AVX2 / AVX-512F (System.Runtime.Intrinsics.X86.Avx2 / Avx512F .IsSupported).
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void RenderMandelbrotAvx2(
            int[] buffer, int width, int height,
            double xMin, double xMax, double yMin, int maxIter);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void RenderMandelbrotAvx512(
            int[] buffer, int width, int height,
            double xMin, double xMax, double yMin, int maxIter);
    }
}
