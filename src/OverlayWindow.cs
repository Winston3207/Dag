using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace ScreenAssistant
{
    internal sealed class DrawCommand
    {
        internal string Kind;   // box, circle, arrow, line, text, clear
        internal int X;
        internal int Y;
        internal int W;
        internal int H;
        internal int R;
        internal int X1;
        internal int Y1;
        internal int X2;
        internal int Y2;
        internal List<System.Drawing.Point> Points;
        internal string ColorName;
        internal string Text;
        internal int TtlMs;

        internal DrawCommand()
        {
            Kind = "";
            ColorName = "cyan";
            Text = "";
            TtlMs = 14000;
            Points = new List<System.Drawing.Point>();
        }
    }

    internal sealed class OverlayWindow : Window
    {
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_LAYERED = 0x00080000;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;

        private readonly Grid root = new Grid();
        private readonly Canvas drawCanvas = new Canvas();
        private readonly Canvas cursorCanvas = new Canvas();
        private readonly string logoPath;

        private Canvas aiCursorGroup;
        private TranslateTransform aiCursorTransform;
        private Border aiCursorBadge;
        private TextBlock aiCursorText;
        private bool aiCursorVisible;
        private int activeRipples;
        private System.Drawing.Rectangle lastMonitorBounds;
        private uint lastDpiX;
        private uint lastDpiY;
        private bool hasMonitorCache;

        private static readonly DropShadowEffect SharedPointerGlow = CreateFrozenEffect(Color.FromRgb(56, 217, 255), 12, 0, 0.9);
        private static readonly DropShadowEffect SharedCardShadow = CreateFrozenEffect(Colors.Black, 18, 4, 0.65);

        private static DropShadowEffect CreateFrozenEffect(Color color, double blur, double depth, double opacity)
        {
            var eff = new DropShadowEffect
            {
                Color = color,
                BlurRadius = blur,
                ShadowDepth = depth,
                Opacity = opacity
            };
            eff.Freeze();
            return eff;
        }

        private static SolidColorBrush FrozenBrush(Color color)
        {
            var br = new SolidColorBrush(color);
            br.Freeze();
            return br;
        }

        internal OverlayWindow(string appDir = null)
        {
            logoPath = System.IO.Path.Combine(appDir ?? AppDomain.CurrentDomain.BaseDirectory, "dag-logo.png");
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            ResizeMode = ResizeMode.NoResize;
            IsHitTestVisible = false;

            root.Children.Add(drawCanvas);
            root.Children.Add(cursorCanvas);
            Content = root;

            BuildAiCursor();
            SourceInitialized += OnSourceInitialized;
            SyncToPrimaryMonitor();
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
            SetWindowLong(hwnd, GWL_EXSTYLE, ex | WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
            ScreenCapture.ExcludeWindowFromCapture(hwnd);
        }

        private void BuildAiCursor()
        {
            aiCursorGroup = new Canvas { Visibility = Visibility.Collapsed, Opacity = 0.98 };
            aiCursorTransform = new TranslateTransform(0, 0);
            aiCursorGroup.RenderTransform = aiCursorTransform;

            // Crisp neon vector pointer arrow
            var pointer = new Polygon
            {
                Points = new PointCollection(new[]
                {
                    new Point(0, 0),
                    new Point(0, 22),
                    new Point(6, 17),
                    new Point(11, 27),
                    new Point(15, 25),
                    new Point(10, 15),
                    new Point(17, 14)
                }),
                Fill = FrozenBrush(Color.FromRgb(56, 217, 255)),
                Stroke = Brushes.White,
                StrokeThickness = 1.6,
                StrokeLineJoin = PenLineJoin.Round,
                Effect = DeviceProfile.ShouldUseHardwareEffects(DeviceProfile.Current.GpuTier) ? SharedPointerGlow : null
            };
            aiCursorGroup.Children.Add(pointer);

            UIElement runeVisual;
            if (File.Exists(logoPath))
            {
                try
                {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.UriSource = new Uri(logoPath, UriKind.Absolute);
                    bmp.EndInit();
                    bmp.Freeze();
                    var img = new Image
                    {
                        Source = bmp,
                        Width = 15,
                        Height = 15,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, 0, 5, 0)
                    };
                    RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                    runeVisual = img;
                }
                catch
                {
                    runeVisual = MakeFallbackRunePath();
                }
            }
            else
            {
                runeVisual = MakeFallbackRunePath();
            }
            aiCursorText = new TextBlock
            {
                Text = L10n.T("AiCursorLabel"),
                Foreground = Brushes.White,
                FontFamily = new FontFamily("Segoe UI Semibold"),
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            var badgeRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            badgeRow.Children.Add(runeVisual);
            badgeRow.Children.Add(aiCursorText);
            aiCursorBadge = new Border
            {
                CornerRadius = new CornerRadius(7),
                Background = new SolidColorBrush(Color.FromArgb(236, 13, 22, 36)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(56, 217, 255)),
                BorderThickness = new Thickness(1.2),
                Padding = new Thickness(6, 3, 7, 3),
                Child = badgeRow
            };
            Canvas.SetLeft(aiCursorBadge, 18);
            Canvas.SetTop(aiCursorBadge, 16);
            aiCursorGroup.Children.Add(aiCursorBadge);

            cursorCanvas.Children.Add(aiCursorGroup);
        }

        private static System.Windows.Shapes.Path MakeFallbackRunePath()
        {
            return new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 1,1 L 1,13 L 7,7 L 13,13 L 13,1 L 7,7 Z"),
                Stroke = new SolidColorBrush(Color.FromRgb(56, 217, 255)),
                StrokeThickness = 1.6,
                StrokeLineJoin = PenLineJoin.Round,
                Width = 11,
                Height = 11,
                Stretch = Stretch.Uniform,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 5, 0)
            };
        }

        internal void EnsureInitializedHidden()
        {
            if (Visibility != Visibility.Visible && PresentationSource.FromVisual(this) == null)
            {
                Show();
                Visibility = Visibility.Hidden;
            }
            else if (drawCanvas.Children.Count == 0 && !aiCursorVisible && activeRipples <= 0)
            {
                Visibility = Visibility.Hidden;
            }
        }

        private void EnsureOverlayVisible()
        {
            if (Visibility != Visibility.Visible)
                Visibility = Visibility.Visible;
        }

        private void CollapseOverlayIfIdle()
        {
            if (drawCanvas.Children.Count == 0 && !aiCursorVisible && activeRipples <= 0 && Visibility == Visibility.Visible)
                Visibility = Visibility.Hidden;
        }

        internal void SyncToPrimaryMonitor()
        {
            uint dpiX, dpiY;
            System.Drawing.Rectangle bounds = ScreenCapture.GetPrimaryBounds(out dpiX, out dpiY);
            if (hasMonitorCache && bounds == lastMonitorBounds && dpiX == lastDpiX && dpiY == lastDpiY)
                return;
            lastMonitorBounds = bounds;
            lastDpiX = dpiX;
            lastDpiY = dpiY;
            hasMonitorCache = true;

            double sx = dpiX / 96.0;
            double sy = dpiY / 96.0;
            Left = bounds.Left / sx;
            Top = bounds.Top / sy;
            Width = bounds.Width / sx;
            Height = bounds.Height / sy;
        }

        internal void ClearAnnotations()
        {
            drawCanvas.Children.Clear();
            CollapseOverlayIfIdle();
        }

        internal void ClearAll()
        {
            drawCanvas.Children.Clear();
            HideAiCursor();
            CollapseOverlayIfIdle();
        }

        internal void ShowAiCursor(CaptureGeometry geometry, int imageX, int imageY, string statusTag, bool clickPulse)
        {
            if (geometry == null) return;
            EnsureOverlayVisible();
            SyncToPrimaryMonitor();

            Point pt = ToDip(geometry, imageX, imageY);
            aiCursorText.Text = string.IsNullOrWhiteSpace(statusTag) ? L10n.T("AiCursorLabel") : statusTag;

            if (!aiCursorVisible)
            {
                aiCursorTransform.X = pt.X;
                aiCursorTransform.Y = pt.Y;
                aiCursorGroup.Visibility = Visibility.Visible;
                aiCursorVisible = true;
            }
            else
            {
                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                aiCursorTransform.BeginAnimation(TranslateTransform.XProperty,
                    new DoubleAnimation(pt.X, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease });
                aiCursorTransform.BeginAnimation(TranslateTransform.YProperty,
                    new DoubleAnimation(pt.Y, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease });
            }

            if (clickPulse)
            {
                SpawnRipple(pt.X, pt.Y, Color.FromRgb(56, 217, 255));
            }
        }

        internal void HideAiCursor()
        {
            aiCursorVisible = false;
            aiCursorGroup.Visibility = Visibility.Collapsed;
            CollapseOverlayIfIdle();
        }

        private void SpawnRipple(double cx, double cy, Color color)
        {
            var ring = new Ellipse
            {
                Width = 18,
                Height = 18,
                Stroke = FrozenBrush(color),
                StrokeThickness = 2.5,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new ScaleTransform(0.5, 0.5)
            };
            Canvas.SetLeft(ring, cx - 9);
            Canvas.SetTop(ring, cy - 9);
            cursorCanvas.Children.Add(ring);
            activeRipples++;

            var scaleAnim = new DoubleAnimation(0.5, 2.8, TimeSpan.FromMilliseconds(420))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };
            var fadeAnim = new DoubleAnimation(1.0, 0.0, TimeSpan.FromMilliseconds(420));
            fadeAnim.Completed += delegate
            {
                cursorCanvas.Children.Remove(ring);
                if (activeRipples > 0) activeRipples--;
                CollapseOverlayIfIdle();
            };

            ((ScaleTransform)ring.RenderTransform).BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
            ((ScaleTransform)ring.RenderTransform).BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
            ring.BeginAnimation(OpacityProperty, fadeAnim);
        }

        internal void ApplyDrawCommand(CaptureGeometry geometry, DrawCommand cmd)
        {
            if (cmd == null) return;
            string kind = (cmd.Kind ?? "").Trim().ToLowerInvariant();
            if (kind == "clear")
            {
                ClearAnnotations();
                return;
            }
            if (geometry == null) return;
            EnsureOverlayVisible();
            SyncToPrimaryMonitor();

            Color accent = ResolveColor(cmd.ColorName);
            var group = new Canvas { Opacity = 0.0 };
            bool added = false;

            if (kind == "box" || kind == "rect" || kind == "highlight")
            {
                added = AddBox(group, geometry, cmd, accent);
            }
            else if (kind == "circle" || kind == "oval" || kind == "ellipse")
            {
                added = AddCircle(group, geometry, cmd, accent);
            }
            else if (kind == "arrow")
            {
                added = AddArrow(group, geometry, cmd, accent);
            }
            else if (kind == "line" || kind == "underline")
            {
                added = AddLine(group, geometry, cmd, accent);
            }
            else if (kind == "text" || kind == "note" || kind == "label")
            {
                added = AddTextCard(group, geometry, cmd, accent);
            }

            if (!added)
            {
                CollapseOverlayIfIdle();
                return;
            }

            drawCanvas.Children.Add(group);
            group.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(160)));

            if (cmd.TtlMs > 0)
            {
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Max(1500, Math.Min(120000, cmd.TtlMs))) };
                timer.Tick += delegate
                {
                    timer.Stop();
                    var fadeOut = new DoubleAnimation(group.Opacity, 0.0, TimeSpan.FromMilliseconds(280));
                    fadeOut.Completed += delegate
                    {
                        drawCanvas.Children.Remove(group);
                        CollapseOverlayIfIdle();
                    };
                    group.BeginAnimation(OpacityProperty, fadeOut);
                };
                timer.Start();
            }
        }

        private bool AddBox(Canvas group, CaptureGeometry geometry, DrawCommand cmd, Color accent)
        {
            double w = ScaleW(geometry, cmd.W > 0 ? cmd.W : 120);
            double h = ScaleH(geometry, cmd.H > 0 ? cmd.H : 48);
            w = Math.Max(36, Math.Min(Width * 0.85, w));
            h = Math.Max(28, Math.Min(Height * 0.85, h));

            Point c = ToDip(geometry, cmd.X, cmd.Y);
            double left = Math.Max(4, Math.Min(Width - w - 4, c.X - w / 2.0));
            double top = Math.Max(4, Math.Min(Height - h - 4, c.Y - h / 2.0));

            var accentBrush = new SolidColorBrush(accent);
            var rect = new Border
            {
                Width = w,
                Height = h,
                CornerRadius = new CornerRadius(10),
                BorderBrush = accentBrush,
                BorderThickness = new Thickness(3),
                Background = new SolidColorBrush(Color.FromArgb(30, accent.R, accent.G, accent.B)),
                Effect = MakeGlow(accent, 14)
            };
            Canvas.SetLeft(rect, left);
            Canvas.SetTop(rect, top);
            group.Children.Add(rect);

            if (!string.IsNullOrWhiteSpace(cmd.Text))
            {
                double pillTop = top >= 38 ? top - 32 : top + h + 6;
                AddLabelPill(group, left, pillTop, cmd.Text, accent);
            }
            return true;
        }

        private bool AddCircle(Canvas group, CaptureGeometry geometry, DrawCommand cmd, Color accent)
        {
            double rx = ScaleW(geometry, cmd.R > 0 ? cmd.R : (cmd.W > 0 ? cmd.W / 2 : 38));
            double ry = ScaleH(geometry, cmd.R > 0 ? cmd.R : (cmd.H > 0 ? cmd.H / 2 : 38));
            rx = Math.Max(20, Math.Min(Width * 0.4, rx));
            ry = Math.Max(20, Math.Min(Height * 0.4, ry));

            Point c = ToDip(geometry, cmd.X, cmd.Y);
            double left = Math.Max(4, Math.Min(Width - rx * 2 - 4, c.X - rx));
            double top = Math.Max(4, Math.Min(Height - ry * 2 - 4, c.Y - ry));

            var ell = new Ellipse
            {
                Width = rx * 2,
                Height = ry * 2,
                Stroke = new SolidColorBrush(accent),
                StrokeThickness = 3.2,
                Fill = new SolidColorBrush(Color.FromArgb(26, accent.R, accent.G, accent.B)),
                Effect = MakeGlow(accent, 14)
            };
            Canvas.SetLeft(ell, left);
            Canvas.SetTop(ell, top);
            group.Children.Add(ell);

            if (!string.IsNullOrWhiteSpace(cmd.Text))
            {
                double pillTop = top >= 38 ? top - 32 : top + ry * 2 + 6;
                AddLabelPill(group, Math.Max(8, c.X - 60), pillTop, cmd.Text, accent);
            }
            return true;
        }

        private bool AddArrow(Canvas group, CaptureGeometry geometry, DrawCommand cmd, Color accent)
        {
            Point p1 = ToDip(geometry, cmd.X1, cmd.Y1);
            Point p2 = ToDip(geometry, cmd.X2 != 0 || cmd.Y2 != 0 ? cmd.X2 : cmd.X, cmd.X2 != 0 || cmd.Y2 != 0 ? cmd.Y2 : cmd.Y);
            double dx = p2.X - p1.X;
            double dy = p2.Y - p1.Y;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 6)
            {
                p1 = new Point(Math.Max(12, p2.X - 110), Math.Max(12, p2.Y - 70));
                dx = p2.X - p1.X;
                dy = p2.Y - p1.Y;
                len = Math.Sqrt(dx * dx + dy * dy);
            }

            double ux = dx / len;
            double uy = dy / len;
            double headLen = 18;
            double headW = 9;
            var shaftEnd = new Point(p2.X - ux * (headLen - 3), p2.Y - uy * (headLen - 3));
            var accentBrush = new SolidColorBrush(accent);

            var line = new Line
            {
                X1 = p1.X,
                Y1 = p1.Y,
                X2 = shaftEnd.X,
                Y2 = shaftEnd.Y,
                Stroke = accentBrush,
                StrokeThickness = 3.5,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Effect = MakeGlow(accent, 12)
            };
            group.Children.Add(line);

            var leftWing = new Point(p2.X - ux * headLen - uy * headW, p2.Y - uy * headLen + ux * headW);
            var rightWing = new Point(p2.X - ux * headLen + uy * headW, p2.Y - uy * headLen - ux * headW);
            var head = new Polygon
            {
                Points = new PointCollection(new[] { p2, leftWing, rightWing }),
                Fill = accentBrush,
                Effect = MakeGlow(accent, 12)
            };
            group.Children.Add(head);

            if (!string.IsNullOrWhiteSpace(cmd.Text))
            {
                AddLabelPill(group, Math.Max(8, p1.X - 20), Math.Max(8, p1.Y - 30), cmd.Text, accent);
            }
            return true;
        }

        private bool AddLine(Canvas group, CaptureGeometry geometry, DrawCommand cmd, Color accent)
        {
            var pts = new PointCollection();
            if (cmd.Points != null && cmd.Points.Count >= 2)
            {
                for (int i = 0; i < cmd.Points.Count; i++)
                    pts.Add(ToDip(geometry, cmd.Points[i].X, cmd.Points[i].Y));
            }
            else
            {
                pts.Add(ToDip(geometry, cmd.X1, cmd.Y1));
                pts.Add(ToDip(geometry, cmd.X2, cmd.Y2));
            }
            if (pts.Count < 2) return false;

            var poly = new Polyline
            {
                Points = pts,
                Stroke = new SolidColorBrush(accent),
                StrokeThickness = 3.5,
                StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Effect = MakeGlow(accent, 10)
            };
            group.Children.Add(poly);

            if (!string.IsNullOrWhiteSpace(cmd.Text))
                AddLabelPill(group, pts[0].X, Math.Max(8, pts[0].Y - 30), cmd.Text, accent);
            return true;
        }

        private bool AddTextCard(Canvas group, CaptureGeometry geometry, DrawCommand cmd, Color accent)
        {
            if (string.IsNullOrWhiteSpace(cmd.Text)) return false;
            Point pt = ToDip(geometry, cmd.X, cmd.Y);

            var strip = new Border
            {
                Width = 4,
                Background = new SolidColorBrush(accent),
                CornerRadius = new CornerRadius(2, 0, 0, 2)
            };
            var textBlock = new TextBlock
            {
                Text = cmd.Text,
                Foreground = new SolidColorBrush(Color.FromRgb(242, 246, 252)),
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 13.5,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 340,
                Margin = new Thickness(10, 7, 12, 7)
            };
            var dock = new DockPanel();
            DockPanel.SetDock(strip, Dock.Left);
            dock.Children.Add(strip);
            dock.Children.Add(textBlock);

            var card = new Border
            {
                CornerRadius = new CornerRadius(9),
                Background = FrozenBrush(Color.FromArgb(236, 13, 18, 29)),
                BorderBrush = FrozenBrush(Color.FromArgb(180, accent.R, accent.G, accent.B)),
                BorderThickness = new Thickness(1.2),
                Child = dock,
                Effect = DeviceProfile.ShouldUseHardwareEffects(DeviceProfile.Current.GpuTier) ? SharedCardShadow : null
            };

            double left = Math.Max(12, Math.Min(Width - 368, pt.X));
            double top = Math.Max(12, Math.Min(Height - 140, pt.Y));
            Canvas.SetLeft(card, left);
            Canvas.SetTop(card, top);
            group.Children.Add(card);
            return true;
        }

        private void AddLabelPill(Canvas group, double left, double top, string text, Color accent)
        {
            var pill = new Border
            {
                CornerRadius = new CornerRadius(7),
                Background = new SolidColorBrush(Color.FromArgb(236, 13, 18, 29)),
                BorderBrush = new SolidColorBrush(accent),
                BorderThickness = new Thickness(1.3),
                Padding = new Thickness(8, 3, 8, 3),
                Child = new TextBlock
                {
                    Text = text,
                    Foreground = Brushes.White,
                    FontFamily = new FontFamily("Segoe UI Semibold"),
                    FontSize = 12,
                    MaxWidth = 320,
                    TextTrimming = TextTrimming.CharacterEllipsis
                }
            };
            Canvas.SetLeft(pill, Math.Max(6, Math.Min(Width - 280, left)));
            Canvas.SetTop(pill, Math.Max(6, Math.Min(Height - 90, top)));
            group.Children.Add(pill);
        }

        private static DropShadowEffect MakeGlow(Color color, double radius)
        {
            if (!DeviceProfile.ShouldUseHardwareEffects(DeviceProfile.Current.GpuTier))
                return null;
            return CreateFrozenEffect(color, radius, 0, 0.85);
        }

        private static Point ToDip(CaptureGeometry geometry, int normX, int normY)
        {
            System.Drawing.Point phys = geometry.NormalizedToPhysicalScreen(normX, normY);
            double x = (phys.X - geometry.ScreenPixels.Left) / geometry.DipScaleX;
            double y = (phys.Y - geometry.ScreenPixels.Top) / geometry.DipScaleY;
            return new Point(x, y);
        }

        private static double ScaleW(CaptureGeometry geometry, int normW)
        {
            return ((normW / 1000.0) * geometry.ScreenPixels.Width) / geometry.DipScaleX;
        }

        private static double ScaleH(CaptureGeometry geometry, int normH)
        {
            return ((normH / 1000.0) * geometry.ScreenPixels.Height) / geometry.DipScaleY;
        }

        internal static Color ResolveColor(string name)
        {
            string n = (name ?? "cyan").Trim().ToLowerInvariant();
            if (n.StartsWith("#") && n.Length == 7)
            {
                try { return (Color)ColorConverter.ConvertFromString(n); }
                catch { }
            }
            switch (n)
            {
                case "green":
                case "lime": return Color.FromRgb(52, 211, 153);
                case "red":
                case "coral":
                case "orange": return Color.FromRgb(255, 107, 74);
                case "yellow":
                case "amber": return Color.FromRgb(250, 204, 21);
                case "purple":
                case "violet": return Color.FromRgb(167, 139, 250);
                case "white": return Color.FromRgb(245, 248, 255);
                default: return Color.FromRgb(56, 217, 255);
            }
        }

        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hwnd, int idx);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hwnd, int idx, int val);
    }
}
