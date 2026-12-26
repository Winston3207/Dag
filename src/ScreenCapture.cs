using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace ScreenAssistant
{
    internal sealed class CaptureGeometry
    {
        internal readonly Rectangle ScreenPixels;
        internal readonly Size ImagePixels;
        internal readonly uint DpiX;
        internal readonly uint DpiY;

        internal CaptureGeometry(Rectangle screenPixels, Size imagePixels, uint dpiX, uint dpiY)
        {
            ScreenPixels = screenPixels;
            ImagePixels = imagePixels;
            DpiX = dpiX == 0 ? 96u : dpiX;
            DpiY = dpiY == 0 ? 96u : dpiY;
        }

        internal static CaptureGeometry ForScreen(Rectangle screenPixels, int maxLongSide, uint dpiX, uint dpiY)
        {
            if (screenPixels.Width <= 0 || screenPixels.Height <= 0)
                throw new InvalidOperationException("Invalid screen bounds.");

            int limit = Math.Max(640, Math.Min(2560, maxLongSide));
            double scale = Math.Min(1.0, (double)limit / Math.Max(screenPixels.Width, screenPixels.Height));
            var imageSize = new Size(
                Math.Max(1, (int)Math.Round(screenPixels.Width * scale)),
                Math.Max(1, (int)Math.Round(screenPixels.Height * scale)));
            return new CaptureGeometry(screenPixels, imageSize, dpiX, dpiY);
        }

        internal bool ContainsImagePoint(int x, int y)
        {
            return x >= 0 && x < ImagePixels.Width && y >= 0 && y < ImagePixels.Height;
        }

        internal Point ClampImagePoint(int x, int y)
        {
            int cx = Math.Max(0, Math.Min(ImagePixels.Width - 1, x));
            int cy = Math.Max(0, Math.Min(ImagePixels.Height - 1, y));
            return new Point(cx, cy);
        }

        internal Point ImageToPhysicalScreen(int imageX, int imageY)
        {
            Point clamped = ClampImagePoint(imageX, imageY);
            int sx = ScreenPixels.Left + (int)(((2L * clamped.X + 1) * ScreenPixels.Width) / (2L * ImagePixels.Width));
            int sy = ScreenPixels.Top + (int)(((2L * clamped.Y + 1) * ScreenPixels.Height) / (2L * ImagePixels.Height));
            return new Point(sx, sy);
        }

        internal Point NormalizedToPhysicalScreen(int normX, int normY)
        {
            int nx = Math.Max(0, Math.Min(1000, normX));
            int ny = Math.Max(0, Math.Min(1000, normY));
            int sx = ScreenPixels.Left + (int)Math.Round((nx / 1000.0) * Math.Max(1, ScreenPixels.Width - 1));
            int sy = ScreenPixels.Top + (int)Math.Round((ny / 1000.0) * Math.Max(1, ScreenPixels.Height - 1));
            return new Point(sx, sy);
        }

        internal Rectangle ImageRectToPhysicalScreen(int imageX, int imageY, int imageW, int imageH)
        {
            double sx = (double)ScreenPixels.Width / ImagePixels.Width;
            double sy = (double)ScreenPixels.Height / ImagePixels.Height;
            int left = ScreenPixels.Left + (int)Math.Round(imageX * sx);
            int top = ScreenPixels.Top + (int)Math.Round(imageY * sy);
            int width = Math.Max(24, (int)Math.Round(imageW * sx));
            int height = Math.Max(24, (int)Math.Round(imageH * sy));
            return new Rectangle(left, top, width, height);
        }

        internal double DipScaleX { get { return DpiX / 96.0; } }
        internal double DipScaleY { get { return DpiY / 96.0; } }
    }

    internal sealed class CapturedFrame : IDisposable
    {
        internal readonly CaptureGeometry Geometry;
        internal readonly byte[] ImageBytes;
        internal readonly string MimeType;
        internal readonly DateTime CapturedUtc;

        internal CapturedFrame(CaptureGeometry geometry, byte[] imageBytes, string mimeType)
            : this(geometry, imageBytes, mimeType, DateTime.UtcNow)
        {
        }

        internal CapturedFrame(CaptureGeometry geometry, byte[] imageBytes, string mimeType, DateTime capturedUtc)
        {
            Geometry = geometry;
            ImageBytes = imageBytes;
            MimeType = mimeType;
            CapturedUtc = capturedUtc;
        }

        internal CapturedFrame Clone()
        {
            byte[] copy = new byte[ImageBytes.Length];
            Buffer.BlockCopy(ImageBytes, 0, copy, 0, ImageBytes.Length);
            return new CapturedFrame(Geometry, copy, MimeType, CapturedUtc);
        }

        public void Dispose()
        {
            // Cloned frames are short-lived; keep safe disposal without breaking shared snapshots.
        }
    }

    internal sealed class ZoomCropFrame
    {
        internal readonly byte[] ImageBytes;
        internal readonly string MimeType;
        internal readonly int NormX1;
        internal readonly int NormY1;
        internal readonly int NormX2;
        internal readonly int NormY2;
        internal readonly string Caption;

        internal ZoomCropFrame(byte[] imageBytes, string mimeType, int normX1, int normY1, int normX2, int normY2, string caption)
        {
            ImageBytes = imageBytes;
            MimeType = mimeType ?? "image/jpeg";
            NormX1 = normX1;
            NormY1 = normY1;
            NormX2 = normX2;
            NormY2 = normY2;
            Caption = caption ?? "";
        }
    }

    internal sealed class CaptureScratch : IDisposable
    {
        internal readonly object Gate = new object();
        internal Bitmap FullBmp;
        internal Bitmap ResizedBmp;
        internal Bitmap MiniBmp;
        internal byte[] MiniRaw;

        internal Bitmap EnsureFull(int w, int h)
        {
            if (FullBmp == null || FullBmp.Width != w || FullBmp.Height != h)
            {
                if (FullBmp != null) FullBmp.Dispose();
                FullBmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
            }
            return FullBmp;
        }

        internal Bitmap EnsureResized(int w, int h)
        {
            if (ResizedBmp == null || ResizedBmp.Width != w || ResizedBmp.Height != h)
            {
                if (ResizedBmp != null) ResizedBmp.Dispose();
                ResizedBmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
            }
            return ResizedBmp;
        }

        internal Bitmap EnsureMini(int w, int h)
        {
            if (MiniBmp == null || MiniBmp.Width != w || MiniBmp.Height != h)
            {
                if (MiniBmp != null) MiniBmp.Dispose();
                MiniBmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
            }
            return MiniBmp;
        }

        internal byte[] EnsureMiniRaw(int len)
        {
            if (MiniRaw == null || MiniRaw.Length < len)
                MiniRaw = new byte[len];
            return MiniRaw;
        }

        public void Dispose()
        {
            lock (Gate)
            {
                if (FullBmp != null) { FullBmp.Dispose(); FullBmp = null; }
                if (ResizedBmp != null) { ResizedBmp.Dispose(); ResizedBmp = null; }
                if (MiniBmp != null) { MiniBmp.Dispose(); MiniBmp = null; }
                MiniRaw = null;
            }
        }
    }

    internal sealed class ScreenWaitResult
    {
        internal readonly bool Completed;
        internal readonly bool SawChange;
        internal readonly int ChangeEvents;
        internal readonly long ElapsedMs;
        internal readonly string Reason;
        internal readonly CapturedFrame FinalFrame;

        internal ScreenWaitResult(bool completed, bool sawChange, int changeEvents, long elapsedMs, string reason, CapturedFrame finalFrame)
        {
            Completed = completed;
            SawChange = sawChange;
            ChangeEvents = changeEvents;
            ElapsedMs = elapsedMs;
            Reason = reason ?? "";
            FinalFrame = finalFrame;
        }
    }

    internal sealed class ScreenStreamBuffer : IDisposable
    {
        private const int GridCols = 16;
        private const int GridRows = 9;
        private const int DiffThresholdPerCell = 14;

        private readonly object gate = new object();
        private readonly CaptureScratch captureScratch = new CaptureScratch();
        private CancellationTokenSource loopCts;
        private Task loopTask;
        private byte[] prevThumb;
        private CapturedFrame latestFrame;
        private DateTime lastChangeUtc = DateTime.MinValue;
        private DateTime lastCaptureUtc = DateTime.MinValue;
        private double lastChangeRatio;
        private int unchangedTicks;
        private int maxWidth = 1440;
        private int jpegQuality = 80;
        private volatile bool running;
        private bool disposed;

        internal bool IsRunning { get { return running; } }

        internal DateTime LastChangeUtc
        {
            get { lock (gate) { return lastChangeUtc; } }
        }

        internal double LastChangeRatio
        {
            get { lock (gate) { return lastChangeRatio; } }
        }

        internal void Configure(int maxLongSide, int quality)
        {
            lock (gate)
            {
                maxWidth = Math.Max(640, Math.Min(2560, maxLongSide));
                jpegQuality = Math.Max(50, Math.Min(95, quality));
            }
        }

        internal void Start()
        {
            lock (gate)
            {
                if (disposed || running)
                    return;
                running = true;
                loopCts = new CancellationTokenSource();
                CancellationToken token = loopCts.Token;
                loopTask = Task.Run(async () => await CaptureLoopAsync(token));
            }
        }

        internal void Stop()
        {
            CancellationTokenSource cts;
            lock (gate)
            {
                running = false;
                cts = loopCts;
                loopCts = null;
            }
            if (cts != null)
            {
                try { cts.Cancel(); } catch { }
                try { cts.Dispose(); } catch { }
            }
        }

        private async Task CaptureLoopAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                bool skipped = false;
                try
                {
                    skipped = CaptureSampleInternal(false);
                }
                catch { }

                int streak;
                lock (gate)
                {
                    if (skipped) unchangedTicks++;
                    else unchangedTicks = 0;
                    streak = unchangedTicks;
                }

                int activeMs, idleMs;
                DeviceProfile.ComputeScreenStreamIntervals(
                    DeviceProfile.Current.CpuCores, DeviceProfile.Current.IsOnBattery(), out activeMs, out idleMs);
                int delayMs = streak >= 3 ? idleMs : activeMs;

                try { await Task.Delay(delayMs, token).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }

        internal void InvalidateCache()
        {
            lock (gate)
            {
                lastCaptureUtc = DateTime.MinValue;
                prevThumb = null;
                unchangedTicks = 0;
            }
        }

        internal static bool ShouldSkipJpegEncode(
            byte[] prevThumb,
            byte[] currThumb,
            bool hasLatestFrame,
            bool sameWidth,
            int threshold,
            double minDiffRatio,
            out double diffRatio)
        {
            diffRatio = prevThumb == null ? 1.0 : ComputeDiffRatio(prevThumb, currThumb, threshold);
            return hasLatestFrame && sameWidth && prevThumb != null && diffRatio < minDiffRatio;
        }

        private bool CaptureSampleInternal(bool forceEncode)
        {
            int w, q, cachedW;
            byte[] prev;
            bool hasFrame;
            lock (gate)
            {
                w = maxWidth;
                q = jpegQuality;
                prev = forceEncode ? null : prevThumb;
                hasFrame = !forceEncode && latestFrame != null;
                cachedW = latestFrame != null ? latestFrame.Geometry.ImagePixels.Width : 0;
            }

            byte[] thumb;
            double diff;
            bool skipped;
            CapturedFrame frame = ScreenCapture.CapturePrimaryIfChanged(
                w, q, GridCols, GridRows, prev, DiffThresholdPerCell, 0.015, hasFrame, cachedW,
                captureScratch, out thumb, out diff, out skipped);
            DateTime now = DateTime.UtcNow;

            lock (gate)
            {
                lastChangeRatio = diff;
                if (thumb != null)
                    prevThumb = thumb;
                lastCaptureUtc = now;

                if (!skipped && frame != null)
                {
                    latestFrame = frame;
                    if (prev == null || diff >= 0.015)
                        lastChangeUtc = now;
                }
            }
            return skipped;
        }

        internal CapturedFrame CaptureNow(int maxLongSide, int quality)
        {
            bool ignoredHit;
            return CaptureNow(maxLongSide, quality, true, out ignoredHit);
        }

        internal CapturedFrame CaptureNow(int maxLongSide, int quality, bool allowCache, out bool cacheHit)
        {
            Configure(maxLongSide, quality);
            if (allowCache)
            {
                lock (gate)
                {
                    if (latestFrame != null && (DateTime.UtcNow - lastCaptureUtc).TotalMilliseconds < 750 &&
                        latestFrame.Geometry.ImagePixels.Width <= maxWidth)
                    {
                        cacheHit = true;
                        return latestFrame;
                    }
                }
            }
            cacheHit = false;
            CaptureSampleInternal(!allowCache);
            lock (gate)
            {
                return latestFrame != null ? latestFrame : ScreenCapture.CapturePrimaryJpeg(maxWidth, jpegQuality);
            }
        }

        internal async Task<bool> WaitForChangeAsync(DateTime sinceUtc, int timeoutMs, CancellationToken ct)
        {
            // Ensure minimum settle window for UI animation after synthetic input
            try { await Task.Delay(250, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { throw; }

            DateTime deadline = DateTime.UtcNow.AddMilliseconds(Math.Max(250, timeoutMs));
            while (DateTime.UtcNow < deadline)
            {
                ct.ThrowIfCancellationRequested();
                DateTime changed;
                bool active;
                lock (gate)
                {
                    changed = lastChangeUtc;
                    active = running;
                }
                if (!active)
                {
                    try { CaptureSampleInternal(false); } catch { }
                    lock (gate) { changed = lastChangeUtc; }
                }
                if (changed > sinceUtc)
                    return true;

                await Task.Delay(90, ct).ConfigureAwait(false);
            }
            return false;
        }

        internal static bool EvaluateScreenSettleState(
            string mode,
            double diffRatio,
            long elapsedMs,
            long timeoutMs,
            long stableMs,
            long minObserveMs,
            ref bool sawChange,
            ref int changeEvents,
            ref long lastChangeElapsedMs,
            out string reason)
        {
            bool isChangeMode = string.Equals(mode, "change", StringComparison.OrdinalIgnoreCase);
            double changeThreshold = isChangeMode ? 0.015 : 0.010;
            if (diffRatio >= changeThreshold)
            {
                sawChange = true;
                changeEvents++;
                lastChangeElapsedMs = elapsedMs;
            }

            if (isChangeMode)
            {
                if (sawChange)
                {
                    reason = "changed";
                    return true;
                }
            }
            else
            {
                if ((sawChange && (elapsedMs - lastChangeElapsedMs) >= stableMs) ||
                    (!sawChange && elapsedMs >= Math.Max(minObserveMs, stableMs)))
                {
                    reason = "settled";
                    return true;
                }
            }

            if (elapsedMs >= timeoutMs)
            {
                reason = "timeout";
                return true;
            }

            reason = "";
            return false;
        }

        internal async Task<ScreenWaitResult> WaitForScreenStateAsync(
            string mode,
            int timeoutMs,
            int stableMs,
            Action<int> onSecondTick,
            Func<bool> pollAbort,
            CancellationToken ct)
        {
            int clampedTimeout = Math.Max(2000, Math.Min(30000, timeoutMs > 0 ? timeoutMs : 15000));
            int clampedStable = Math.Max(600, Math.Min(6000, stableMs > 0 ? stableMs : 1800));
            string normMode = string.Equals(mode, "change", StringComparison.OrdinalIgnoreCase) ? "change" : "settle";

            try { CaptureSampleInternal(false); } catch { }

            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            bool sawChange = false;
            int changeEvents = 0;
            long lastChangeElapsedMs = 0;
            int lastReportedSec = 0;
            string reason = "timeout";

            while (true)
            {
                ct.ThrowIfCancellationRequested();
                if (pollAbort != null && pollAbort())
                    throw new OperationCanceledException();

                try { CaptureSampleInternal(false); } catch { }

                double diff;
                lock (gate) { diff = lastChangeRatio; }

                long elapsed = sw.ElapsedMilliseconds;
                int sec = (int)(elapsed / 1000L);
                if (onSecondTick != null && sec > lastReportedSec)
                {
                    lastReportedSec = sec;
                    onSecondTick(sec);
                }

                if (EvaluateScreenSettleState(
                    normMode, diff, elapsed, clampedTimeout, clampedStable, 1200L,
                    ref sawChange, ref changeEvents, ref lastChangeElapsedMs, out reason))
                {
                    break;
                }

                await Task.Delay(250, ct).ConfigureAwait(false);
            }

            bool dummyHit;
            CapturedFrame finalFrame = null;
            try
            {
                finalFrame = CaptureNow(maxWidth, jpegQuality, false, out dummyHit);
            }
            catch { }

            return new ScreenWaitResult(reason != "timeout", sawChange, changeEvents, sw.ElapsedMilliseconds, reason, finalFrame);
        }

        internal static double ComputeDiffRatio(byte[] prev, byte[] curr, int threshold)
        {
            if (prev == null || curr == null || prev.Length == 0 || prev.Length != curr.Length)
                return 1.0;

            int changed = 0;
            for (int i = 0; i < prev.Length; i++)
            {
                if (Math.Abs(prev[i] - curr[i]) >= threshold)
                    changed++;
            }
            return (double)changed / prev.Length;
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (disposed) return;
                disposed = true;
            }
            Stop();
            captureScratch.Dispose();
        }
    }

    internal static class ScreenCapture
    {
        private const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;
        private static readonly ImageCodecInfo JpegEncoder = FindEncoder(ImageFormat.Jpeg);

        internal static void EnablePerMonitorDpi()
        {
            try
            {
                if (SetProcessDpiAwarenessContext(new IntPtr(-4)))
                    return;
                SetProcessDpiAwarenessContext(new IntPtr(-3));
            }
            catch
            {
                try { SetProcessDPIAware(); } catch { }
            }
        }

        internal static bool ExcludeWindowFromCapture(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return false;
            try { return SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE); }
            catch { return false; }
        }

        internal static Rectangle GetPrimaryBounds(out uint dpiX, out uint dpiY)
        {
            MonitorInfo info = QueryPrimaryMonitor(out dpiX, out dpiY);
            return Rectangle.FromLTRB(info.Bounds.Left, info.Bounds.Top, info.Bounds.Right, info.Bounds.Bottom);
        }

        internal static Rectangle GetPrimaryWorkArea(out uint dpiX, out uint dpiY)
        {
            MonitorInfo info = QueryPrimaryMonitor(out dpiX, out dpiY);
            return Rectangle.FromLTRB(info.Work.Left, info.Work.Top, info.Work.Right, info.Work.Bottom);
        }

        private static MonitorInfo QueryPrimaryMonitor(out uint dpiX, out uint dpiY)
        {
            IntPtr monitor = MonitorFromPoint(new NativePoint { X = 0, Y = 0 }, 1);
            var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
                throw new InvalidOperationException("Could not determine primary monitor bounds.");

            dpiX = 96;
            dpiY = 96;
            try
            {
                uint x, y;
                if (GetDpiForMonitor(monitor, 0, out x, out y) == 0 && x > 0 && y > 0)
                {
                    dpiX = x;
                    dpiY = y;
                }
            }
            catch { }

            return info;
        }

        internal static CaptureGeometry GetPrimaryGeometry(int maxLongSide)
        {
            uint dpiX, dpiY;
            Rectangle screen = GetPrimaryBounds(out dpiX, out dpiY);
            return CaptureGeometry.ForScreen(screen, maxLongSide, dpiX, dpiY);
        }

        internal static CapturedFrame CapturePrimaryJpeg(int maxLongSide, int jpegQuality)
        {
            byte[] ignored;
            return CapturePrimaryJpegWithThumb(maxLongSide, jpegQuality, 0, 0, out ignored);
        }

        internal static CapturedFrame CapturePrimaryIfChanged(
            int maxLongSide,
            int jpegQuality,
            int thumbW,
            int thumbH,
            byte[] prevThumb,
            int diffThreshold,
            double minDiffRatio,
            bool hasCachedFrame,
            int cachedImageWidth,
            out byte[] lumaThumb,
            out double diffRatio,
            out bool skippedEncode)
        {
            return CapturePrimaryIfChanged(
                maxLongSide, jpegQuality, thumbW, thumbH, prevThumb, diffThreshold, minDiffRatio,
                hasCachedFrame, cachedImageWidth, null, out lumaThumb, out diffRatio, out skippedEncode);
        }

        internal static CapturedFrame CapturePrimaryIfChanged(
            int maxLongSide,
            int jpegQuality,
            int thumbW,
            int thumbH,
            byte[] prevThumb,
            int diffThreshold,
            double minDiffRatio,
            bool hasCachedFrame,
            int cachedImageWidth,
            CaptureScratch scratch,
            out byte[] lumaThumb,
            out double diffRatio,
            out bool skippedEncode)
        {
            lumaThumb = null;
            diffRatio = 1.0;
            skippedEncode = false;

            uint dpiX, dpiY;
            Rectangle screen = GetPrimaryBounds(out dpiX, out dpiY);
            CaptureGeometry geometry = CaptureGeometry.ForScreen(screen, maxLongSide, dpiX, dpiY);

            if (scratch != null)
            {
                lock (scratch.Gate)
                {
                    Bitmap full = scratch.EnsureFull(screen.Width, screen.Height);
                    using (Graphics g = Graphics.FromImage(full))
                    {
                        g.CopyFromScreen(screen.Location, Point.Empty, screen.Size, CopyPixelOperation.SourceCopy);
                    }

                    if (thumbW > 0 && thumbH > 0)
                    {
                        lumaThumb = ExtractLumaThumb(full, thumbW, thumbH, scratch);
                        bool sameWidth = cachedImageWidth == geometry.ImagePixels.Width;
                        if (ScreenStreamBuffer.ShouldSkipJpegEncode(
                            prevThumb, lumaThumb, hasCachedFrame, sameWidth, diffThreshold, minDiffRatio, out diffRatio))
                        {
                            skippedEncode = true;
                            return null;
                        }
                    }

                    return ResizeRulerAndEncode(full, screen.Size, geometry, jpegQuality, scratch);
                }
            }

            using (var full = new Bitmap(screen.Width, screen.Height, PixelFormat.Format24bppRgb))
            {
                using (Graphics g = Graphics.FromImage(full))
                {
                    g.CopyFromScreen(screen.Location, Point.Empty, screen.Size, CopyPixelOperation.SourceCopy);
                }

                if (thumbW > 0 && thumbH > 0)
                {
                    lumaThumb = ExtractLumaThumb(full, thumbW, thumbH, null);
                    bool sameWidth = cachedImageWidth == geometry.ImagePixels.Width;
                    if (ScreenStreamBuffer.ShouldSkipJpegEncode(
                        prevThumb, lumaThumb, hasCachedFrame, sameWidth, diffThreshold, minDiffRatio, out diffRatio))
                    {
                        skippedEncode = true;
                        return null;
                    }
                }

                return ResizeRulerAndEncode(full, screen.Size, geometry, jpegQuality, null);
            }
        }

        internal static CapturedFrame CapturePrimaryJpegWithThumb(
            int maxLongSide, int jpegQuality, int thumbW, int thumbH, out byte[] lumaThumb)
        {
            lumaThumb = null;
            uint dpiX, dpiY;
            Rectangle screen = GetPrimaryBounds(out dpiX, out dpiY);
            CaptureGeometry geometry = CaptureGeometry.ForScreen(screen, maxLongSide, dpiX, dpiY);

            using (var full = new Bitmap(screen.Width, screen.Height, PixelFormat.Format24bppRgb))
            {
                using (Graphics g = Graphics.FromImage(full))
                {
                    g.CopyFromScreen(screen.Location, Point.Empty, screen.Size, CopyPixelOperation.SourceCopy);
                }

                if (thumbW > 0 && thumbH > 0)
                {
                    lumaThumb = ExtractLumaThumb(full, thumbW, thumbH);
                }

                return ResizeRulerAndEncode(full, screen.Size, geometry, jpegQuality);
            }
        }

        private static CapturedFrame ResizeRulerAndEncode(Bitmap full, Size screenSize, CaptureGeometry geometry, int jpegQuality)
        {
            return ResizeRulerAndEncode(full, screenSize, geometry, jpegQuality, null);
        }

        private static CapturedFrame ResizeRulerAndEncode(Bitmap full, Size screenSize, CaptureGeometry geometry, int jpegQuality, CaptureScratch scratch)
        {
            Bitmap ownedResized = null;
            try
            {
                Bitmap apiBitmap;
                if (scratch != null)
                {
                    apiBitmap = scratch.EnsureResized(geometry.ImagePixels.Width, geometry.ImagePixels.Height);
                    using (Graphics g = Graphics.FromImage(apiBitmap))
                    {
                        if (geometry.ImagePixels != screenSize)
                        {
                            g.CompositingQuality = CompositingQuality.HighSpeed;
                            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                            g.PixelOffsetMode = PixelOffsetMode.HighSpeed;
                            g.DrawImage(full, new Rectangle(Point.Empty, geometry.ImagePixels),
                                0, 0, full.Width, full.Height, GraphicsUnit.Pixel);
                        }
                        else
                        {
                            g.CompositingMode = CompositingMode.SourceCopy;
                            g.DrawImageUnscaled(full, 0, 0);
                        }
                    }
                }
                else if (geometry.ImagePixels != screenSize)
                {
                    ownedResized = new Bitmap(geometry.ImagePixels.Width, geometry.ImagePixels.Height, PixelFormat.Format24bppRgb);
                    using (Graphics g = Graphics.FromImage(ownedResized))
                    {
                        g.CompositingQuality = CompositingQuality.HighSpeed;
                        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                        g.PixelOffsetMode = PixelOffsetMode.HighSpeed;
                        g.DrawImage(full, new Rectangle(Point.Empty, geometry.ImagePixels),
                            0, 0, full.Width, full.Height, GraphicsUnit.Pixel);
                    }
                    apiBitmap = ownedResized;
                }
                else
                {
                    ownedResized = new Bitmap(full);
                    apiBitmap = ownedResized;
                }

                DrawCoordinateRuler(apiBitmap);
                using (var ms = new MemoryStream(160 * 1024))
                {
                    if (JpegEncoder != null)
                    {
                        using (var encParams = new EncoderParameters(1))
                        {
                            encParams.Param[0] = new EncoderParameter(Encoder.Quality, (long)Math.Max(50, Math.Min(95, jpegQuality)));
                            apiBitmap.Save(ms, JpegEncoder, encParams);
                        }
                        return new CapturedFrame(geometry, ms.ToArray(), "image/jpeg");
                    }
                    apiBitmap.Save(ms, ImageFormat.Png);
                    return new CapturedFrame(geometry, ms.ToArray(), "image/png");
                }
            }
            finally
            {
                if (ownedResized != null) ownedResized.Dispose();
            }
        }

        internal static void DrawCoordinateRuler(Bitmap bmp)
        {
            if (bmp == null || bmp.Width < 200 || bmp.Height < 150) return;
            int w = bmp.Width;
            int h = bmp.Height;

            using (Graphics g = Graphics.FromImage(bmp))
            using (var gridPen = new Pen(Color.FromArgb(30, 0, 220, 255), 1f))
            using (var pillBrush = new SolidColorBrushForGdiHelper())
            using (var textBrush = new SolidBrush(Color.White))
            using (var font = new Font("Segoe UI", 9f, FontStyle.Bold, GraphicsUnit.Pixel))
            {
                g.SmoothingMode = SmoothingMode.None;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

                for (int mark = 100; mark <= 900; mark += 100)
                {
                    int x = (int)Math.Round((mark / 1000.0) * (w - 1));
                    int y = (int)Math.Round((mark / 1000.0) * (h - 1));
                    g.DrawLine(gridPen, x, 0, x, h);
                    g.DrawLine(gridPen, 0, y, w, y);

                    string label = mark.ToString();
                    SizeF sz = g.MeasureString(label, font);
                    int pw = (int)Math.Ceiling(sz.Width) + 4;
                    int ph = (int)Math.Ceiling(sz.Height) + 1;

                    // Top edge label pill
                    int tx = Math.Max(1, Math.Min(w - pw - 1, x - pw / 2));
                    g.FillRectangle(pillBrush.Brush, tx, 2, pw, ph);
                    g.DrawString(label, font, textBrush, tx + 2, 2);

                    // Left edge label pill
                    int ty = Math.Max(1, Math.Min(h - ph - 1, y - ph / 2));
                    g.FillRectangle(pillBrush.Brush, 2, ty, pw, ph);
                    g.DrawString(label, font, textBrush, 4, ty);
                }
            }
        }

        private sealed class SolidColorBrushForGdiHelper : IDisposable
        {
            internal readonly SolidBrush Brush = new SolidBrush(Color.FromArgb(165, 10, 15, 25));
            public void Dispose() { Brush.Dispose(); }
        }

        internal static void ComputeNormalizedCropRect(int centerX, int centerY, int normW, int normH, out int x1, out int y1, out int x2, out int y2)
        {
            int w = Math.Max(80, Math.Min(500, normW));
            int h = Math.Max(80, Math.Min(500, normH));
            int cx = Math.Max(0, Math.Min(1000, centerX));
            int cy = Math.Max(0, Math.Min(1000, centerY));

            x1 = cx - w / 2;
            y1 = cy - h / 2;
            if (x1 < 0) x1 = 0;
            if (y1 < 0) y1 = 0;
            if (x1 + w > 1000) x1 = 1000 - w;
            if (y1 + h > 1000) y1 = 1000 - h;
            x2 = Math.Min(1000, x1 + w);
            y2 = Math.Min(1000, y1 + h);
        }

        internal static void DrawRegionalCoordinateRuler(Bitmap bmp, int x1, int y1, int x2, int y2)
        {
            if (bmp == null || bmp.Width < 120 || bmp.Height < 100 || x2 <= x1 || y2 <= y1)
                return;

            int w = bmp.Width;
            int h = bmp.Height;
            int spanX = x2 - x1;
            int spanY = y2 - y1;
            int stepX = spanX >= 200 ? 50 : 25;
            int stepY = spanY >= 200 ? 50 : 25;

            using (Graphics g = Graphics.FromImage(bmp))
            using (var gridPen = new Pen(Color.FromArgb(42, 250, 204, 21), 1f))
            using (var pillBrush = new SolidColorBrushForGdiHelper())
            using (var textBrush = new SolidBrush(Color.White))
            using (var font = new Font("Segoe UI", 10f, FontStyle.Bold, GraphicsUnit.Pixel))
            {
                g.SmoothingMode = SmoothingMode.None;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

                int firstX = ((x1 + stepX - 1) / stepX) * stepX;
                for (int mx = firstX; mx <= x2; mx += stepX)
                {
                    int px = (int)Math.Round(((double)(mx - x1) / spanX) * (w - 1));
                    if (px < 0 || px >= w) continue;
                    g.DrawLine(gridPen, px, 0, px, h);
                    string label = mx.ToString();
                    SizeF sz = g.MeasureString(label, font);
                    int pw = (int)Math.Ceiling(sz.Width) + 4;
                    int ph = (int)Math.Ceiling(sz.Height) + 1;
                    int tx = Math.Max(1, Math.Min(w - pw - 1, px - pw / 2));
                    g.FillRectangle(pillBrush.Brush, tx, 2, pw, ph);
                    g.DrawString(label, font, textBrush, tx + 2, 2);
                }

                int firstY = ((y1 + stepY - 1) / stepY) * stepY;
                for (int my = firstY; my <= y2; my += stepY)
                {
                    int py = (int)Math.Round(((double)(my - y1) / spanY) * (h - 1));
                    if (py < 0 || py >= h) continue;
                    g.DrawLine(gridPen, 0, py, w, py);
                    string label = my.ToString();
                    SizeF sz = g.MeasureString(label, font);
                    int pw = (int)Math.Ceiling(sz.Width) + 4;
                    int ph = (int)Math.Ceiling(sz.Height) + 1;
                    int ty = Math.Max(1, Math.Min(h - ph - 1, py - ph / 2));
                    g.FillRectangle(pillBrush.Brush, 2, ty, pw, ph);
                    g.DrawString(label, font, textBrush, 4, ty);
                }
            }
        }

        internal static ZoomCropFrame CaptureZoomRegion(
            CaptureGeometry geometry,
            int centerX,
            int centerY,
            int normW,
            int normH,
            int maxOutputSide = 640,
            int jpegQuality = 85)
        {
            if (geometry == null) return null;
            int x1, y1, x2, y2;
            ComputeNormalizedCropRect(centerX, centerY, normW, normH, out x1, out y1, out x2, out y2);

            Rectangle scr = geometry.ScreenPixels;
            Point p1 = geometry.NormalizedToPhysicalScreen(x1, y1);
            Point p2 = geometry.NormalizedToPhysicalScreen(x2, y2);
            int px1 = Math.Max(scr.Left, Math.Min(scr.Right - 32, p1.X));
            int py1 = Math.Max(scr.Top, Math.Min(scr.Bottom - 32, p1.Y));
            int px2 = Math.Max(px1 + 32, Math.Min(scr.Right, p2.X));
            int py2 = Math.Max(py1 + 32, Math.Min(scr.Bottom, p2.Y));
            int pw = px2 - px1;
            int ph = py2 - py1;
            if (pw < 32 || ph < 32) return null;

            try
            {
                using (var raw = new Bitmap(pw, ph, PixelFormat.Format24bppRgb))
                {
                    using (Graphics g = Graphics.FromImage(raw))
                    {
                        g.CopyFromScreen(new Point(px1, py1), Point.Empty, new Size(pw, ph), CopyPixelOperation.SourceCopy);
                    }

                    int limit = Math.Max(240, Math.Min(1024, maxOutputSide));
                    int maxSide = Math.Max(pw, ph);
                    Bitmap outBmp = raw;
                    Bitmap scaled = null;
                    try
                    {
                        if (maxSide > limit)
                        {
                            double scale = (double)limit / maxSide;
                            int ow = Math.Max(120, (int)Math.Round(pw * scale));
                            int oh = Math.Max(100, (int)Math.Round(ph * scale));
                            scaled = new Bitmap(ow, oh, PixelFormat.Format24bppRgb);
                            using (Graphics g = Graphics.FromImage(scaled))
                            {
                                g.CompositingQuality = CompositingQuality.HighSpeed;
                                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                                g.PixelOffsetMode = PixelOffsetMode.HighSpeed;
                                g.DrawImage(raw, new Rectangle(0, 0, ow, oh), 0, 0, pw, ph, GraphicsUnit.Pixel);
                            }
                            outBmp = scaled;
                        }

                        DrawRegionalCoordinateRuler(outBmp, x1, y1, x2, y2);
                        using (var ms = new MemoryStream(96 * 1024))
                        {
                            string mime = "image/jpeg";
                            if (JpegEncoder != null)
                            {
                                using (var encParams = new EncoderParameters(1))
                                {
                                    encParams.Param[0] = new EncoderParameter(Encoder.Quality, (long)Math.Max(60, Math.Min(95, jpegQuality)));
                                    outBmp.Save(ms, JpegEncoder, encParams);
                                }
                            }
                            else
                            {
                                outBmp.Save(ms, ImageFormat.Png);
                                mime = "image/png";
                            }
                            string caption = string.Format(
                                "Hi-Res 1:1 Zoom x={0}..{1}, y={2}..{3} (margins show global 0..1000 coords)",
                                x1, x2, y1, y2);
                            return new ZoomCropFrame(ms.ToArray(), mime, x1, y1, x2, y2, caption);
                        }
                    }
                    finally
                    {
                        if (scaled != null) scaled.Dispose();
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        internal static double ComputeFrameLumaDiff(byte[] imageA, byte[] imageB, int gridCols = 24, int gridRows = 14, int threshold = 10)
        {
            if (imageA == null || imageA.Length == 0 || imageB == null || imageB.Length == 0)
                return 1.0;
            try
            {
                byte[] thumbA, thumbB;
                using (var msA = new MemoryStream(imageA))
                using (var bmpA = new Bitmap(msA))
                {
                    thumbA = ExtractLumaThumb(bmpA, gridCols, gridRows);
                }
                using (var msB = new MemoryStream(imageB))
                using (var bmpB = new Bitmap(msB))
                {
                    thumbB = ExtractLumaThumb(bmpB, gridCols, gridRows);
                }
                return ScreenStreamBuffer.ComputeDiffRatio(thumbA, thumbB, threshold);
            }
            catch
            {
                return 1.0;
            }
        }

        private static byte[] ExtractLumaThumb(Bitmap src, int w, int h)
        {
            return ExtractLumaThumb(src, w, h, null);
        }

        private static byte[] ExtractLumaThumb(Bitmap src, int w, int h, CaptureScratch scratch)
        {
            Bitmap ownedMini = null;
            try
            {
                Bitmap mini = scratch != null ? scratch.EnsureMini(w, h) : (ownedMini = new Bitmap(w, h, PixelFormat.Format24bppRgb));
                using (Graphics g = Graphics.FromImage(mini))
                {
                    g.InterpolationMode = InterpolationMode.Bilinear;
                    g.DrawImage(src, 0, 0, w, h);
                }
                byte[] luma = new byte[w * h];
                BitmapData bd = mini.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                try
                {
                    int stride = bd.Stride;
                    int rawLen = stride * h;
                    byte[] raw = scratch != null ? scratch.EnsureMiniRaw(rawLen) : new byte[rawLen];
                    Marshal.Copy(bd.Scan0, raw, 0, rawLen);
                    for (int y = 0; y < h; y++)
                    {
                        int row = y * stride;
                        for (int x = 0; x < w; x++)
                        {
                            int idx = row + x * 3;
                            int b = raw[idx];
                            int gr = raw[idx + 1];
                            int r = raw[idx + 2];
                            luma[y * w + x] = (byte)((r * 30 + gr * 59 + b * 11) / 100);
                        }
                    }
                }
                finally
                {
                    mini.UnlockBits(bd);
                }
                return luma;
            }
            finally
            {
                if (ownedMini != null) ownedMini.Dispose();
            }
        }

        internal sealed class BackdropSample
        {
            internal byte[] BgraPixels;
            internal int Width;
            internal int Height;
            internal int Stride;
            internal double AvgLuma;
            internal ulong QuickHash;
            internal bool Unchanged;
        }

        private static readonly object BackdropGate = new object();
        private static Bitmap backdropRawBmp;
        private static Bitmap backdropSmallBmp;
        private static byte[] backdropScratchBytes;

        internal static BackdropSample CaptureBackdropRegion(int screenX, int screenY, int width, int height, int pad = 18)
        {
            return CaptureBackdropRegionIfChanged(screenX, screenY, width, height, pad, 2, 0, 0UL);
        }

        internal static BackdropSample CaptureBackdropRegionIfChanged(
            int screenX,
            int screenY,
            int width,
            int height,
            int pad,
            int downsample,
            int cpuBlurPasses,
            ulong prevHash)
        {
            if (width <= 0 || height <= 0) return null;
            int ds = Math.Max(1, Math.Min(8, downsample));
            try
            {
                int x1 = screenX - pad;
                int y1 = screenY - pad;
                int x2 = screenX + width + pad;
                int y2 = screenY + height + pad;

                int vx = GetSystemMetrics(76); // SM_XVIRTUALSCREEN
                int vy = GetSystemMetrics(77); // SM_YVIRTUALSCREEN
                int vr = vx + GetSystemMetrics(78); // SM_CXVIRTUALSCREEN
                int vb = vy + GetSystemMetrics(79); // SM_CYVIRTUALSCREEN
                if (vr <= vx || vb <= vy)
                {
                    uint dx, dy;
                    Rectangle w = GetPrimaryWorkArea(out dx, out dy);
                    vx = w.Left; vy = w.Top; vr = w.Right; vb = w.Bottom;
                }

                if (x1 < vx) x1 = vx;
                if (y1 < vy) y1 = vy;
                if (x2 > vr) x2 = vr;
                if (y2 > vb) y2 = vb;

                int capW = x2 - x1;
                int capH = y2 - y1;
                if (capW < 8 || capH < 8) return null;

                int dstW = Math.Max(16, capW / ds);
                int dstH = Math.Max(8, capH / ds);

                lock (BackdropGate)
                {
                    if (backdropRawBmp == null || backdropRawBmp.Width != capW || backdropRawBmp.Height != capH)
                    {
                        if (backdropRawBmp != null) backdropRawBmp.Dispose();
                        backdropRawBmp = new Bitmap(capW, capH, PixelFormat.Format32bppPArgb);
                    }
                    using (Graphics gRaw = Graphics.FromImage(backdropRawBmp))
                    {
                        gRaw.CopyFromScreen(x1, y1, 0, 0, new Size(capW, capH), CopyPixelOperation.SourceCopy);
                    }

                    if (backdropSmallBmp == null || backdropSmallBmp.Width != dstW || backdropSmallBmp.Height != dstH)
                    {
                        if (backdropSmallBmp != null) backdropSmallBmp.Dispose();
                        backdropSmallBmp = new Bitmap(dstW, dstH, PixelFormat.Format32bppPArgb);
                    }
                    using (Graphics gSmall = Graphics.FromImage(backdropSmallBmp))
                    {
                        gSmall.CompositingMode = CompositingMode.SourceCopy;
                        gSmall.InterpolationMode = InterpolationMode.Bilinear;
                        gSmall.DrawImage(backdropRawBmp, 0, 0, dstW, dstH);
                    }

                    BitmapData bd = backdropSmallBmp.LockBits(new Rectangle(0, 0, dstW, dstH), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
                    try
                    {
                        int stride = bd.Stride;
                        int byteLen = stride * dstH;
                        if (backdropScratchBytes == null || backdropScratchBytes.Length < byteLen)
                            backdropScratchBytes = new byte[byteLen];

                        Marshal.Copy(bd.Scan0, backdropScratchBytes, 0, byteLen);
                        double avgLuma;
                        ulong hash;
                        ComputeBackdropLumaAndHash(backdropScratchBytes, dstW, dstH, stride, out avgLuma, out hash);

                        if (prevHash != 0UL && hash == prevHash)
                        {
                            return new BackdropSample
                            {
                                BgraPixels = null,
                                Width = dstW,
                                Height = dstH,
                                Stride = stride,
                                AvgLuma = avgLuma,
                                QuickHash = hash,
                                Unchanged = true
                            };
                        }

                        byte[] pixels = new byte[byteLen];
                        Buffer.BlockCopy(backdropScratchBytes, 0, pixels, 0, byteLen);
                        if (cpuBlurPasses > 0)
                        {
                            ApplyFastBoxBlurBgra(pixels, dstW, dstH, stride, 4, cpuBlurPasses);
                        }
                        return new BackdropSample
                        {
                            BgraPixels = pixels,
                            Width = dstW,
                            Height = dstH,
                            Stride = stride,
                            AvgLuma = avgLuma,
                            QuickHash = hash,
                            Unchanged = false
                        };
                    }
                    finally
                    {
                        backdropSmallBmp.UnlockBits(bd);
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        internal static void ApplyFastBoxBlurBgra(byte[] bgra, int w, int h, int stride, int radius, int passes)
        {
            if (bgra == null || w < 2 || h < 2 || stride < w * 4 || radius <= 0 || passes <= 0)
                return;

            int r = Math.Min(radius, Math.Max(1, Math.Min(w, h) - 1));
            int win = r * 2 + 1;
            byte[] temp = new byte[stride * h];

            for (int p = 0; p < passes; p++)
            {
                // Horizontal pass: bgra -> temp
                for (int y = 0; y < h; y++)
                {
                    int rowOff = y * stride;
                    int sumB = 0, sumG = 0, sumR = 0, sumA = 0;
                    for (int k = -r; k <= r; k++)
                    {
                        int cx = k < 0 ? 0 : (k >= w ? w - 1 : k);
                        int idx = rowOff + cx * 4;
                        sumB += bgra[idx];
                        sumG += bgra[idx + 1];
                        sumR += bgra[idx + 2];
                        sumA += bgra[idx + 3];
                    }
                    for (int x = 0; x < w; x++)
                    {
                        int outIdx = rowOff + x * 4;
                        temp[outIdx] = (byte)(sumB / win);
                        temp[outIdx + 1] = (byte)(sumG / win);
                        temp[outIdx + 2] = (byte)(sumR / win);
                        temp[outIdx + 3] = (byte)(sumA / win);

                        int remX = x - r;
                        if (remX < 0) remX = 0;
                        int addX = x + r + 1;
                        if (addX >= w) addX = w - 1;
                        int remIdx = rowOff + remX * 4;
                        int addIdx = rowOff + addX * 4;
                        sumB += bgra[addIdx] - bgra[remIdx];
                        sumG += bgra[addIdx + 1] - bgra[remIdx + 1];
                        sumR += bgra[addIdx + 2] - bgra[remIdx + 2];
                        sumA += bgra[addIdx + 3] - bgra[remIdx + 3];
                    }
                }

                // Vertical pass: temp -> bgra
                for (int x = 0; x < w; x++)
                {
                    int colOff = x * 4;
                    int sumB = 0, sumG = 0, sumR = 0, sumA = 0;
                    for (int k = -r; k <= r; k++)
                    {
                        int cy = k < 0 ? 0 : (k >= h ? h - 1 : k);
                        int idx = cy * stride + colOff;
                        sumB += temp[idx];
                        sumG += temp[idx + 1];
                        sumR += temp[idx + 2];
                        sumA += temp[idx + 3];
                    }
                    for (int y = 0; y < h; y++)
                    {
                        int outIdx = y * stride + colOff;
                        bgra[outIdx] = (byte)(sumB / win);
                        bgra[outIdx + 1] = (byte)(sumG / win);
                        bgra[outIdx + 2] = (byte)(sumR / win);
                        bgra[outIdx + 3] = (byte)(sumA / win);

                        int remY = y - r;
                        if (remY < 0) remY = 0;
                        int addY = y + r + 1;
                        if (addY >= h) addY = h - 1;
                        int remIdx = remY * stride + colOff;
                        int addIdx = addY * stride + colOff;
                        sumB += temp[addIdx] - temp[remIdx];
                        sumG += temp[addIdx + 1] - temp[remIdx + 1];
                        sumR += temp[addIdx + 2] - temp[remIdx + 2];
                        sumA += temp[addIdx + 3] - temp[remIdx + 3];
                    }
                }
            }
        }

        internal static void ComputeBackdropLumaAndHash(byte[] bgra, int w, int h, int stride, out double avgLuma, out ulong hash)
        {
            avgLuma = 0.0;
            hash = 14695981039346656037UL;
            if (bgra == null || w <= 0 || h <= 0 || stride < w * 4) return;

            int cols = Math.Min(16, w);
            int rows = Math.Min(4, h);
            double sum = 0.0;
            int count = 0;

            for (int r = 0; r < rows; r++)
            {
                int y = (int)(((r + 0.5) * h) / rows);
                if (y >= h) y = h - 1;
                int rowOff = y * stride;
                for (int c = 0; c < cols; c++)
                {
                    int x = (int)(((c + 0.5) * w) / cols);
                    if (x >= w) x = w - 1;
                    int idx = rowOff + x * 4;
                    if (idx + 2 >= bgra.Length) continue;
                    byte b = bgra[idx];
                    byte gr = bgra[idx + 1];
                    byte red = bgra[idx + 2];
                    sum += (red * 0.299 + gr * 0.587 + b * 0.114);
                    count++;
                    // Quantize slightly before hashing to ignore 1-bit dithering jitter
                    hash ^= (ulong)(red >> 2);
                    hash *= 1099511628211UL;
                    hash ^= (ulong)(gr >> 2);
                    hash *= 1099511628211UL;
                    hash ^= (ulong)(b >> 2);
                    hash *= 1099511628211UL;
                }
            }
            avgLuma = count > 0 ? (sum / count) : 0.0;
        }

        private static ImageCodecInfo FindEncoder(ImageFormat format)
        {
            ImageCodecInfo[] codecs = ImageCodecInfo.GetImageEncoders();
            for (int i = 0; i < codecs.Length; i++)
            {
                if (codecs[i].FormatID == format.Guid)
                    return codecs[i];
            }
            return null;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint { internal int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect { internal int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo
        {
            internal int Size;
            internal NativeRect Bounds, Work;
            internal uint Flags;
        }

        [DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(IntPtr value);
        [DllImport("user32.dll")] private static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] private static extern int GetSystemMetrics(int nIndex);
        [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(NativePoint pt, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);
    }
}
