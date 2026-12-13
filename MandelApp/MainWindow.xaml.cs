using System.Diagnostics;
using System.Runtime.Intrinsics.X86;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MandelApp
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        private const int W = 800, H = 600, MaxIter = 1000;

        public MainWindow()
        {
            InitializeComponent();

            // Running AVX code on a CPU without it kills the process (illegal instruction,
            // not a catchable exception), so unsupported options can't be picked at all.
            SetSupported(Avx2Radio, Avx2.IsSupported);
            SetSupported(Avx512Radio, Avx512F.IsSupported);
        }

        private static void SetSupported(RadioButton radio, bool supported)
        {
            radio.IsEnabled = supported;
            if (!supported)
                radio.ToolTip = "Not supported by this CPU";
        }

        private async void RenderButton_Click(object sender, RoutedEventArgs e)
        {
            RenderButton.IsEnabled = false;
            try
            {
                // View: x from -2 to 1; yMin chosen so the real axis sits in the vertical centre
                // (the DLL derives yMax itself, keeping pixels square).
                double xMin = -2.0, xMax = 1.0;
                double step = (xMax - xMin) / (W - 1);
                double yMin = -step * (H - 1) / 2;

                // Pick the implementation on the UI thread (controls can't be read from Task.Run).
                // All renderers share one signature, so the choice is just a label and a function.
                (string label, Action<int[], int, int, double, double, double, int> render) =
                    Avx512Radio.IsChecked == true ? ("ASM AVX-512", NativeMethods.RenderMandelbrotAvx512) :
                    Avx2Radio.IsChecked == true ? ("ASM AVX2", NativeMethods.RenderMandelbrotAvx2) :
                    AsmRadio.IsChecked == true ? ("ASM", NativeMethods.RenderMandelbrotAsm) :
                    ("C++", (Action<int[], int, int, double, double, double, int>)NativeMethods.RenderMandelbrotCpp);

                // Run the native call on a background thread so the window stays responsive.
                var iterations = new int[W * H];
                var sw = Stopwatch.StartNew();
                await Task.Run(() => render(iterations, W, H, xMin, xMax, yMin, MaxIter));
                sw.Stop();

                var pixels = new int[W * H];
                for (int k = 0; k < pixels.Length; k++)
                    pixels[k] = ColorFor(iterations[k]);

                var bmp = new WriteableBitmap(W, H, 96, 96, PixelFormats.Bgra32, null);
                bmp.WritePixels(new Int32Rect(0, 0, W, H), pixels, W * 4, 0);
                FractalImage.Source = bmp;

                StatusText.Text = $"{label}: {sw.ElapsedMilliseconds} ms";
            }
            catch (Exception ex)
            {
                // e.g. DllNotFoundException / EntryPointNotFoundException / BadImageFormatException:
                // show it instead of crashing the app (async void would otherwise take the process down).
                StatusText.Text = $"Render failed: {ex.GetType().Name}: {ex.Message}";
            }
            finally
            {
                RenderButton.IsEnabled = true;
            }
        }

        // ---------------------------------------------------------------------
        // Colouring
        // ---------------------------------------------------------------------

        private const int Opaque = unchecked((int)0xFF000000);        // alpha = 255
        private const int InsideColor = Opaque;                         // black

        // Key colours of the gradient (deep blue -> light blue -> white -> orange -> dark),
        // the classic "Ultra Fractal" look. The last colour blends back into the first,
        // so the palette can repeat without a visible seam.
        private static readonly (byte R, byte G, byte B)[] KeyColors =
        {
            (  0,   7, 100),
            ( 32, 107, 203),
            (237, 255, 255),
            (255, 170,   0),
            (  0,   2,   0),
        };

        // Lookup table: 256 pre-blended colours, built once at startup.
        private static readonly int[] Palette = BuildPalette(KeyColors, 256);

        // How fast we move through the palette. Bigger = more, thinner colour bands.
        private const double BandDensity = 24.0;

        /// <summary>
        /// Maps an iteration count to a 0xAARRGGBB pixel.
        /// Inside the set -> black. Outside -> a colour from the palette; sqrt(n) spreads the
        /// many small counts out and squeezes the rare large ones, and % makes the palette repeat.
        /// </summary>
        private static int ColorFor(int n)
        {
            if (n == MaxIter)
                return InsideColor;

            int index = (int)(Math.Sqrt(n) * BandDensity) % Palette.Length;
            return Palette[index];
        }

        /// <summary>
        /// Linearly blends between consecutive key colours (wrapping from the last back to the
        /// first) and returns `size` packed 0xAARRGGBB colours.
        /// </summary>
        private static int[] BuildPalette((byte R, byte G, byte B)[] keys, int size)
        {
            var palette = new int[size];
            for (int k = 0; k < size; k++)
            {
                double pos = (double)k / size * keys.Length;    // position along the key colours
                int a = (int)pos;                               // key colour before
                int b = (a + 1) % keys.Length;                  // key colour after (wraps around)
                double t = pos - a;                             // 0..1 between them

                int r = (int)(keys[a].R + (keys[b].R - keys[a].R) * t);
                int g = (int)(keys[a].G + (keys[b].G - keys[a].G) * t);
                int bl = (int)(keys[a].B + (keys[b].B - keys[a].B) * t);

                palette[k] = Opaque | (r << 16) | (g << 8) | bl;
            }
            return palette;
        }
    }
}
