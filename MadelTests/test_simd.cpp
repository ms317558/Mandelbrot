#include "pch.h"
#include "../MandelCore/mandel.h"
#include <windows.h>
#include <vector>

// The vector renderers must match the C++ oracle bit for bit (the oracle itself is covered
// by test.cpp), so every test here is "render with both and compare the whole buffer".
// A renderer whose instruction set this CPU lacks gets NO tests at all (gtest 1.8.1 has no
// GTEST_SKIP) - a line on stdout says so, and it is not counted as passed.
using RenderFn = void (*)(int*, int, int, double, double, double, int);

struct Simd {
    const char* name;
    RenderFn render;
    DWORD cpuFeature;       // PF_* for IsProcessorFeaturePresent
};

static void PrintTo(const Simd& s, std::ostream* os) { *os << s.name; }

class MandelSimdTest : public ::testing::TestWithParam<Simd> {
protected:
    static constexpr int MAX_ITER = 1000;

    // Also checks that nothing is written past the end of the buffer.
    void ExpectSameAsCpp(int w, int h, double xMin, double xMax, double yMin, int maxIter) {
        const int guard = 32, SENTINEL = 0x5EED;
        std::vector<int> cpp(w * h + guard, SENTINEL), simd(w * h + guard, SENTINEL);
        RenderMandelbrotCpp(cpp.data(), w, h, xMin, xMax, yMin, maxIter);
        GetParam().render(simd.data(), w, h, xMin, xMax, yMin, maxIter);
        EXPECT_EQ(cpp, simd) << "w=" << w << " h=" << h << " maxIter=" << maxIter;
    }
};

// Widths below, equal to and just above the lane count (4 / 8): partial last chunks.
TEST_P(MandelSimdTest, MatchesCpp_EveryWidthFrom2To20) {
    for (int w = 2; w <= 20; w++)
        ExpectSameAsCpp(w, 3, -2.0, 1.0, -1.0, MAX_ITER);
}

TEST_P(MandelSimdTest, MatchesCpp_DefaultView800x600) { ExpectSameAsCpp(800, 600, -2.0, 1.0, -1.2, MAX_ITER); }

TEST_P(MandelSimdTest, MatchesCpp_Zoom_OddSize)       { ExpectSameAsCpp(321, 203, -0.7453, -0.7433, 0.1127, MAX_ITER); }

// |c| > 2: lanes escape at once and keep computing huge values / inf / NaN next to live lanes.
TEST_P(MandelSimdTest, MatchesCpp_FarOutsideTheSet)   { ExpectSameAsCpp(101, 77, -40.0, 40.0, -30.0, MAX_ITER); }

TEST_P(MandelSimdTest, MatchesCpp_MaxIterOneAndZero) {
    ExpectSameAsCpp(13, 5, -2.0, 1.0, -1.0, 1);
    ExpectSameAsCpp(13, 5, -2.0, 1.0, -1.0, 0);
}

static std::vector<Simd> SupportedRenderers() {
    std::vector<Simd> supported;        // gtest asks once per TEST_P, hence the repeated stdout line
    for (const Simd& s : { Simd{ "AVX2",     RenderMandelbrotAvx2,   PF_AVX2_INSTRUCTIONS_AVAILABLE },
                           Simd{ "AVX-512F", RenderMandelbrotAvx512, PF_AVX512F_INSTRUCTIONS_AVAILABLE } }) {
        if (IsProcessorFeaturePresent(s.cpuFeature))
            supported.push_back(s);
        else
            printf("[ NOT RUN  ] MandelSimdTest for %s: this CPU does not support it\n", s.name);
    }
    return supported;
}

INSTANTIATE_TEST_CASE_P(Simd, MandelSimdTest, ::testing::ValuesIn(SupportedRenderers()));
