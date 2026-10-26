#pragma once
#ifdef MANDELCORE_EXPORTS
#define MANDELCORE_API __declspec(dllexport)
#else
#define MANDELCORE_API __declspec(dllimport)
#endif
extern "C" {
	MANDELCORE_API void RenderMandelbrotCpp(int* buffer, int width, int height, double xMin, double xMax, double yMin, int maxIter);
}