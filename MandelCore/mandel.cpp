#include "mandel.h"

// ============================================================================
// IterateOnePixel
// ----------------------------------------------------------------------------
// Escape-time test for ONE point c = cRe + cIm*i.
//
// Iterates z(n+1) = z(n)^2 + c starting from z(0) = 0, with z = x + y*i:
//     (x + yi)^2 = x^2 - y^2 + 2xy*i
//     new x = x^2 - y^2 + cRe        (real part)
//     new y = 2*x*y     + cIm        (imaginary part)
//
// Escape rule: once |z| > 2 the orbit goes to infinity. We compare
// x^2 + y^2 against 4 instead of |z| against 2, which avoids the square root.
// We use <= 4 (not < 4): c = -2 sits at |z| = 2 forever and IS in the set.
//
// Convention: CHECK first, THEN update. So:
//     returns n        -> escaped after n updates (e.g. c = 1 returns 3)
//     returns maxIter  -> never escaped -> treated as "inside the set"
// The asm version must follow exactly the same convention.
//
// static = private helper, only visible in this file (not exported).
// ============================================================================
static int IterateOnePixel(double cRe, double cIm, int maxIter) {

	double x = 0, y = 0;    // z(0) = 0
	int n=0;                // number of updates done so far
	while ((x * x) + (y * y) <= 4 && n < maxIter) {
		// xTemp holds the NEW x, because the y formula below still needs the OLD x.
		double xTemp = (x * x) - (y * y) + cRe;
		y = (2 * x * y) + cIm;
		x = xTemp;
		n++;
	}
	return n;
}

// ============================================================================
// RenderMandelbrotCpp   (exported from MandelCore.dll, declared in mandel.h)
// ----------------------------------------------------------------------------
// The C++ reference implementation ("oracle"). Fills `buffer` with the
// iteration count of every pixel; C# turns those counts into colours.
//
// buffer   : width*height ints, allocated and owned by the caller (C#).
//            Stored row by row, starting top-left: pixel (i, j) -> buffer[j*width + i]
// width,
// height   : image size in pixels, caller guarantees both >= 2
// xMin,xMax: left / right edge of the view on the real axis
// yMin     : bottom edge on the imaginary axis (yMax is derived, see below)
// maxIter  : iteration limit per pixel
//
// Pixel mapping:
//   - step = size of one pixel in the complex plane; divide by (width - 1)
//     so the first pixel sits exactly on xMin and the last exactly on xMax.
//   - The same step is used for x and y -> square pixels, no stretching.
//     That's why yMax is computed here instead of being passed in.
//   - Row 0 is the TOP of the image -> it is yMax, and going down a row
//     SUBTRACTS step (screen y grows downwards, imaginary axis grows upwards).
//   - Coordinates use i*step (multiply), not "add step each pixel"
//     (accumulate), so rounding errors don't build up along a row.
//     The asm version must compute them the same way to match bit for bit.
// ============================================================================
void RenderMandelbrotCpp(int* buffer, int width, int height, double xMin, double xMax, double yMin, int maxIter) {

	double step = (xMax - xMin) / (width - 1);       // one pixel = this much in the complex plane
	double yMax = (step * (height - 1)) + yMin;      // top edge, derived so pixels stay square

	for (int j = 0; j < height; j++) {               // rows, top -> bottom
		double cIm = yMax - j * step;                // same for the whole row: compute once per row
		for (int i = 0; i < width; i++) {            // columns, left -> right
			double cRe = xMin + i * step;
			int n = IterateOnePixel(cRe, cIm, maxIter);
			buffer[j * width + i] = n;               // 2D (i, j) -> 1D index, row by row
		}
	}
}
