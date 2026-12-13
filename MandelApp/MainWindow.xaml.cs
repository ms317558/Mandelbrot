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
        private const int W = 800, H = 600;

        public MainWindow()
        {
            InitializeComponent();

            // Running AVX code on a CPU without it kills the process (illegal instruction,
            // not a catchable exception), so unsupported options can't be picked at all.
            SetSupported(Avx2Radio, Avx2.IsSupported);

            ViewBox.ItemsSource = Views;
            ViewBox.SelectedIndex = 0;
            PaletteBox.ItemsSource = Schemes;
            PaletteBox.SelectedIndex = 0;
            // More iterations = sharper edges in deep zooms, but slower.
            IterBox.ItemsSource = new[] { 100, 250, 500, 1000, 2000, 5000, 10000 };
            IterBox.SelectedItem = 1000;
        }

        // ---------------------------------------------------------------------
        // Views: famous places in the set, given by their centre and width in the complex plane
        // ---------------------------------------------------------------------

        private sealed record View(string Name, double CenterRe, double CenterIm, double Width);

        private static readonly View[] Views =
        {
            new("Whole set",                          -0.5,     0.0,    3.0),
            new("Seahorse Valley",                    -0.7463,  0.1102, 0.005),   // between the cardioid and the left bulb
            new("Elephant Valley",                     0.2925,  0.0155, 0.012),   // right of the cardioid cusp
            new("Mini Mandelbrot (self-similarity)",  -1.7665,  0.0,    0.06),    // a small copy of the whole set
        };

        // Last iteration counts (and the limit they were made with), kept so a palette change
        // only recolours instead of rendering again.
        private int[]? lastIterations;
        private int lastMaxIter;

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
                // yMin is chosen so the view's centre sits in the vertical centre
                // (the DLL derives yMax itself, keeping pixels square).
                var view = (View)ViewBox.SelectedItem;
                int maxIter = (int)IterBox.SelectedItem;
                double xMin = view.CenterRe - view.Width / 2, xMax = view.CenterRe + view.Width / 2;
                double step = (xMax - xMin) / (W - 1);
                double yMin = view.CenterIm - step * (H - 1) / 2;

                // Pick the implementation on the UI thread (controls can't be read from Task.Run).
                // All renderers share one signature, so the choice is just a label and a function.
                (string label, Action<int[], int, int, double, double, double, int> render) =
                    Avx2Radio.IsChecked == true ? ("ASM AVX2", NativeMethods.RenderMandelbrotAvx2) :
                    AsmRadio.IsChecked == true ? ("ASM", NativeMethods.RenderMandelbrotAsm) :
                    ("C++", (Action<int[], int, int, double, double, double, int>)NativeMethods.RenderMandelbrotCpp);

                // Run the native call on a background thread so the window stays responsive.
                var iterations = new int[W * H];
                var sw = Stopwatch.StartNew();
                await Task.Run(() => render(iterations, W, H, xMin, xMax, yMin, maxIter));
                sw.Stop();

                lastIterations = iterations;
                lastMaxIter = maxIter;
                ShowImage();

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

        private void PaletteBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowImage();

        private void ShowImage()
        {
            if (lastIterations == null)
                return;

            var palette = ((ColorScheme)PaletteBox.SelectedItem).Colors;
            var pixels = new int[W * H];
            for (int k = 0; k < pixels.Length; k++)
                pixels[k] = ColorFor(lastIterations[k], lastMaxIter, palette);

            var bmp = new WriteableBitmap(W, H, 96, 96, PixelFormats.Bgra32, null);
            bmp.WritePixels(new Int32Rect(0, 0, W, H), pixels, W * 4, 0);
            FractalImage.Source = bmp;
        }

        // ---------------------------------------------------------------------
        // Colouring
        // ---------------------------------------------------------------------

        private const int Opaque = unchecked((int)0xFF000000);        // alpha = 255
        private const int InsideColor = Opaque;                         // black

        private sealed record ColorScheme(string Name, int[] Colors);

        // Each palette = key colours of a gradient, pre-blended into a 256-entry lookup table
        // once at startup. The last key colour blends back into the first, so the palette can
        // repeat without a visible seam.
        private static readonly ColorScheme[] Schemes =
        {
            new("Ultra Fractal", BuildPalette(new (byte, byte, byte)[]     // deep blue -> white -> orange -> dark
                { (0, 7, 100), (32, 107, 203), (237, 255, 255), (255, 170, 0), (0, 2, 0) }, 256)),
            new("Fire", BuildPalette(new (byte, byte, byte)[]
                { (0, 0, 0), (128, 0, 0), (255, 64, 0), (255, 200, 0), (255, 255, 200) }, 256)),
            new("Ice", BuildPalette(new (byte, byte, byte)[]
                { (0, 0, 20), (0, 60, 120), (100, 200, 255), (240, 255, 255), (60, 120, 180) }, 256)),
            new("Rainbow", BuildPalette(new (byte, byte, byte)[]
                { (255, 0, 0), (255, 255, 0), (0, 255, 0), (0, 255, 255), (0, 0, 255), (255, 0, 255) }, 256)),
            new("Grayscale", BuildPalette(new (byte, byte, byte)[]
                { (0, 0, 0), (255, 255, 255) }, 256)),
        };

        // How fast we move through the palette. Bigger = more, thinner colour bands.
        private const double BandDensity = 24.0;

        /// <summary>
        /// Maps an iteration count to a 0xAARRGGBB pixel.
        /// Inside the set -> black. Outside -> a colour from the palette; sqrt(n) spreads the
        /// many small counts out and squeezes the rare large ones, and % makes the palette repeat.
        /// </summary>
        private static int ColorFor(int n, int maxIter, int[] palette)
        {
            if (n == maxIter)
                return InsideColor;

            int index = (int)(Math.Sqrt(n) * BandDensity) % palette.Length;
            return palette[index];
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
