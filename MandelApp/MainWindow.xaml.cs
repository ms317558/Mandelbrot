using System.Diagnostics;
using System.Windows;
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
        }

        private async void RenderButton_Click(object sender, RoutedEventArgs e)
        {
            RenderButton.IsEnabled = false;

            // View: x from -2 to 1; yMin chosen so the real axis sits in the vertical centre
            // (the DLL derives yMax itself, keeping pixels square).
            double xMin = -2.0, xMax = 1.0;
            double step = (xMax - xMin) / (W - 1);
            double yMin = -step * (H - 1) / 2;

            // Run the native call on a background thread so the window stays responsive.
            var iterations = new int[W * H];
            var sw = Stopwatch.StartNew();
            await Task.Run(() => NativeMethods.RenderMandelbrotCpp(iterations, W, H, xMin, xMax, yMin, MaxIter));
            sw.Stop();

            var pixels = new int[W * H];
            for (int k = 0; k < pixels.Length; k++)
                pixels[k] = ColorFor(iterations[k]);

            var bmp = new WriteableBitmap(W, H, 96, 96, PixelFormats.Bgra32, null);
            bmp.WritePixels(new Int32Rect(0, 0, W, H), pixels, W * 4, 0);
            FractalImage.Source = bmp;

            StatusText.Text = $"C++: {sw.ElapsedMilliseconds} ms";
            RenderButton.IsEnabled = true;
        }

        /// <summary>
        /// Maps an iteration count to a 0xAARRGGBB pixel (greyscale).
        /// Inside the set -> black; outside -> brighter the longer it took to escape.
        /// </summary>
        private static int ColorFor(int n)
        {
            if (n == MaxIter)
                return unchecked((int)0xFF000000);                      // opaque black

            // sqrt stretches the many low counts so the bands near the set are visible
            int g = (int)(255 * Math.Sqrt((double)n / MaxIter));
            return unchecked((int)0xFF000000) | (g << 16) | (g << 8) | g; // A=255, R=G=B=g
        }
    }
}
