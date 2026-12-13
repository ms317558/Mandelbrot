#include "pch.h"
#include "../MandelCore/mandel.h"
#include <windows.h>
#include <vector>

// The AVX2 renderer must match the C++ oracle bit for bit (the oracle itself is covered
// by test.cpp), so every test here is "render with both and compare the whole buffer".
// On a CPU without AVX2 these tests are not created at all (gtest 1.8.1 has no GTEST_SKIP):
// a line on stdout says so, and they are not counted as passed.
using RenderFn = void (*)(int*, int, int, double, double, double, int);

class MandelAvx2Test : public ::testing::TestWithParam<RenderFn> {
protected:
    static constexpr int MAX_ITER = 1000;

    // Also checks that nothing is written past the end of the buffer.
    void ExpectSameAsCpp(int w, int h, double xMin, double xMax, double yMin, int maxIter) {
        const int guard = 32, SENTINEL = 0x5EED;
        std::vector<int> cpp(w * h + guard, SENTINEL), simd(w * h + guard, SENTINEL);
        RenderMandelbrotCpp(cpp.data(), w, h, xMin, xMax, yMin, maxIter);
        GetParam()(simd.data(), w, h, xMin, xMax, yMin, maxIter);
        EXPECT_EQ(cpp, simd) << "w=" << w << " h=" << h << " maxIter=" << maxIter;
    }
};

// Widths below, equal to and just above the lane count (4): partial last chunks.
TEST_P(MandelAvx2Test, MatchesCpp_EveryWidthFrom2To20) {
    for (int w = 2; w <= 20; w++)
        ExpectSameAsCpp(w, 3, -2.0, 1.0, -1.0, MAX_ITER);
}

TEST_P(MandelAvx2Test, MatchesCpp_DefaultView800x600) { ExpectSameAsCpp(800, 600, -2.0, 1.0, -1.2, MAX_ITER); }

TEST_P(MandelAvx2Test, MatchesCpp_Zoom_OddSize)       { ExpectSameAsCpp(321, 203, -0.7453, -0.7433, 0.1127, MAX_ITER); }

// |c| > 2: lanes escape at once and keep computing huge values / inf / NaN next to live lanes.
TEST_P(MandelAvx2Test, MatchesCpp_FarOutsideTheSet)   { ExpectSameAsCpp(101, 77, -40.0, 40.0, -30.0, MAX_ITER); }

TEST_P(MandelAvx2Test, MatchesCpp_MaxIterOneAndZero) {
    ExpectSameAsCpp(13, 5, -2.0, 1.0, -1.0, 1);
    ExpectSameAsCpp(13, 5, -2.0, 1.0, -1.0, 0);
}

static std::vector<RenderFn> Avx2IfSupported() {
    if (IsProcessorFeaturePresent(PF_AVX2_INSTRUCTIONS_AVAILABLE))
        return { RenderMandelbrotAvx2 };
    printf("[ NOT RUN  ] MandelAvx2Test: this CPU does not support AVX2\n");
    return {};
}

INSTANTIATE_TEST_CASE_P(Avx2, MandelAvx2Test, ::testing::ValuesIn(Avx2IfSupported()));
