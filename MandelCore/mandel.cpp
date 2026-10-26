#include "mandel.h"

static int IterateOnePixel(double cRe, double cIm, int maxIter) {

	double x = 0, y = 0;
	int n=0;
	while ((x * x) + (y * y) <= 4 && n < maxIter) {
		double xTemp = (x * x) - (y * y) + cRe;
		y = (2 * x * y) + cIm;
		x = xTemp;
		n++;
	}
	return n;
}

void RenderMandelbrotCpp(int* buffer, int width, int height, double xMin, double xMax, double yMin, int maxIter) {

	double step = (xMax - xMin) / (width - 1);
	double yMax = (step * (height - 1)) + yMin;

	for (int j = 0; j < height; j++) {
		double cIm = yMax - j * step;
		for (int i = 0; i < width; i++) {
			double cRe = xMin + i * step;
			int n = IterateOnePixel(cRe, cIm, maxIter);
			buffer[j * width + i] = n;
		}
	}
}


