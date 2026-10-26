#include "../MandelCore/mandel.h"
#include<iostream>
#include<fstream>
int main() {
	int width = 800;
	int height = 600;
	int max_iter = 1000;
	int* buffer = new int[height * width];
	std::ofstream file("C:\\Users\\mathe\\Desktop\\mandel.pgm");
	if (!file.is_open()) {
		std::cerr << "Error opening file!" << std::endl;
		return 1;
	}

	RenderMandelbrotCpp(buffer, width, height, -2.0, 1.0, -1.2, max_iter);

	file << "P2\n";
	file << width << ' ' << height << '\n';
	file << 255 << '\n';
	for (int j = 0; j < height; j++) {
		for (int i = 0; i < width; i++) {
			int n = buffer[j * width + i];
			file << (n == max_iter ? 0 : 255) << ' ';
		}
		file << '\n';
	}
	delete[] buffer;
	return 0;
}