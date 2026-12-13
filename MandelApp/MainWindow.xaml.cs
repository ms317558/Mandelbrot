using System.Diagnostics;
using System.Globalization;
using System.Runtime.Intrinsics.X86;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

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

        // Last iteration counts (and the limit they were made with) and their smooth versions,
        // kept so a palette change only recolours instead of rendering again.
        private int[]? lastIterations;
        private double[]? lastSmooth;
        private int lastMaxIter;

        // Where the last image sits in the complex plane: pixel (i, j) is the point
        // (lastXMin + i * lastStep) + (lastYMax - j * lastStep) i - the same mapping as the DLL.
        private double lastXMin, lastYMax, lastStep;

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

                double yMax = step * (H - 1) + yMin;   // same expression as the DLL
                var smooth = await Task.Run(() => SmoothCounts(iterations, maxIter, xMin, yMax, step));

                lastIterations = iterations;
                lastSmooth = smooth;
                lastMaxIter = maxIter;
                lastXMin = xMin;
                lastYMax = yMax;
                lastStep = step;
                ShowImage();
                DrawAxes();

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
            if (lastIterations == null || lastSmooth == null)
                return;

            var palette = ((ColorScheme)PaletteBox.SelectedItem).Colors;
            var pixels = new int[W * H];
            for (int k = 0; k < pixels.Length; k++)
                pixels[k] = lastIterations[k] == lastMaxIter ? InsideColor : ColorFor(lastSmooth[k], palette);

            var bmp = new WriteableBitmap(W, H, 96, 96, PixelFormats.Bgra32, null);
            bmp.WritePixels(new Int32Rect(0, 0, W, H), pixels, W * 4, 0);
            FractalImage.Source = bmp;
        }

        // ---------------------------------------------------------------------
        // Axes
        // ---------------------------------------------------------------------

        // Top-left corner of the image on the canvas (see MainWindow.xaml); one canvas unit = one pixel.
        private const double ImageLeft = 100, ImageTop = 10;
        private const double TickLength = 6;

        /// <summary>
        /// Ticks with Re values under the image and Im values left of it, for the last render.
        /// </summary>
        private void DrawAxes()
        {
            AxesCanvas.Children.Clear();
            AxesCanvas.Children.Add(Positioned(new Rectangle { Width = W, Height = H, Stroke = Brushes.Black }, ImageLeft, ImageTop));

            double xMax = lastXMin + lastStep * (W - 1), yMin = lastYMax - lastStep * (H - 1);
            double imageBottom = ImageTop + H;

            // A tick sits on the CENTRE of the pixel that shows its value (pixel i covers i..i+1).
            foreach (var (v, text) in Ticks(lastXMin, xMax))
            {
                double x = ImageLeft + (v - lastXMin) / lastStep + 0.5;
                AxesCanvas.Children.Add(new Line { X1 = x, X2 = x, Y1 = imageBottom, Y2 = imageBottom + TickLength, Stroke = Brushes.Black });
                AxesCanvas.Children.Add(Label(text, x - 60, imageBottom + TickLength, 120, TextAlignment.Center));
            }
            foreach (var (v, text) in Ticks(yMin, lastYMax))
            {
                double y = ImageTop + (lastYMax - v) / lastStep + 0.5;
                AxesCanvas.Children.Add(new Line { X1 = ImageLeft - TickLength, X2 = ImageLeft, Y1 = y, Y2 = y, Stroke = Brushes.Black });
                AxesCanvas.Children.Add(Label(text, 0, y - 8, ImageLeft - TickLength - 4, TextAlignment.Right));
            }
            AxesCanvas.Children.Add(Label("Re", ImageLeft + W - 40, imageBottom + TickLength + 16, 40, TextAlignment.Right));
            AxesCanvas.Children.Add(Label("Im", 4, ImageTop - 2, 30, TextAlignment.Left));    // left edge, clear of the right-aligned values
        }

        /// <summary>
        /// Round tick values (1, 2 or 5 times a power of ten) between min and max, about 6 of them,
        /// each with a label that has just enough decimals to tell the ticks apart.
        /// </summary>
        private static IEnumerable<(double Value, string Text)> Ticks(double min, double max)
        {
            double raw = (max - min) / 6;
            double magnitude = Math.Pow(10, Math.Floor(Math.Log10(raw)));
            double f = raw / magnitude;
            double tick = (f < 1.5 ? 1 : f < 3.5 ? 2 : f < 7.5 ? 5 : 10) * magnitude;
            int decimals = Math.Max(0, -(int)Math.Floor(Math.Log10(tick)));

            // k * tick (multiply, never accumulate), so labels don't drift by rounding errors.
            for (double k = Math.Ceiling(min / tick); k * tick <= max; k++)
            {
                double v = k == 0 ? 0 : k * tick;                  // no "-0.00"
                yield return (v, v.ToString("F" + decimals, CultureInfo.InvariantCulture));
            }
        }

        private static TextBlock Label(string text, double left, double top, double width, TextAlignment align) =>
            Positioned(new TextBlock { Text = text, Width = width, TextAlignment = align, FontSize = 13 }, left, top);

        private static T Positioned<T>(T element, double left, double top) where T : UIElement
        {
            Canvas.SetLeft(element, left);
            Canvas.SetTop(element, top);
            return element;
        }

        /// <summary>Shows the exact point of the pixel under the mouse (the one the DLL computed).</summary>
        private void FractalImage_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
        {
            if (lastIterations == null)
                return;

            Point p = e.GetPosition(FractalImage);                 // image units = pixels
            int i = Math.Clamp((int)p.X, 0, W - 1), j = Math.Clamp((int)p.Y, 0, H - 1);
            double re = lastXMin + i * lastStep, im = lastYMax - j * lastStep;
            int n = lastIterations[j * W + i];

            // Two digits more than one pixel's size needs, so neighbouring pixels read differently.
            string f = "F" + (Math.Max(0, -(int)Math.Floor(Math.Log10(lastStep))) + 2);
            PointText.Text = string.Format(CultureInfo.InvariantCulture, "c = {0} {1} {2}i    n = {3}",
                re.ToString(f, CultureInfo.InvariantCulture), im < 0 ? "-" : "+",
                Math.Abs(im).ToString(f, CultureInfo.InvariantCulture),
                n == lastMaxIter ? $"{n} (inside)" : n.ToString());
        }

        private void FractalImage_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e) => PointText.Text = "";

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

        // How fast we move through the palette. Bigger = the colours repeat more often.
        private const double BandDensity = 24.0;

        // Extra iterations after escape: |z| grows from ~2 to ~2^16, which acts like the
        // huge bailout radius the formula needs (with bailout 2 the bands would still show).
        private const int ExtraIterations = 4;

        /// <summary>
        /// Normalized iteration count ("smooth colouring") for every escaped pixel:
        ///     nu = m + 1 - log2(ln|z_m|)
        /// where z_m is the orbit point after the pixel's n escape steps plus ExtraIterations.
        /// The DLL only returns n, so the orbit is replayed here - only for escaped pixels,
        /// and only for the n steps we already know it takes. Inside pixels are left at 0.
        /// </summary>
        private static double[] SmoothCounts(int[] iterations, int maxIter, double xMin, double yMax, double step)
        {
            var nu = new double[W * H];
            Parallel.For(0, H, j =>
            {
                double cIm = yMax - j * step;
                for (int i = 0; i < W; i++)
                {
                    int n = iterations[j * W + i];
                    if (n == maxIter)
                        continue;

                    double cRe = xMin + i * step, x = 0, y = 0;
                    int m = n + ExtraIterations;
                    for (int t = 0; t < m; t++)
                    {
                        double xTemp = x * x - y * y + cRe;    // same update as IterateOnePixel in mandel.cpp
                        y = 2 * x * y + cIm;
                        x = xTemp;
                    }
                    double lnAbsZ = 0.5 * Math.Log(x * x + y * y);
                    // lnAbsZ <= 0 only if the replay didn't escape like the native code did: fall back to n.
                    nu[j * W + i] = lnAbsZ > 0 ? Math.Max(0, m + 1 - Math.Log2(lnAbsZ)) : n;
                }
            });
            return nu;
        }

        /// <summary>
        /// Maps a smooth count of an escaped pixel to a 0xAARRGGBB colour. sqrt spreads the many
        /// small counts out and squeezes the rare large ones, % makes the palette repeat, and the
        /// fractional position blends the two neighbouring palette entries.
        /// </summary>
        private static int ColorFor(double nu, int[] palette)
        {
            double pos = Math.Sqrt(nu) * BandDensity;
            int a = (int)pos;
            double t = pos - a;
            int c0 = palette[a % palette.Length], c1 = palette[(a + 1) % palette.Length];

            int Blend(int shift) => (int)(((c0 >> shift) & 0xFF) * (1 - t) + ((c1 >> shift) & 0xFF) * t) << shift;
            return Opaque | Blend(16) | Blend(8) | Blend(0);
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
