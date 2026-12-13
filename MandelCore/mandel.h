#pragma once
#ifdef MANDELCORE_EXPORTS
#define MANDELCORE_API __declspec(dllexport)
#else
#define MANDELCORE_API __declspec(dllimport)
#endif
extern "C" {
	MANDELCORE_API void RenderMandelbrotCpp(int* buffer, int width, int height, double xMin, double xMax, double yMin, int maxIter);
	// Implemented in mandel.asm (x64, scalar SSE2), exported via mandel.def. Same contract as the C++ version.
	MANDELCORE_API void RenderMandelbrotAsm(int* buffer, int width, int height, double xMin, double xMax, double yMin, int maxIter);
	// Vector versions (mandel_avx2.asm: 4 pixels at a time, mandel_avx512.asm: 8). Same contract and same output,
	// but the caller must first check that the CPU supports AVX2 / AVX-512F - otherwise the process dies.
	MANDELCORE_API void RenderMandelbrotAvx2(int* buffer, int width, int height, double xMin, double xMax, double yMin, int maxIter);
	MANDELCORE_API void RenderMandelbrotAvx512(int* buffer, int width, int height, double xMin, double xMax, double yMin, int maxIter);
}