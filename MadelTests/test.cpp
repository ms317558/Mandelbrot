#include "pch.h"
#include "../MandelCore/mandel.h"
#include <vector>

namespace {
    const int MAX_ITER = 1000;

    // In a 2x2 image the bottom-left pixel (row 1, col 0) sits exactly at (xMin, yMin).
    int PixelAt(double cRe, double cIm, int maxIter = MAX_ITER) {
        int buf[4];
        RenderMandelbrotCpp(buf, 2, 2, cRe, cRe + 0.01, cIm, maxIter);
        return buf[1 * 2 + 0];
    }
}

// ---------- 1. Known points ----------
TEST(KnownPoints, Origin_IsInside)          { EXPECT_EQ(MAX_ITER, PixelAt(0.0, 0.0)); }
TEST(KnownPoints, MinusOne_IsInside)        { EXPECT_EQ(MAX_ITER, PixelAt(-1.0, 0.0)); }
TEST(KnownPoints, PlusI_IsInside)           { EXPECT_EQ(MAX_ITER, PixelAt(0.0, 1.0)); }
TEST(KnownPoints, MinusI_IsInside)          { EXPECT_EQ(MAX_ITER, PixelAt(0.0, -1.0)); }
TEST(KnownPoints, QuarterCusp_IsInside)     { EXPECT_EQ(MAX_ITER, PixelAt(0.25, 0.0)); }
TEST(KnownPoints, One_EscapesAt3)           { EXPECT_EQ(3, PixelAt(1.0, 0.0)); }
TEST(KnownPoints, JustRightOfCusp_Escapes30){ EXPECT_EQ(30, PixelAt(0.26, 0.0)); }
TEST(KnownPoints, SeahorseValley_Escapes33) { EXPECT_EQ(33, PixelAt(-0.75, 0.1)); }

// ---------- 2. Escape boundary (<= 4 vs < 4) ----------
TEST(EscapeBoundary, MinusTwo_StaysInside)  { EXPECT_EQ(MAX_ITER, PixelAt(-2.0, 0.0)); } // |z|^2 == 4 forever
TEST(EscapeBoundary, Two_EscapesAt2)        { EXPECT_EQ(2, PixelAt(2.0, 0.0)); }
TEST(EscapeBoundary, JustLeftOfMinusTwo)    { EXPECT_EQ(1, PixelAt(-2.1, 0.0)); }
TEST(EscapeBoundary, FarAway_EscapesAt1)    { EXPECT_EQ(1, PixelAt(10.0, 0.0)); }

// ---------- 3. Edge cases ----------
TEST(EdgeCases, MaxIterOne_EveryPixelIsOne) {
    std::vector<int> buf(10 * 10);
    RenderMandelbrotCpp(buf.data(), 10, 10, -2.0, 1.0, -1.5, 1);
    for (int v : buf) EXPECT_EQ(1, v);
}

TEST(EdgeCases, Smallest2x2_ExactValues) {
    int buf[4];
    RenderMandelbrotCpp(buf, 2, 2, -1.0, 1.0, -1.0, MAX_ITER);   // c = -1+i, 1+i, -1-i, 1-i
    EXPECT_EQ(3, buf[0]);
    EXPECT_EQ(2, buf[1]);
    EXPECT_EQ(3, buf[2]);
    EXPECT_EQ(2, buf[3]);
}

// ---------- 4. Mapping / orientation ----------
TEST(Mapping, RowZeroIsTop) {
    int buf[4];
    RenderMandelbrotCpp(buf, 2, 2, -1.0, 1.0, 0.0, MAX_ITER);    // step 2 -> yMax = 2
    EXPECT_EQ(1,        buf[0]);  // top-left     c = -1 + 2i
    EXPECT_EQ(1,        buf[1]);  // top-right    c =  1 + 2i
    EXPECT_EQ(MAX_ITER, buf[2]);  // bottom-left  c = -1
    EXPECT_EQ(3,        buf[3]);  // bottom-right c =  1
}

TEST(Mapping, SymmetricAboutRealAxis) {
    const int w = 5, h = 5;                                       // step 1, exact in double
    std::vector<int> buf(w * h);
    RenderMandelbrotCpp(buf.data(), w, h, -2.0, 2.0, -2.0, MAX_ITER);
    for (int j = 0; j < h; j++)
        for (int i = 0; i < w; i++)
            EXPECT_EQ(buf[j * w + i], buf[(h - 1 - j) * w + i]) << "i=" << i << " j=" << j;
}

// ---------- 5. Buffer safety ----------
TEST(Buffer, EveryPixelIsWritten) {
    const int w = 7, h = 5;
    std::vector<int> buf(w * h, -1);
    RenderMandelbrotCpp(buf.data(), w, h, -2.0, 1.0, -1.0, MAX_ITER);
    for (int v : buf) EXPECT_NE(-1, v);
}

TEST(Buffer, NoWriteOutsideBuffer) {
    const int w = 7, h = 5, guard = 16, SENTINEL = 0x5EED;
    std::vector<int> buf(w * h + guard, SENTINEL);
    RenderMandelbrotCpp(buf.data(), w, h, -2.0, 1.0, -1.0, MAX_ITER);
    for (int k = w * h; k < w * h + guard; k++) EXPECT_EQ(SENTINEL, buf[k]);
}

TEST(Buffer, ValuesInRange) {
    const int w = 80, h = 60;
    std::vector<int> buf(w * h);
    RenderMandelbrotCpp(buf.data(), w, h, -2.0, 1.0, -1.2, MAX_ITER);
    for (int v : buf) { EXPECT_GE(v, 1); EXPECT_LE(v, MAX_ITER); }
}

// ---------- 6. Regions ----------
TEST(Regions, NearOrigin_AllInside) {                             // inside the main cardioid
    std::vector<int> buf(20 * 20);
    RenderMandelbrotCpp(buf.data(), 20, 20, -0.1, 0.1, -0.1, MAX_ITER);
    for (int v : buf) EXPECT_EQ(MAX_ITER, v);
}

TEST(Regions, RightOfSet_AllOutside) {
    std::vector<int> buf(20 * 20);
    RenderMandelbrotCpp(buf.data(), 20, 20, 1.0, 2.0, -0.5, MAX_ITER);
    for (int v : buf) EXPECT_LT(v, MAX_ITER);
}

// ---------- 7. Determinism + regression ----------
TEST(Regression, SameInputSameOutput) {
    std::vector<int> a(100 * 75), b(100 * 75);
    RenderMandelbrotCpp(a.data(), 100, 75, -2.0, 1.0, -1.2, MAX_ITER);
    RenderMandelbrotCpp(b.data(), 100, 75, -2.0, 1.0, -1.2, MAX_ITER);
    EXPECT_EQ(a, b);
}

TEST(Regression, DefaultView800x600_Unchanged) {
    const int w = 800, h = 600;
    std::vector<int> buf(w * h);
    RenderMandelbrotCpp(buf.data(), w, h, -2.0, 1.0, -1.2, MAX_ITER);
    long long sum = 0;
    int inside = 0;
    for (int v : buf) { sum += v; if (v == MAX_ITER) inside++; }
    EXPECT_EQ(109864097LL, sum);
    EXPECT_EQ(107117, inside);
}