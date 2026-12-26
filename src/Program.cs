using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ScreenAssistant
{
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                string jitDir = Path.Combine(
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScreenAssistant"),
                    "jit");
                if (!Directory.Exists(jitDir)) Directory.CreateDirectory(jitDir);
                System.Runtime.ProfileOptimization.SetProfileRoot(jitDir);
                System.Runtime.ProfileOptimization.StartProfile("Dag.jitprofile");
            }
            catch { }

            ScreenCapture.EnablePerMonitorDpi();

            if (args != null && args.Length > 0 &&
                string.Equals(args[0], "--test", StringComparison.OrdinalIgnoreCase))
            {
                return OfflineTests.Run();
            }

            string appDir = AppDomain.CurrentDomain.BaseDirectory;
            if (string.IsNullOrEmpty(appDir))
                appDir = Directory.GetCurrentDirectory();

            var app = new Application();
            var window = new BottomBarWindow(appDir);

            if (args != null && args.Length > 0 &&
                string.Equals(args[0], "--gui-test", StringComparison.OrdinalIgnoreCase))
            {
                string pngOut = args.Length >= 2 ? args[1] : null;
                string previewState = args.Length >= 3 ? args[2] : null;
                window.Loaded += delegate
                {
                    window.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (!string.IsNullOrEmpty(previewState))
                            window.ApplyWorkModeForPreview(previewState);
                        window.UpdateLayout();
                        if (!string.IsNullOrEmpty(pngOut))
                        {
                            RenderWindowPreviewPng(window, pngOut, previewState);
                        }
                        Console.WriteLine("GUI_TEST_OK: BottomBar Left={0:F0} Top={1:F0} Size={2:F0}x{3:F0}",
                            window.Left, window.Top, window.ActualWidth, window.ActualHeight);
                        window.Close();
                    }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                };
            }

            app.Run(window);
            return 0;
        }

        private static void RenderWindowPreviewPng(Window window, string outputPath, string previewState)
        {
            string dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            int w = Math.Max(1, (int)Math.Ceiling(window.ActualWidth > 0 ? window.ActualWidth : window.Width));
            int h = Math.Max(1, (int)Math.Ceiling(window.ActualHeight > 0 ? window.ActualHeight : window.Height));
            bool isLightScene = string.Equals(previewState, "light", StringComparison.OrdinalIgnoreCase) ||
                                (previewState != null && previewState.EndsWith("_light", StringComparison.OrdinalIgnoreCase));

            var bgVisual = new DrawingVisual();
            using (DrawingContext dc = bgVisual.RenderOpen())
            {
                if (isLightScene)
                {
                    // Realistic bright white app window backdrop with subtle colored accent blocks behind the pill
                    var lightBg = new LinearGradientBrush(
                        Color.FromRgb(248, 250, 252),
                        Color.FromRgb(234, 240, 248),
                        new Point(0, 0),
                        new Point(1, 1));
                    lightBg.Freeze();
                    dc.DrawRectangle(lightBg, null, new Rect(0, 0, w, h));
                    // Soft colorful shapes across both settings & pill zones so glass refraction is clearly visible
                    var lg1 = new RadialGradientBrush(Color.FromArgb(135, 56, 189, 248), Color.FromArgb(0, 56, 189, 248));
                    dc.DrawEllipse(lg1, null, new Point(w * 0.24, h * 0.54), w * 0.26, h * 0.24);
                    var lg2 = new RadialGradientBrush(Color.FromArgb(110, 244, 114, 182), Color.FromArgb(0, 244, 114, 182));
                    dc.DrawEllipse(lg2, null, new Point(w * 0.72, h * 0.44), w * 0.28, h * 0.22);
                    // Fake document lines & colorful toolbar/widgets behind the frosted glass
                    dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(59, 130, 246)), null, new Rect(w * 0.16, h * 0.87, 130, 56), 12, 12);
                    dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(236, 72, 153)), null, new Rect(w * 0.44, h * 0.88, 120, 50), 12, 12);
                    dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(16, 185, 129)), null, new Rect(w * 0.66, h * 0.86, 110, 60), 12, 12);
                    var lineBrush = new SolidColorBrush(Color.FromArgb(36, 15, 23, 42));
                    for (int i = 0; i < 6; i++)
                        dc.DrawRoundedRectangle(lineBrush, null, new Rect(w * 0.14, h * 0.36 + i * 32, w * 0.72, 10), 5, 5);
                }
                else
                {
                    var bg = new LinearGradientBrush(
                        Color.FromRgb(18, 28, 52),
                        Color.FromRgb(22, 33, 56),
                        new Point(0, 0),
                        new Point(1, 1));
                    bg.GradientStops.Add(new GradientStop(Color.FromRgb(18, 28, 52), 0.0));
                    bg.GradientStops.Add(new GradientStop(Color.FromRgb(30, 52, 88), 0.5));
                    bg.GradientStops.Add(new GradientStop(Color.FromRgb(22, 33, 56), 1.0));
                    dc.DrawRectangle(bg, null, new Rect(0, 0, w, h));
                    // Rich colorful bokeh shapes passing right behind the frosted settings drawer, pill & subtitle
                    var sg1 = new RadialGradientBrush(Color.FromArgb(195, 56, 189, 248), Color.FromArgb(0, 56, 189, 248));
                    dc.DrawEllipse(sg1, null, new Point(w * 0.22, h * 0.44), w * 0.30, h * 0.22);
                    var sg2 = new RadialGradientBrush(Color.FromArgb(175, 236, 72, 153), Color.FromArgb(0, 236, 72, 153));
                    dc.DrawEllipse(sg2, null, new Point(w * 0.74, h * 0.48), w * 0.28, h * 0.22);
                    var sg3 = new RadialGradientBrush(Color.FromArgb(160, 139, 92, 246), Color.FromArgb(0, 139, 92, 246));
                    dc.DrawEllipse(sg3, null, new Point(w * 0.50, h * 0.66), w * 0.30, h * 0.20);
                    var glow1 = new RadialGradientBrush(Color.FromArgb(225, 56, 189, 248), Color.FromArgb(0, 56, 189, 248));
                    dc.DrawEllipse(glow1, null, new Point(w * 0.28, h * 0.91), w * 0.26, h * 0.15);
                    var glow2 = new RadialGradientBrush(Color.FromArgb(215, 236, 72, 153), Color.FromArgb(0, 236, 72, 153));
                    dc.DrawEllipse(glow2, null, new Point(w * 0.53, h * 0.89), w * 0.22, h * 0.14);
                    var glow3 = new RadialGradientBrush(Color.FromArgb(205, 139, 92, 246), Color.FromArgb(0, 139, 92, 246));
                    dc.DrawEllipse(glow3, null, new Point(w * 0.73, h * 0.91), w * 0.22, h * 0.14);
                }
            }

            var bgRtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            bgRtb.Render(bgVisual);

            var bb = window as BottomBarWindow;
            if (bb != null)
            {
                window.UpdateLayout();
                double avgLuma;
                BitmapSource pillCrop = CropElementBackdrop(bgRtb, window, bb.GetPillElementForPreview(), 18, out avgLuma);
                double subLuma;
                BitmapSource subCrop = CropElementBackdrop(bgRtb, window, bb.GetSubtitleElementForPreview(), 16, out subLuma);
                double setLuma;
                BitmapSource setCrop = CropElementBackdrop(bgRtb, window, bb.GetSettingsElementForPreview(), 20, out setLuma);
                bb.ApplyPreviewBackdrop(pillCrop, subCrop, setCrop, isLightScene ? Math.Max(avgLuma, 195.0) : avgLuma);
                window.UpdateLayout();
            }

            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(bgVisual);
            rtb.Render(window);

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(rtb));
            using (var fs = File.Create(outputPath))
            {
                encoder.Save(fs);
            }
        }

        private static BitmapSource CropElementBackdrop(RenderTargetBitmap bgRtb, Window window, FrameworkElement el, int pad, out double avgLuma)
        {
            avgLuma = 32.0;
            if (el == null || el.Visibility != Visibility.Visible || el.ActualWidth <= 2 || el.ActualHeight <= 2)
                return null;
            try
            {
                GeneralTransform gt = el.TransformToAncestor(window);
                Rect r = gt.TransformBounds(new Rect(0, 0, el.ActualWidth, el.ActualHeight));
                int x1 = Math.Max(0, (int)Math.Floor(r.Left - pad));
                int y1 = Math.Max(0, (int)Math.Floor(r.Top - pad));
                int x2 = Math.Min(bgRtb.PixelWidth, (int)Math.Ceiling(r.Right + pad));
                int y2 = Math.Min(bgRtb.PixelHeight, (int)Math.Ceiling(r.Bottom + pad));
                if (x2 <= x1 + 4 || y2 <= y1 + 4) return null;

                var crop = new CroppedBitmap(bgRtb, new Int32Rect(x1, y1, x2 - x1, y2 - y1));
                int stride = crop.PixelWidth * 4;
                byte[] pixels = new byte[stride * crop.PixelHeight];
                crop.CopyPixels(pixels, stride, 0);
                ulong hash;
                ScreenCapture.ComputeBackdropLumaAndHash(pixels, crop.PixelWidth, crop.PixelHeight, stride, out avgLuma, out hash);
                crop.Freeze();
                return crop;
            }
            catch
            {
                return null;
            }
        }
    }
}
