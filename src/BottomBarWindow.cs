using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace ScreenAssistant
{
    internal sealed class BottomBarWindow : Window
    {
        private const int WM_HOTKEY = 0x0312;
        private const int HOTKEY_TOGGLE_MIC = 9002;
        private const uint MOD_CONTROL = 0x0002;
        private const uint MOD_SHIFT = 0x0004;
        private const uint VK_SPACE = 0x20;

        private readonly string appDir;
        private readonly AppConfig config;
        private readonly OverlayWindow overlay;
        private readonly WhisperServerHost whisper;
        private readonly MicrophoneVad mic = new MicrophoneVad();
        private readonly AgentOrchestrator orchestrator;

        // Apple Liquid Glass Palette Tokens (frosted white translucent glass + dark ink)
        private static readonly SolidColorBrush InkPrimary = BrushOf(17, 24, 39, 255);      // #111827
        private static readonly SolidColorBrush InkSecondary = BrushOf(71, 85, 105, 255);   // #475569
        private static readonly SolidColorBrush InkMuted = BrushOf(100, 116, 139, 255);     // #64748B
        private static readonly SolidColorBrush GlassTrackBg = BrushOf(15, 23, 42, 20);     // #140F172A
        private static readonly SolidColorBrush GlassInputBg = BrushOf(255, 255, 255, 178); // soft white frosted field
        private static readonly SolidColorBrush GlassInputHover = BrushOf(255, 255, 255, 215);
        private static readonly SolidColorBrush GlassRimSubtle = BrushOf(15, 23, 42, 34);   // crisp subtle rim
        private static readonly SolidColorBrush GlassRimWhite = BrushOf(255, 255, 255, 225);
        private static readonly SolidColorBrush GlassBtnFill = BrushOf(255, 255, 255, 145);
        private static readonly SolidColorBrush GlassBtnHover = BrushOf(255, 255, 255, 210);
        private static readonly SolidColorBrush AppleBlue = BrushOf(10, 132, 255, 255);     // #0A84FF
        private static readonly SolidColorBrush AppleRuby = BrushOf(255, 59, 48, 255);      // #FF3B30
        private static readonly SolidColorBrush AppleRubySoft = BrushOf(255, 59, 48, 52);   // soft ruby glass
        private static readonly SolidColorBrush AppleRubyActive = BrushOf(255, 59, 48, 225);
        private static readonly SolidColorBrush AppleGreen = BrushOf(16, 185, 129, 255);    // #10B981
        private static readonly SolidColorBrush AppleAmber = BrushOf(217, 119, 6, 255);     // #D97706
        private static readonly SolidColorBrush AppleAmberSoft = BrushOf(245, 158, 11, 42);
        private static readonly SolidColorBrush AppleBlueSoft = BrushOf(10, 132, 255, 36);
        private static readonly SolidColorBrush AppleGreenSoft = BrushOf(16, 185, 129, 36);

        // Unified typography tokens for Apple Liquid Glass Settings tiles
        private static readonly FontFamily UiFont = new FontFamily("Segoe UI Variable Text, Segoe UI");
        private const double TileFontSize = 12.0;
        private const double LabelFontSize = 11.5;

        // UI elements
        private StackPanel rootStackPanel;
        private Border settingsCard;
        private Grid settingsBackdropClip;
        private Image settingsBackdropImg;
        private Border settingsFrostVeil;
        private ScrollViewer settingsScroller;
        private TranslateTransform settingsSlide;
        private ScaleTransform settingsScale;
        private bool settingsOpen;
        private int activeSettingsTab;
        private Button btnTabApi, btnTabVoice, btnTabControl;
        private StackPanel settingsTabApi, settingsTabVoice, settingsTabControl;
        private ulong lastSettingsBackdropHash;

        private Border subtitleBubble;
        private Grid subBackdropClip;
        private Image subBackdropImg;
        private Border subFrostVeil;
        private TranslateTransform subtitleSlide;
        private TextBlock txtSubtitle;
        private TextBlock txtStatusMini;
        private Button btnClearSub;
        private Border approvalBar;
        private TextBlock txtApprovalInfo;
        private Button btnApprove, btnReject;

        private Border pillBorder;
        private Grid pillBackdropClip;
        private Image pillBackdropImg;
        private Border pillFrostVeil;
        private Ellipse liveDot;
        private TextBox txtPrompt;
        private TextBlock txtPlaceholder;

        // Live frosted-glass backdrop sampler state
        private DispatcherTimer backdropTimer;
        private ulong lastPillBackdropHash;
        private ulong lastSubBackdropHash;
        private int backdropInFlight;
        private int backdropStaticStreak;
        private bool isLightBackdrop;
        private DateTime lastDragBackdropUtc = DateTime.MinValue;
        private bool backdropSuspendedForPreview;

        // Cached frozen icons & hardware-aware shadow singletons
        private static readonly object IconCacheGate = new object();
        private static readonly Dictionary<string, BitmapImage> IconCache = new Dictionary<string, BitmapImage>(StringComparer.OrdinalIgnoreCase);
        private static readonly DropShadowEffect SharedPillShadow = CreateFrozenShadow(Color.FromRgb(15, 23, 42), 24, 7, 0.22);
        private static readonly DropShadowEffect SharedSubShadow = CreateFrozenShadow(Color.FromRgb(15, 23, 42), 22, 6, 0.20);
        private static readonly DropShadowEffect SharedCardShadow = CreateFrozenShadow(Color.FromRgb(15, 23, 42), 30, 8, 0.24);
        private static readonly DropShadowEffect SharedApprovalShadow = CreateFrozenShadow(Color.FromRgb(15, 23, 42), 24, 6, 0.20);
        private static readonly DropShadowEffect SharedLegibilityStrong = CreateFrozenShadow(Color.FromRgb(10, 16, 28), 4, 0.8, 0.45);
        private static readonly DropShadowEffect SharedLegibilitySoft = CreateFrozenShadow(Color.FromRgb(10, 16, 28), 4, 0.8, 0.35);
        private static readonly DropShadowEffect SharedLegibilityHalo = CreateFrozenShadow(Color.FromRgb(8, 14, 26), 4, 0.0, 0.55);
        private static readonly DropShadowEffect SharedLensShadow = CreateFrozenShadow(Color.FromRgb(15, 23, 42), 10, 2.0, 0.22);
        private static readonly SolidColorBrush SharedTrackFillDark = BrushOf(10, 16, 30, 42);
        private static readonly SolidColorBrush SharedTrackFillLight = BrushOf(15, 23, 42, 22);
        private static readonly LinearGradientBrush SharedTrackBorderDark = MakeModeTrackBorder(false);
        private static readonly LinearGradientBrush SharedTrackBorderLight = MakeModeTrackBorder(true);
        private static readonly RadialGradientBrush SharedLensDomeDark = MakeLensDomeBrush(false);
        private static readonly RadialGradientBrush SharedLensDomeLight = MakeLensDomeBrush(true);
        private static readonly RadialGradientBrush SharedLensCausticFlashDark = MakeLensCausticBrush(false, false);
        private static readonly RadialGradientBrush SharedLensCausticWorkDark = MakeLensCausticBrush(true, false);
        private static readonly RadialGradientBrush SharedLensCausticFlashLight = MakeLensCausticBrush(false, true);
        private static readonly RadialGradientBrush SharedLensCausticWorkLight = MakeLensCausticBrush(true, true);
        private static readonly LinearGradientBrush SharedLensInnerBevelDark = MakeLensInnerBevel(false);
        private static readonly LinearGradientBrush SharedLensInnerBevelLight = MakeLensInnerBevel(true);
        private static readonly LinearGradientBrush SharedLensFillFlashDark = MakeModeLensFill(false, false);
        private static readonly LinearGradientBrush SharedLensFillWorkDark = MakeModeLensFill(true, false);
        private static readonly LinearGradientBrush SharedLensFillFlashLight = MakeModeLensFill(false, true);
        private static readonly LinearGradientBrush SharedLensFillWorkLight = MakeModeLensFill(true, true);
        private static readonly LinearGradientBrush SharedLensBorderFlashDark = MakeModeLensBorder(false, false);
        private static readonly LinearGradientBrush SharedLensBorderWorkDark = MakeModeLensBorder(true, false);
        private static readonly LinearGradientBrush SharedLensBorderFlashLight = MakeModeLensBorder(false, true);
        private static readonly LinearGradientBrush SharedLensBorderWorkLight = MakeModeLensBorder(true, true);

        // Brand logo morph elements (dark smoked <-> iridescent prism)
        private FrameworkElement dragArea;
        private FrameworkElement logoHost;
        private ScaleTransform logoBreatheScale;
        private UIElement imgLogoDark;
        private UIElement imgLogoPrism;
        private ScaleTransform logoDarkScale;
        private ScaleTransform logoPrismScale;
        private bool logoHovered;
        private bool logoIsPrism;

        // Flash | Work concentric capsule + 60 FPS spring-driven optical Liquid Glass lens
        private const double ModeSlotWidth = 64.0;
        private const double ModeSlotHeight = 26.0;

        private Border modeSwitchBorder;
        private Border modeThumb;
        private Border modeLensDome;
        private Border modeLensCaustic;
        private Border modeLensInnerBevel;
        private TranslateTransform modeThumbTranslate;
        private ScaleTransform modeThumbScale;
        private Button btnModeFlash;
        private Button btnModeWork;
        private StackPanel flashContentPanel;
        private StackPanel workContentPanel;
        private ScaleTransform flashContentScale;
        private ScaleTransform workContentScale;
        private TextBlock lblModeFlash;
        private TextBlock lblModeWork;
        private UIElement imgModeFlash;
        private UIElement imgModeFlashActive;
        private UIElement imgModeWork;
        private UIElement imgModeWorkActive;
        private ScaleTransform flashDarkScale;
        private ScaleTransform flashActiveScale;
        private ScaleTransform workDarkScale;
        private ScaleTransform workActiveScale;
        private bool flashHovered;
        private bool workHovered;
        private bool flashPressed;
        private bool workPressed;
        private bool lastModeWasWork;
        private bool modeInitialized;

        // Frame-rate-independent spring state (detached to 0% CPU at rest)
        private double modeLensX;
        private double modeLensV;
        private double modeLensTargetX;
        private double modeFlashScaleCur = 1.12;
        private double modeWorkScaleCur = 0.94;
        private double modeFlashOpacityCur = 1.0;
        private double modeWorkOpacityCur = 0.60;
        private bool modeAnimAttached;
        private long modeAnimLastTicks;

        // Liquid glass Mic + conditional ruby Mute bud
        private Button btnMic;
        private ScaleTransform btnMicScale;
        private UIElement imgMicDark;
        private UIElement imgMicActive;
        private ScaleTransform micDarkScale;
        private ScaleTransform micActiveScale;
        private bool micVisualIsActive;

        private Border micMuteSlot;
        private Button btnMicMute;
        private ScaleTransform btnMicMuteScale;
        private TranslateTransform btnMicMuteSlide;
        private UIElement imgMicMute;
        private Path pathMicMuteWhite;
        private bool isMicMuted;

        // Settings gear <-> close X morph
        private Button btnSettings;
        private ScaleTransform btnSettingsScale;
        private UIElement imgSettingsGear;
        private UIElement imgSettingsClose;
        private RotateTransform gearRotate;
        private RotateTransform closeRotate;
        private ScaleTransform gearScale;
        private ScaleTransform closeScale;

        // Smooth 60 FPS equalizer ribbon
        private Border micWaveTrack;
        private Border micWaveFill;
        private double eqTargetNorm;
        private double eqCurrentNorm;
        private double eqMaxWidth;
        private long eqLastTicks;
        private bool eqRenderingAttached;
        private bool eqIsVoiceActive;

        // Settings controls
        private TextBlock lblSettingsTitle, lblPresets, lblBaseUrl, lblApiKey, lblModel, lblSmartModel;
        private TextBlock lblSafety, lblStt, lblSpeechLang, lblMouseIdle, lblCaptureW, lblVad;
        private TextBlock lblMicDevice, lblMemoryMode, lblVoiceMode;
        private Button btnPresetOpenAi, btnPresetOpenRouter, btnPresetGemini, btnPresetGroq, btnPresetLocal;
        private TextBox txtBaseUrl;
        private PasswordBox txtApiKey;
        private ComboBox cmbModel, cmbSmartModel;
        private Button btnFetchModels, btnLang, btnSaveSettings, btnCloseSettings, btnExitApp, btnClearMemory, btnClearLearning;
        private Button btnSafetyReview, btnSafetyAuto, btnSafetyTurbo;
        private CheckBox chkAllowControl, chkAllowWeb, chkZeroSteal;
        private ComboBox cmbSttProvider, cmbSpeechLang, cmbCaptureWidth, cmbMicDevice, cmbMemoryMode, cmbVoiceMode;
        private List<MicDeviceInfo> micDevices = new List<MicDeviceInfo>();
        private TextBox txtMouseIdle;
        private Slider sldVad;

        private TaskCompletionSource<bool> approvalWaiter;
        private DispatcherTimer subtitleHideTimer;
        private DispatcherTimer pttPollTimer;
        private bool pttWasDown;
        private DateTime wakeFollowUpUntilUtc = DateTime.MinValue;
        private readonly SemaphoreSlim sttGate = new SemaphoreSlim(1, 1);
        private readonly uint currentPid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        private int queuedUtterances;
        private bool liveSessionActive;
        private bool apiKeyDirty;
        private SafetyLevel pendingSafety;

        internal BottomBarWindow(string appDir)
        {
            this.appDir = appDir;
            overlay = new OverlayWindow(appDir);
            config = AppConfig.Load();
            pendingSafety = config.Safety;
            L10n.Language = config.UiLanguage;
            whisper = new WhisperServerHost(appDir);
            mic.VadThreshold = config.VadThreshold;
            mic.DeviceIndex = config.MicDeviceIndex;
            orchestrator = new AgentOrchestrator(config);

            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = true;
            Width = 660;
            Height = 710;

            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);

            try
            {
                string icoV5 = System.IO.Path.Combine(appDir, "dag-v5.ico");
                string icoFile = System.IO.File.Exists(icoV5) ? icoV5 : System.IO.Path.Combine(appDir, "dag.ico");
                if (System.IO.File.Exists(icoFile))
                    Icon = BitmapFrame.Create(new Uri(icoFile, UriKind.Absolute));
            }
            catch { }

            BuildResources();
            BuildUi();
            PositionBottomCenter();
            WireOrchestrator();
            ApplyLocalization();
            LoadConfigIntoUi();

            subtitleHideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(14) };
            subtitleHideTimer.Tick += delegate
            {
                subtitleHideTimer.Stop();
                if (!orchestrator.IsBusy && approvalBar.Visibility != Visibility.Visible)
                    HideSubtitleAnimated();
            };

            pttPollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(35) };
            pttPollTimer.Tick += delegate
            {
                if (!liveSessionActive || AppConfig.NormalizeVoiceMode(config.VoiceMode) != "ptt")
                {
                    pttPollTimer.Stop();
                    return;
                }
                if (isMicMuted) return;
                bool down = (GetAsyncKeyState(0xA5) & 0x8000) != 0; // VK_RMENU (Right Alt)
                if (down != pttWasDown)
                {
                    pttWasDown = down;
                    mic.SetPttPressed(down);
                    txtStatusMini.Text = down ? L10n.T("StatusPttHolding") : L10n.T("StatusPttIdle");
                    pillBorder.BorderBrush = MakeLiquidGlassBorder(down ? Color.FromArgb(200, 16, 185, 129) : Color.FromArgb(190, 125, 211, 252));
                }
            };

            SourceInitialized += OnSourceInitialized;
            Loaded += OnLoaded;
            Closing += OnWindowClosing;
            LocationChanged += OnWindowLocationChanged;
            Deactivated += OnWindowDeactivated;
            StateChanged += OnWindowVisibilityOrStateChanged;
            IsVisibleChanged += OnWindowIsVisibleChanged;
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

            int initActiveMs, initIdleMs;
            DeviceProfile.ComputeBackdropPollIntervals(
                DeviceProfile.Current.GpuTier, DeviceProfile.Current.IsOnBattery(), out initActiveMs, out initIdleMs);
            backdropTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(initActiveMs) };
            backdropTimer.Tick += delegate
            {
                EnsureTopmostAboveTaskbar();
                RefreshFrostedBackdrops(false);
            };

            mic.LevelChanged += OnMicLevel;
            mic.SpeechStateChanged += OnMicSpeechState;
            mic.UtteranceCaptured += OnMicUtterance;
        }

        private void BuildResources()
        {
            // Light frosted glass control styles so there is zero default Win32 Aero gray chrome
            Resources.Add(typeof(ScrollBar), MakeGlassScrollBarStyle());
            Resources.Add(typeof(ComboBox), MakeGlassComboBoxStyle());
            Resources.Add(typeof(ComboBoxItem), MakeGlassComboBoxItemStyle());
            Resources.Add(typeof(CheckBox), MakeGlassCheckBoxStyle());
            Resources.Add(typeof(Slider), MakeGlassSliderStyle());
            Resources.Add(typeof(ToolTip), MakeGlassToolTipStyle());
        }

        private void PositionBottomCenter()
        {
            uint dpiX, dpiY;
            System.Drawing.Rectangle work = ScreenCapture.GetPrimaryWorkArea(out dpiX, out dpiY);
            double sx = dpiX / 96.0;
            double sy = dpiY / 96.0;
            double workLeft = work.Left / sx;
            double workTop = work.Top / sy;
            double workWidth = work.Width / sx;
            double workHeight = work.Height / sy;
            double workBottom = work.Bottom / sy;

            Width = Math.Min(660.0, Math.Max(512.0, workWidth - 16.0));
            Height = Math.Min(710.0, Math.Max(420.0, workHeight - 16.0));

            if (rootStackPanel != null)
                rootStackPanel.Width = Math.Min(620.0, Math.Max(492.0, Width - 24.0));
            if (settingsCard != null)
                settingsCard.Width = Math.Min(600.0, Math.Max(440.0, Width - 32.0));
            if (settingsScroller != null)
                settingsScroller.MaxHeight = Math.Max(200.0, Height - 190.0);

            Left = Math.Max(workLeft + 8.0, workLeft + (workWidth - Width) / 2.0);
            Top = Math.Max(workTop + 4.0, workBottom - Height - 10.0);
        }

        private void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(delegate
            {
                PositionBottomCenter();
                overlay.SyncToPrimaryMonitor();
                EnsureTopmostAboveTaskbar();
                backdropStaticStreak = 0;
                RefreshFrostedBackdrops(true);
            }));
        }

        private void OnWindowDeactivated(object sender, EventArgs e)
        {
            EnsureTopmostAboveTaskbar();
            Task followUp = Task.Delay(75).ContinueWith(delegate
            {
                try
                {
                    Dispatcher.BeginInvoke(new Action(EnsureTopmostAboveTaskbar));
                }
                catch { }
            });
            GC.KeepAlive(followUp);
        }

        private bool IsAnySettingsDropdownOpen()
        {
            return (cmbModel != null && cmbModel.IsDropDownOpen) ||
                   (cmbSmartModel != null && cmbSmartModel.IsDropDownOpen) ||
                   (cmbSttProvider != null && cmbSttProvider.IsDropDownOpen) ||
                   (cmbSpeechLang != null && cmbSpeechLang.IsDropDownOpen) ||
                   (cmbCaptureWidth != null && cmbCaptureWidth.IsDropDownOpen) ||
                   (cmbMicDevice != null && cmbMicDevice.IsDropDownOpen) ||
                   (cmbMemoryMode != null && cmbMemoryMode.IsDropDownOpen) ||
                   (cmbVoiceMode != null && cmbVoiceMode.IsDropDownOpen);
        }

        internal static bool ShouldReassertTopmost(bool isVisible, bool isMinimized, bool previewMode, bool dropdownOpen, bool foreignAbove)
        {
            return isVisible && !isMinimized && !previewMode && !dropdownOpen && foreignAbove;
        }

        private bool HasForeignWindowAbove(IntPtr hwnd)
        {
            IntPtr cur = GetWindow(hwnd, GW_HWNDPREV);
            int steps = 0;
            while (cur != IntPtr.Zero && steps < 16)
            {
                steps++;
                if (IsWindowVisible(cur))
                {
                    uint pid;
                    GetWindowThreadProcessId(cur, out pid);
                    if (pid != 0 && pid != currentPid)
                        return true;
                }
                cur = GetWindow(cur, GW_HWNDPREV);
            }
            return false;
        }

        private void EnsureTopmostAboveTaskbar()
        {
            if (backdropSuspendedForPreview || !IsVisible || WindowState == WindowState.Minimized || IsAnySettingsDropdownOpen())
                return;
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero)
                return;
            if (ShouldReassertTopmost(IsVisible, WindowState == WindowState.Minimized, backdropSuspendedForPreview, IsAnySettingsDropdownOpen(), HasForeignWindowAbove(hwnd)))
            {
                SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }
        }

        private void OnWindowVisibilityOrStateChanged(object sender, EventArgs e)
        {
            UpdateBackdropTimerState();
        }

        private void OnWindowIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            UpdateBackdropTimerState();
        }

        private void UpdateBackdropTimerState()
        {
            if (backdropTimer == null) return;
            if (backdropSuspendedForPreview || !IsVisible || WindowState == WindowState.Minimized)
            {
                backdropTimer.Stop();
            }
            else if (!backdropTimer.IsEnabled)
            {
                backdropStaticStreak = 0;
                backdropTimer.Start();
                RefreshFrostedBackdrops(true);
            }
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            ScreenCapture.ExcludeWindowFromCapture(hwnd);
            RegisterHotKey(hwnd, HOTKEY_TOGGLE_MIC, MOD_CONTROL | MOD_SHIFT, VK_SPACE);
            HwndSource src = HwndSource.FromHwnd(hwnd);
            if (src != null)
                src.AddHook(WndProc);
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_HOTKEY && wParam.ToInt32() == HOTKEY_TOGGLE_MIC)
            {
                handled = true;
                ToggleLiveSession();
            }
            return IntPtr.Zero;
        }

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            overlay.EnsureInitializedHidden();
            UpdateMicVisuals(false);
            UpdateWorkModeVisuals(false);
            ApplyAdaptiveGlassContrast(32.0, true);
            if (!backdropSuspendedForPreview)
            {
                EnsureTopmostAboveTaskbar();
                RefreshFrostedBackdrops(true);
                if (backdropTimer != null) backdropTimer.Start();
            }

            ApiClient.WarmupConnectionAsync(config.BaseUrl);

            bool isLocal = config.BaseUrl.StartsWith("http://localhost", StringComparison.OrdinalIgnoreCase) ||
                           config.BaseUrl.StartsWith("http://127.0.0.1", StringComparison.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(config.GetApiKey()) && !isLocal)
            {
                SetSettingsOpen(true, true);
                ShowSubtitle(L10n.T("StatusNeedKey"), false);
            }

            if (whisper.IsAvailable && config.SttProvider != "cloud")
            {
                string pref = ResolveWhisperPref(config.SttProvider);
                try { await whisper.EnsureStartedAsync(config.SpeechLanguage, pref, CancellationToken.None); }
                catch { }
            }
        }

        private static string ResolveWhisperPref(string sttProvider)
        {
            string s = AppConfig.NormalizeSttProvider(sttProvider);
            if (s == "local_base") return "base";
            if (s == "local_small") return "small";
            return "turbo";
        }

        private void OnWindowClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            if (backdropTimer != null) backdropTimer.Stop();
            DetachEqualizerLoop();
            DetachModeLensLoop();
            StopLiveSession(true);
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
                UnregisterHotKey(hwnd, HOTKEY_TOGGLE_MIC);
            mic.Dispose();
            orchestrator.Dispose();
            whisper.Dispose();
            try { overlay.Close(); } catch { }
        }

        private void WireOrchestrator()
        {
            orchestrator.OnStatus = msg =>
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    txtStatusMini.Text = msg ?? "";
                    if (!string.IsNullOrEmpty(msg) &&
                        (msg == L10n.T("StatusThinking") || msg.StartsWith("Ищу") || msg.StartsWith("Searching") ||
                         msg.StartsWith("Work") || msg.StartsWith("Планирую") || msg.StartsWith("Planning") ||
                         msg.StartsWith("Открываю") || msg.StartsWith("Opening") ||
                         msg.StartsWith("Приближаю") || msg.StartsWith("Zooming") ||
                         msg.StartsWith("Клик не сработал") || msg.StartsWith("No screen change") ||
                         msg.StartsWith("Проверяю") || msg.StartsWith("Verifying") ||
                         msg.StartsWith("Жду") || msg.StartsWith("Waiting") ||
                         msg == L10n.T("StatusWaitingIdle") || msg == L10n.T("StatusUserTookOver") ||
                         msg.StartsWith("API") || msg.StartsWith("Не ") || msg.StartsWith("Домен")))
                    {
                        ShowSubtitleBubbleAnimated();
                        subtitleHideTimer.Stop();
                        subtitleHideTimer.Start();
                    }
                }));
            };

            orchestrator.OnSubtitle = text =>
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    ShowSubtitle(text, true);
                }));
            };

            orchestrator.OnTimerAlert = alert =>
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    txtStatusMini.Text = alert ?? "";
                    ShowSubtitle(alert, false);
                }));
            };

            orchestrator.OnPendingFragment = frag =>
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    string prev = txtSubtitle.Text ?? "";
                    string line = "+ «" + frag + "»";
                    txtSubtitle.Text = string.IsNullOrEmpty(prev) ? line : (prev + "\n" + line);
                    ShowSubtitleBubbleAnimated();
                    subtitleHideTimer.Stop();
                }));
            };

            orchestrator.OnMemoryCountChanged = count =>
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (btnClearMemory != null)
                        btnClearMemory.Content = L10n.F("MemoryClear", count);
                }));
            };

            orchestrator.OnLearnedCountChanged = count =>
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (btnClearLearning != null)
                        btnClearLearning.Content = L10n.F("LearnClear", count);
                }));
            };

            orchestrator.OnDraw = (geom, cmd) =>
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    overlay.ApplyDrawCommand(geom, cmd);
                }));
            };

            orchestrator.OnAiCursor = (geom, x, y, tag, pulse) =>
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    overlay.ShowAiCursor(geom, x, y, tag, pulse);
                }));
            };

            orchestrator.OnHideAiCursor = () =>
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    overlay.HideAiCursor();
                }));
            };

            orchestrator.OnBusyChanged = busy =>
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    UpdateLiveDotVisual(busy);
                    UpdateLogoState(true);
                    UpdateLogoBreathing(busy);
                }));
            };

            orchestrator.OnWorkModeChanged = mode =>
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    UpdateWorkModeVisuals(true);
                }));
            };

            orchestrator.OnTurnMetrics = trace =>
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (liveSessionActive && AppConfig.NormalizeVoiceMode(config.VoiceMode) == "wake")
                        wakeFollowUpUntilUtc = DateTime.UtcNow.AddSeconds(12);
                    string badge = trace != null ? trace.FormatCompactBadge() : "";
                    if (!string.IsNullOrEmpty(badge))
                    {
                        string cur = txtStatusMini.Text ?? "";
                        txtStatusMini.Text = string.IsNullOrEmpty(cur) ? badge : (cur + "  ·  " + badge);
                    }
                }));
            };

            orchestrator.OnRequestApproval = (summary, isDangerous, token) =>
            {
                var tcs = new TaskCompletionSource<bool>();
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (token.IsCancellationRequested)
                    {
                        tcs.TrySetResult(false);
                        return;
                    }
                    approvalWaiter = tcs;
                    txtApprovalInfo.Text = summary;
                    approvalBar.BorderBrush = MakeLiquidGlassBorder(
                        isDangerous ? Color.FromArgb(215, 255, 59, 48) : Color.FromArgb(210, 10, 132, 255));
                    approvalBar.Visibility = Visibility.Visible;
                    AnimateOpacity(approvalBar, 1.0, 200, QuintOut(), null);
                    CancellationTokenRegistration reg = token.Register(delegate
                    {
                        Dispatcher.BeginInvoke(new Action(delegate { CompleteApproval(false); }));
                    });
                    tcs.Task.ContinueWith(_ => reg.Dispose());
                }));
                return tcs.Task;
            };
        }

        private void ShowSubtitleBubbleAnimated()
        {
            if (subtitleBubble.Visibility != Visibility.Visible)
            {
                subtitleBubble.Opacity = 0;
                subtitleSlide.Y = 8;
                subtitleBubble.Visibility = Visibility.Visible;
                AnimateOpacity(subtitleBubble, 1.0, 200, QuintOut(), null);
                AnimateDouble(subtitleSlide, TranslateTransform.YProperty, 0.0, 220, QuintOut(), null);
                if (!backdropSuspendedForPreview)
                {
                    backdropStaticStreak = 0;
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        RefreshFrostedBackdrops(true);
                    }), DispatcherPriority.Loaded);
                }
            }
            else if (subtitleBubble.Opacity < 0.99)
            {
                AnimateOpacity(subtitleBubble, 1.0, 140, CubicOut(), null);
                AnimateDouble(subtitleSlide, TranslateTransform.YProperty, 0.0, 160, CubicOut(), null);
            }
        }

        private void HideSubtitleAnimated()
        {
            if (subtitleBubble.Visibility != Visibility.Visible) return;
            AnimateDouble(subtitleSlide, TranslateTransform.YProperty, 6.0, 140, CubicOut(), null);
            AnimateOpacity(subtitleBubble, 0.0, 140, CubicOut(), delegate
            {
                if (subtitleBubble.Opacity <= 0.02)
                    subtitleBubble.Visibility = Visibility.Collapsed;
            });
        }

        private void ShowSubtitle(string text, bool autoHide)
        {
            ShowSubtitle(text, autoHide, true);
        }

        private void ShowSubtitle(string text, bool autoHide, bool animate)
        {
            if (string.IsNullOrWhiteSpace(text))
                return;
            txtSubtitle.Text = text;
            if (animate)
            {
                ShowSubtitleBubbleAnimated();
            }
            else
            {
                subtitleBubble.BeginAnimation(UIElement.OpacityProperty, null);
                subtitleSlide.BeginAnimation(TranslateTransform.YProperty, null);
                subtitleBubble.Opacity = 1.0;
                subtitleSlide.Y = 0.0;
                subtitleBubble.Visibility = Visibility.Visible;
            }
            subtitleHideTimer.Stop();
            if (autoHide)
                subtitleHideTimer.Start();
        }

        private void CompleteApproval(bool approved)
        {
            approvalBar.Visibility = Visibility.Collapsed;
            approvalBar.Opacity = 0;
            TaskCompletionSource<bool> waiter = approvalWaiter;
            approvalWaiter = null;
            if (waiter != null)
                waiter.TrySetResult(approved);
        }

        private void ToggleLiveSession()
        {
            if (liveSessionActive)
                StopLiveSession(false);
            else
                StartLiveSession();
        }

        private void ToggleMicMute()
        {
            if (!liveSessionActive) return;
            isMicMuted = !isMicMuted;
            mic.Muted = isMicMuted;
            if (isMicMuted)
            {
                eqTargetNorm = 0;
                eqCurrentNorm = 0;
                eqIsVoiceActive = false;
                micWaveFill.Width = 0;
                DetachEqualizerLoop();
                txtStatusMini.Text = L10n.T("StatusMicMuted");
                ShowSubtitle(L10n.T("StatusMicMuted"), true);
            }
            else
            {
                AttachEqualizerLoop();
                txtStatusMini.Text = GetIdleLiveStatusText();
            }
            UpdateMicVisuals(true);
        }

        private string GetIdleLiveStatusText()
        {
            if (isMicMuted) return L10n.T("StatusMicMuted");
            string mode = AppConfig.NormalizeVoiceMode(config.VoiceMode);
            if (mode == "ptt") return L10n.T("StatusPttIdle");
            if (mode == "wake") return L10n.T("StatusWakeIdle");
            return L10n.T("StatusLive");
        }

        private async void StartLiveSession()
        {
            bool useCloud = IsCloudSttActive();
            if (!useCloud && !whisper.IsAvailable)
            {
                ShowSubtitle(L10n.T("StatusWhisperMissing"), true);
                return;
            }

            liveSessionActive = true;
            isMicMuted = false;
            mic.Muted = false;
            string vMode = AppConfig.NormalizeVoiceMode(config.VoiceMode);
            mic.PushToTalkMode = (vMode == "ptt");
            pttWasDown = false;
            wakeFollowUpUntilUtc = DateTime.MinValue;
            orchestrator.StartScreenStream();
            UpdateMicVisuals(true);

            if (!useCloud)
            {
                txtStatusMini.Text = L10n.T("StatusWhisperLoading");
                string pref = ResolveWhisperPref(config.SttProvider);
                bool started = false;
                try { started = await whisper.EnsureStartedAsync(config.SpeechLanguage, pref, CancellationToken.None); }
                catch { }
                if (!liveSessionActive) return;
                if (!started)
                {
                    liveSessionActive = false;
                    mic.PushToTalkMode = false;
                    orchestrator.StopScreenStream();
                    UpdateMicVisuals(true);
                    ShowSubtitle(L10n.T("StatusWhisperMissing"), true);
                    return;
                }
            }

            if (!mic.StartContinuous())
            {
                liveSessionActive = false;
                mic.PushToTalkMode = false;
                orchestrator.StopScreenStream();
                UpdateMicVisuals(true);
                ShowSubtitle(L10n.T("StatusMicError"), true);
                return;
            }

            if (vMode == "ptt")
                pttPollTimer.Start();
            else
                pttPollTimer.Stop();

            AttachEqualizerLoop();
            txtStatusMini.Text = GetIdleLiveStatusText();
            UpdateMicVisuals(true);
        }

        private bool IsCloudSttActive()
        {
            if (!string.Equals(config.SttProvider, "cloud", StringComparison.OrdinalIgnoreCase))
                return false;
            if (string.IsNullOrWhiteSpace(config.GetApiKey()))
                return false;
            string url = config.BaseUrl ?? "";
            return !url.StartsWith("http://localhost", StringComparison.OrdinalIgnoreCase) &&
                   !url.StartsWith("http://127.0.0.1", StringComparison.OrdinalIgnoreCase);
        }

        private void StopLiveSession(bool shuttingDown)
        {
            liveSessionActive = false;
            isMicMuted = false;
            mic.Muted = false;
            if (pttPollTimer != null) pttPollTimer.Stop();
            pttWasDown = false;
            wakeFollowUpUntilUtc = DateTime.MinValue;
            mic.PushToTalkMode = false;
            mic.Stop();
            orchestrator.CancelCurrent();
            orchestrator.StopScreenStream();
            CompleteApproval(false);
            overlay.ClearAll();
            DetachEqualizerLoop();

            if (!shuttingDown)
            {
                eqTargetNorm = 0;
                eqCurrentNorm = 0;
                micWaveFill.Width = 0;
                txtStatusMini.Text = L10n.T("StatusOff");
                UpdateMicVisuals(true);
            }
        }

        private void UpdateLiveDotVisual(bool busy)
        {
            if (liveDot == null) return;
            if (busy)
                liveDot.Fill = AppleBlue;
            else if (liveSessionActive && isMicMuted)
                liveDot.Fill = AppleRuby;
            else if (liveSessionActive)
                liveDot.Fill = AppleGreen;
            else
                liveDot.Fill = BrushOf(148, 163, 184, 210);
        }

        private void UpdateLogoState(bool animate)
        {
            bool wantPrism = logoHovered || liveSessionActive || (orchestrator != null && orchestrator.IsBusy);
            if (wantPrism == logoIsPrism && animate) return;
            logoIsPrism = wantPrism;
            if (imgLogoDark == null || imgLogoPrism == null) return;

            if (wantPrism)
            {
                AnimateLiquidSwap(
                    (FrameworkElement)imgLogoDark, (FrameworkElement)imgLogoPrism,
                    null, null,
                    logoDarkScale, logoPrismScale,
                    0.0, 280, animate);
            }
            else
            {
                AnimateLiquidSwap(
                    (FrameworkElement)imgLogoPrism, (FrameworkElement)imgLogoDark,
                    null, null,
                    logoPrismScale, logoDarkScale,
                    0.0, 260, animate);
            }
        }

        private void UpdateLogoBreathing(bool busy)
        {
            if (logoBreatheScale == null) return;
            if (busy)
            {
                var breathe = new DoubleAnimation(1.0, 1.07, new Duration(TimeSpan.FromMilliseconds(900)))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                };
                logoBreatheScale.BeginAnimation(ScaleTransform.ScaleXProperty, breathe, HandoffBehavior.SnapshotAndReplace);
                logoBreatheScale.BeginAnimation(ScaleTransform.ScaleYProperty, breathe, HandoffBehavior.SnapshotAndReplace);
            }
            else
            {
                AnimateDouble(logoBreatheScale, ScaleTransform.ScaleXProperty, 1.0, 180, CubicOut(), null);
                AnimateDouble(logoBreatheScale, ScaleTransform.ScaleYProperty, 1.0, 180, CubicOut(), null);
            }
        }

        private void UpdateMicVisuals(bool animate)
        {
            if (btnMic == null || imgMicDark == null || imgMicActive == null) return;

            bool isWork = AppConfig.NormalizeWorkMode(config.WorkMode) == "work";

            if (liveSessionActive)
            {
                btnMic.ToolTip = L10n.T("MicOnTip");
                btnMic.Background = Brushes.Transparent;
                btnMic.BorderBrush = Brushes.Transparent;
                btnMic.BorderThickness = new Thickness(0);

                if (!micVisualIsActive || !animate)
                {
                    AnimateLiquidSwap(
                        (FrameworkElement)imgMicDark, (FrameworkElement)imgMicActive,
                        null, null,
                        micDarkScale, micActiveScale,
                        0.0, 260, animate);
                    micVisualIsActive = true;
                }

                // Dim prismatic mic slightly when muted while keeping ruby mute bud vivid
                double activeTargetOpacity = isMicMuted ? 0.48 : 1.0;
                if (animate)
                    AnimateOpacity(imgMicActive, activeTargetOpacity, 160, CubicOut(), null);
                else
                    imgMicActive.Opacity = activeTargetOpacity;

                if (pillBorder != null)
                {
                    pillBorder.BorderBrush = isMicMuted
                        ? BrushOf(255, 59, 48, 170)
                        : BrushOf(192, 132, 252, 155);
                }

                // Show ruby red mute bud beside active mic
                UpdateMuteBudVisual(true, animate);
            }
            else
            {
                btnMic.ToolTip = L10n.T("MicOffTip");
                btnMic.Background = Brushes.Transparent;
                btnMic.BorderBrush = Brushes.Transparent;
                btnMic.BorderThickness = new Thickness(0);

                if (micVisualIsActive || !animate)
                {
                    AnimateLiquidSwap(
                        (FrameworkElement)imgMicActive, (FrameworkElement)imgMicDark,
                        null, null,
                        micActiveScale, micDarkScale,
                        0.0, 220, animate);
                    micVisualIsActive = false;
                }

                if (pillBorder != null)
                {
                    pillBorder.BorderBrush = MakePillHairlineBorder(isWork);
                }

                // Hide ruby red mute bud cleanly with zero gap
                UpdateMuteBudVisual(false, animate);
            }

            UpdateLiveDotVisual(orchestrator != null && orchestrator.IsBusy);
            UpdateLogoState(animate);
        }

        private void UpdateMuteBudVisual(bool show, bool animate)
        {
            if (micMuteSlot == null || btnMicMute == null) return;

            btnMicMute.ToolTip = isMicMuted ? L10n.T("MicUnmuteTip") : L10n.T("MicMuteTip");
            if (isMicMuted)
            {
                btnMicMute.Background = BrushOf(255, 59, 48, 232);
                btnMicMute.BorderBrush = Brushes.Transparent;
                btnMicMute.BorderThickness = new Thickness(0);
                if (imgMicMute != null) imgMicMute.Opacity = 0.0;
                if (pathMicMuteWhite != null) pathMicMuteWhite.Opacity = 1.0;
            }
            else
            {
                btnMicMute.Background = Brushes.Transparent;
                btnMicMute.BorderBrush = Brushes.Transparent;
                btnMicMute.BorderThickness = new Thickness(0);
                if (imgMicMute != null) imgMicMute.Opacity = 1.0;
                if (pathMicMuteWhite != null) pathMicMuteWhite.Opacity = 0.0;
            }

            if (show)
            {
                micMuteSlot.IsHitTestVisible = true;
                if (animate)
                {
                    AnimateDouble(micMuteSlot, FrameworkElement.WidthProperty, 28.0, 240, QuintOut(), null);
                    AnimateOpacity(btnMicMute, 1.0, 200, QuintOut(), null);
                    AnimateDouble(btnMicMuteSlide, TranslateTransform.XProperty, 0.0, 240, QuintOut(), null);
                    AnimateDouble(btnMicMuteScale, ScaleTransform.ScaleXProperty, 1.0, 240, CrispPop(), null);
                    AnimateDouble(btnMicMuteScale, ScaleTransform.ScaleYProperty, 1.0, 240, CrispPop(), null);
                }
                else
                {
                    micMuteSlot.BeginAnimation(FrameworkElement.WidthProperty, null);
                    btnMicMute.BeginAnimation(UIElement.OpacityProperty, null);
                    btnMicMuteSlide.BeginAnimation(TranslateTransform.XProperty, null);
                    btnMicMuteScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                    btnMicMuteScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                    micMuteSlot.Width = 28.0;
                    btnMicMute.Opacity = 1.0;
                    btnMicMuteSlide.X = 0.0;
                    btnMicMuteScale.ScaleX = 1.0;
                    btnMicMuteScale.ScaleY = 1.0;
                }
            }
            else
            {
                micMuteSlot.IsHitTestVisible = false;
                if (animate)
                {
                    AnimateDouble(micMuteSlot, FrameworkElement.WidthProperty, 0.0, 160, CubicOut(), null);
                    AnimateOpacity(btnMicMute, 0.0, 130, CubicOut(), null);
                    AnimateDouble(btnMicMuteSlide, TranslateTransform.XProperty, -8.0, 150, CubicOut(), null);
                    AnimateDouble(btnMicMuteScale, ScaleTransform.ScaleXProperty, 0.72, 150, CubicOut(), null);
                    AnimateDouble(btnMicMuteScale, ScaleTransform.ScaleYProperty, 0.72, 150, CubicOut(), null);
                }
                else
                {
                    micMuteSlot.BeginAnimation(FrameworkElement.WidthProperty, null);
                    btnMicMute.BeginAnimation(UIElement.OpacityProperty, null);
                    btnMicMuteSlide.BeginAnimation(TranslateTransform.XProperty, null);
                    btnMicMuteScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                    btnMicMuteScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                    micMuteSlot.Width = 0.0;
                    btnMicMute.Opacity = 0.0;
                    btnMicMuteSlide.X = -8.0;
                    btnMicMuteScale.ScaleX = 0.72;
                    btnMicMuteScale.ScaleY = 0.72;
                }
            }
        }

        internal static void StepModeLensSpring(ref double x, ref double v, double targetX, double dt)
        {
            if (dt < 0.001) dt = 0.001;
            if (dt > 0.033) dt = 0.033;

            const double stiffness = 320.0;
            const double damping = 30.0;
            double h = dt * 0.5;
            for (int i = 0; i < 2; i++)
            {
                double a = (targetX - x) * stiffness - v * damping;
                v += a * h;
                x += v * h;
            }
            if (x < -3.0) { x = -3.0; if (v < 0.0) v = 0.0; }
            if (x > ModeSlotWidth + 3.0) { x = ModeSlotWidth + 3.0; if (v > 0.0) v = 0.0; }
        }

        private static double SmoothStep01(double t)
        {
            if (t < 0.0) return 0.0;
            if (t > 1.0) return 1.0;
            return t * t * (3.0 - 2.0 * t);
        }

        internal static void ComputeLensProximityVisuals(
            double lensX, bool flashHovered, bool workHovered, bool flashPressed, bool workPressed,
            out double flashScale, out double flashOpacity, out double workScale, out double workOpacity)
        {
            double sFlash = SmoothStep01(1.0 - Math.Abs(lensX - 0.0) / ModeSlotWidth);
            double sWork = SmoothStep01(1.0 - Math.Abs(lensX - ModeSlotWidth) / ModeSlotWidth);

            flashScale = 0.94 + 0.18 * sFlash;
            workScale = 0.94 + 0.18 * sWork;
            flashOpacity = 0.60 + 0.40 * sFlash;
            workOpacity = 0.60 + 0.40 * sWork;

            if (flashHovered)
            {
                flashScale += (1.0 - sFlash) * 0.05;
                flashOpacity += (1.0 - sFlash) * 0.24;
            }
            if (workHovered)
            {
                workScale += (1.0 - sWork) * 0.05;
                workOpacity += (1.0 - sWork) * 0.24;
            }

            if (flashPressed) flashScale *= 0.96;
            if (workPressed) workScale *= 0.96;
        }

        internal static void ComputeModeLensTargets(bool isWork, bool hovered, bool isFlashSlot, out double scale, out double opacity)
        {
            double fS, fO, wS, wO;
            ComputeLensProximityVisuals(
                isWork ? ModeSlotWidth : 0.0,
                hovered && isFlashSlot,
                hovered && !isFlashSlot,
                false, false,
                out fS, out fO, out wS, out wO);
            if (isFlashSlot) { scale = fS; opacity = fO; }
            else { scale = wS; opacity = wO; }
        }

        private void AttachModeLensLoop()
        {
            if (modeAnimAttached) return;
            modeAnimLastTicks = System.Diagnostics.Stopwatch.GetTimestamp();
            CompositionTarget.Rendering += OnModeLensRendering;
            modeAnimAttached = true;
        }

        private void DetachModeLensLoop()
        {
            if (!modeAnimAttached) return;
            CompositionTarget.Rendering -= OnModeLensRendering;
            modeAnimAttached = false;
        }

        private void ApplyModeLensTransforms()
        {
            if (modeThumbTranslate != null) modeThumbTranslate.X = modeLensX;
            if (modeThumbScale != null)
            {
                double speedNorm = Math.Min(1.0, Math.Abs(modeLensV) / 680.0);
                modeThumbScale.ScaleX = 1.0 + speedNorm * 0.13;
                modeThumbScale.ScaleY = 1.0 - speedNorm * 0.055;
            }
            if (flashContentScale != null)
            {
                flashContentScale.ScaleX = modeFlashScaleCur;
                flashContentScale.ScaleY = modeFlashScaleCur;
            }
            if (workContentScale != null)
            {
                workContentScale.ScaleX = modeWorkScaleCur;
                workContentScale.ScaleY = modeWorkScaleCur;
            }
            if (btnModeFlash != null) btnModeFlash.Opacity = modeFlashOpacityCur;
            if (btnModeWork != null) btnModeWork.Opacity = modeWorkOpacityCur;
        }

        private void OnModeLensRendering(object sender, EventArgs e)
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            double dt = (double)(now - modeAnimLastTicks) / System.Diagnostics.Stopwatch.Frequency;
            modeAnimLastTicks = now;
            if (dt < 0.001) dt = 0.016;
            if (dt > 0.033) dt = 0.033;

            StepModeLensSpring(ref modeLensX, ref modeLensV, modeLensTargetX, dt);

            double fTargetS, fTargetO, wTargetS, wTargetO;
            ComputeLensProximityVisuals(
                modeLensX, flashHovered, workHovered, flashPressed, workPressed,
                out fTargetS, out fTargetO, out wTargetS, out wTargetO);

            double alpha = 1.0 - Math.Exp(-24.0 * dt);
            modeFlashScaleCur += (fTargetS - modeFlashScaleCur) * alpha;
            modeWorkScaleCur += (wTargetS - modeWorkScaleCur) * alpha;
            modeFlashOpacityCur += (fTargetO - modeFlashOpacityCur) * alpha;
            modeWorkOpacityCur += (wTargetO - modeWorkOpacityCur) * alpha;

            ApplyModeLensTransforms();

            bool posSettled = Math.Abs(modeLensX - modeLensTargetX) < 0.04 && Math.Abs(modeLensV) < 0.15;
            bool visSettled = Math.Abs(modeFlashScaleCur - fTargetS) < 0.002 &&
                              Math.Abs(modeWorkScaleCur - wTargetS) < 0.002 &&
                              Math.Abs(modeFlashOpacityCur - fTargetO) < 0.002 &&
                              Math.Abs(modeWorkOpacityCur - wTargetO) < 0.002;
            if (posSettled && visSettled)
            {
                modeLensX = modeLensTargetX;
                modeLensV = 0.0;
                modeFlashScaleCur = fTargetS;
                modeWorkScaleCur = wTargetS;
                modeFlashOpacityCur = fTargetO;
                modeWorkOpacityCur = wTargetO;
                ApplyModeLensTransforms();
                DetachModeLensLoop();
            }
        }

        private void UpdateModeLensPaletteOnly()
        {
            if (modeThumb == null) return;
            bool isWork = AppConfig.NormalizeWorkMode(config.WorkMode) == "work";

            if (modeSwitchBorder != null)
            {
                modeSwitchBorder.Background = isLightBackdrop ? SharedTrackFillLight : SharedTrackFillDark;
                modeSwitchBorder.BorderBrush = isLightBackdrop ? SharedTrackBorderLight : SharedTrackBorderDark;
            }

            if (isLightBackdrop)
            {
                modeThumb.Background = isWork ? SharedLensFillWorkLight : SharedLensFillFlashLight;
                modeThumb.BorderBrush = isWork ? SharedLensBorderWorkLight : SharedLensBorderFlashLight;
                if (modeLensDome != null) modeLensDome.Background = SharedLensDomeLight;
                if (modeLensCaustic != null) modeLensCaustic.Background = isWork ? SharedLensCausticWorkLight : SharedLensCausticFlashLight;
                if (modeLensInnerBevel != null) modeLensInnerBevel.BorderBrush = SharedLensInnerBevelLight;
            }
            else
            {
                modeThumb.Background = isWork ? SharedLensFillWorkDark : SharedLensFillFlashDark;
                modeThumb.BorderBrush = isWork ? SharedLensBorderWorkDark : SharedLensBorderFlashDark;
                if (modeLensDome != null) modeLensDome.Background = SharedLensDomeDark;
                if (modeLensCaustic != null) modeLensCaustic.Background = isWork ? SharedLensCausticWorkDark : SharedLensCausticFlashDark;
                if (modeLensInnerBevel != null) modeLensInnerBevel.BorderBrush = SharedLensInnerBevelDark;
            }

            Brush activeText = isLightBackdrop ? (Brush)InkPrimary : Brushes.White;
            Brush inactiveText = isLightBackdrop ? (Brush)InkSecondary : BrushOf(241, 245, 249, 215);
            Effect activeHalo = isLightBackdrop ? null : MakeLegibilityHalo();

            if (lblModeFlash != null)
            {
                lblModeFlash.Foreground = isWork ? inactiveText : activeText;
                lblModeFlash.FontWeight = isWork ? FontWeights.Medium : FontWeights.SemiBold;
                lblModeFlash.Effect = isWork ? null : activeHalo;
            }
            if (lblModeWork != null)
            {
                lblModeWork.Foreground = isWork ? activeText : inactiveText;
                lblModeWork.FontWeight = isWork ? FontWeights.SemiBold : FontWeights.Medium;
                lblModeWork.Effect = isWork ? activeHalo : null;
            }

            if (!liveSessionActive && pillBorder != null)
            {
                pillBorder.BorderBrush = MakePillHairlineBorder(isWork);
            }
        }

        private void UpdateWorkModeVisuals(bool animate)
        {
            if (btnModeFlash == null || btnModeWork == null || modeThumb == null) return;
            bool isWork = AppConfig.NormalizeWorkMode(config.WorkMode) == "work";
            bool modeChanged = !modeInitialized || (isWork != lastModeWasWork);
            modeLensTargetX = isWork ? ModeSlotWidth : 0.0;

            UpdateModeLensPaletteOnly();

            if (animate && modeInitialized)
            {
                AttachModeLensLoop();
            }
            else
            {
                DetachModeLensLoop();
                modeLensX = modeLensTargetX;
                modeLensV = 0.0;
                ComputeLensProximityVisuals(
                    modeLensX, flashHovered, workHovered, flashPressed, workPressed,
                    out modeFlashScaleCur, out modeFlashOpacityCur, out modeWorkScaleCur, out modeWorkOpacityCur);
                ApplyModeLensTransforms();
            }

            // Liquid-morph smoked <-> iridescent 3D liquid-glass icons
            if ((modeChanged || !animate) &&
                imgModeFlash != null && imgModeFlashActive != null &&
                imgModeWork != null && imgModeWorkActive != null)
            {
                bool doIconAnim = animate && modeInitialized;
                if (isWork)
                {
                    AnimateLiquidSwap(
                        (FrameworkElement)imgModeFlashActive, (FrameworkElement)imgModeFlash,
                        null, null, flashActiveScale, flashDarkScale, 0.0, 240, doIconAnim);
                    AnimateLiquidSwap(
                        (FrameworkElement)imgModeWork, (FrameworkElement)imgModeWorkActive,
                        null, null, workDarkScale, workActiveScale, 0.0, 240, doIconAnim);
                }
                else
                {
                    AnimateLiquidSwap(
                        (FrameworkElement)imgModeFlash, (FrameworkElement)imgModeFlashActive,
                        null, null, flashDarkScale, flashActiveScale, 0.0, 240, doIconAnim);
                    AnimateLiquidSwap(
                        (FrameworkElement)imgModeWorkActive, (FrameworkElement)imgModeWork,
                        null, null, workActiveScale, workDarkScale, 0.0, 240, doIconAnim);
                }
            }

            lastModeWasWork = isWork;
            modeInitialized = true;
        }

        private void SetSettingsOpen(bool open, bool animate)
        {
            if (settingsCard == null) return;
            if (open == settingsOpen && animate) return;
            settingsOpen = open;

            if (open)
            {
                settingsCard.Visibility = Visibility.Visible;
                if (animate)
                {
                    settingsCard.Opacity = 0;
                    settingsSlide.Y = 14;
                    settingsScale.ScaleX = 0.985;
                    settingsScale.ScaleY = 0.985;
                    AnimateOpacity(settingsCard, 1.0, 220, QuintOut(), null);
                    AnimateDouble(settingsSlide, TranslateTransform.YProperty, 0.0, 240, QuintOut(), null);
                    AnimateDouble(settingsScale, ScaleTransform.ScaleXProperty, 1.0, 240, QuintOut(), null);
                    AnimateDouble(settingsScale, ScaleTransform.ScaleYProperty, 1.0, 240, QuintOut(), null);
                }
                else
                {
                    settingsCard.BeginAnimation(UIElement.OpacityProperty, null);
                    settingsSlide.BeginAnimation(TranslateTransform.YProperty, null);
                    settingsScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                    settingsScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                    settingsCard.Opacity = 1.0;
                    settingsSlide.Y = 0.0;
                    settingsScale.ScaleX = 1.0;
                    settingsScale.ScaleY = 1.0;
                }

                // Gear rotates +72 deg & liquid-melts into close X rotating -55 -> 0
                if (imgSettingsGear != null && imgSettingsClose != null)
                {
                    AnimateLiquidSwap(
                        (FrameworkElement)imgSettingsGear, (FrameworkElement)imgSettingsClose,
                        gearRotate, closeRotate,
                        gearScale, closeScale,
                        72.0, 260, animate);
                }

                if (!backdropSuspendedForPreview)
                {
                    backdropStaticStreak = 0;
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        RefreshFrostedBackdrops(true);
                    }), DispatcherPriority.Loaded);
                }
            }
            else
            {
                if (animate)
                {
                    AnimateOpacity(settingsCard, 0.0, 150, CubicOut(), delegate
                    {
                        if (!settingsOpen)
                            settingsCard.Visibility = Visibility.Collapsed;
                    });
                    AnimateDouble(settingsSlide, TranslateTransform.YProperty, 10.0, 150, CubicOut(), null);
                    AnimateDouble(settingsScale, ScaleTransform.ScaleXProperty, 0.985, 150, CubicOut(), null);
                    AnimateDouble(settingsScale, ScaleTransform.ScaleYProperty, 0.985, 150, CubicOut(), null);
                }
                else
                {
                    settingsCard.BeginAnimation(UIElement.OpacityProperty, null);
                    settingsSlide.BeginAnimation(TranslateTransform.YProperty, null);
                    settingsCard.Opacity = 0.0;
                    settingsSlide.Y = 10.0;
                    settingsCard.Visibility = Visibility.Collapsed;
                }

                // Close X rotates & liquid-melts back into Settings gear
                if (imgSettingsGear != null && imgSettingsClose != null)
                {
                    AnimateLiquidSwap(
                        (FrameworkElement)imgSettingsClose, (FrameworkElement)imgSettingsGear,
                        closeRotate, gearRotate,
                        closeScale, gearScale,
                        -72.0, 240, animate);
                }
            }
        }

        internal void ApplyWorkModeForPreview(string mode)
        {
            backdropSuspendedForPreview = true;
            if (backdropTimer != null) backdropTimer.Stop();
            string m = (mode ?? "").Trim().ToLowerInvariant();
            if (m == "light")
            {
                SetSettingsOpen(false, false);
                config.WorkMode = "flash";
                liveSessionActive = false;
                isMicMuted = false;
                UpdateWorkModeVisuals(false);
                UpdateMicVisuals(false);
                ShowSubtitle(L10n.T("StatusModeFlash"), false, false);
                return;
            }
            if (m == "demo_settings" || m == "demo_pill")
            {
                L10n.Language = "en";
                ApplyLocalization();
                if (txtBaseUrl != null) txtBaseUrl.Text = "https://openrouter.ai/api/v1";
                if (cmbModel != null) cmbModel.Text = "google/gemini-2.5-flash";
                if (cmbSmartModel != null) cmbSmartModel.Text = "anthropic/claude-sonnet-4";
                if (txtApiKey != null) txtApiKey.Password = "demo-masked-key-placeholder";
                if (btnClearMemory != null) btnClearMemory.Content = L10n.F("MemoryClear", 0);
                if (btnClearLearning != null) btnClearLearning.Content = L10n.F("LearnClear", 0);
                liveSessionActive = false;
                isMicMuted = false;
                UpdateMicVisuals(false);
                if (m == "demo_settings")
                {
                    config.WorkMode = "flash";
                    UpdateWorkModeVisuals(false);
                    SetSettingsOpen(true, false);
                    SwitchSettingsTab(0, false);
                    subtitleBubble.Visibility = Visibility.Collapsed;
                }
                else
                {
                    SetSettingsOpen(false, false);
                    config.WorkMode = "work";
                    UpdateWorkModeVisuals(false);
                    ShowSubtitle("Work mode: deep multi-step craft.", false, false);
                }
                return;
            }
            if (m == "settings" || m == "settings_api" || m == "settings_voice" || m == "settings_control" || m == "settings_light")
            {
                liveSessionActive = false;
                isMicMuted = false;
                UpdateMicVisuals(false);
                UpdateWorkModeVisuals(false);
                SetSettingsOpen(true, false);
                if (m == "settings_voice") SwitchSettingsTab(1, false);
                else if (m == "settings_control") SwitchSettingsTab(2, false);
                else SwitchSettingsTab(0, false);
                subtitleBubble.Visibility = Visibility.Collapsed;
                return;
            }
            if (m == "listening")
            {
                SetSettingsOpen(false, false);
                config.WorkMode = "flash";
                liveSessionActive = true;
                isMicMuted = false;
                UpdateWorkModeVisuals(false);
                UpdateMicVisuals(false);
                eqMaxWidth = 416;
                micWaveFill.Width = 165;
                ShowSubtitle(L10n.T("StatusLive"), false, false);
                return;
            }
            if (m == "muted")
            {
                SetSettingsOpen(false, false);
                config.WorkMode = "flash";
                liveSessionActive = true;
                isMicMuted = true;
                UpdateWorkModeVisuals(false);
                UpdateMicVisuals(false);
                micWaveFill.Width = 0;
                ShowSubtitle(L10n.T("StatusMicMuted"), false, false);
                return;
            }

            liveSessionActive = false;
            isMicMuted = false;
            config.WorkMode = AppConfig.NormalizeWorkMode(m);
            SetSettingsOpen(false, false);
            UpdateWorkModeVisuals(false);
            UpdateMicVisuals(false);
            ShowSubtitle(config.WorkMode == "work" ? L10n.T("StatusModeWork") : L10n.T("StatusModeFlash"), false, false);
        }

        // Smooth 60 FPS equalizer driven only while live & unmuted
        private void AttachEqualizerLoop()
        {
            if (eqRenderingAttached) return;
            eqLastTicks = System.Diagnostics.Stopwatch.GetTimestamp();
            CompositionTarget.Rendering += OnEqualizerRendering;
            eqRenderingAttached = true;
        }

        private void DetachEqualizerLoop()
        {
            if (!eqRenderingAttached) return;
            CompositionTarget.Rendering -= OnEqualizerRendering;
            eqRenderingAttached = false;
        }

        private void OnEqualizerRendering(object sender, EventArgs e)
        {
            if (!liveSessionActive || isMicMuted)
            {
                eqCurrentNorm = 0;
                micWaveFill.Width = 0;
                DetachEqualizerLoop();
                return;
            }

            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            double dt = (double)(now - eqLastTicks) / System.Diagnostics.Stopwatch.Frequency;
            eqLastTicks = now;
            if (dt <= 0 || dt > 0.1) dt = 0.016;

            double speed = eqTargetNorm > eqCurrentNorm ? 24.0 : 10.0;
            double alpha = 1.0 - Math.Exp(-speed * dt);
            eqCurrentNorm = eqCurrentNorm + (eqTargetNorm - eqCurrentNorm) * alpha;
            if (eqCurrentNorm < 0.003) eqCurrentNorm = 0.0;

            double maxW = micWaveTrack.ActualWidth > 0 ? micWaveTrack.ActualWidth : eqMaxWidth;
            if (maxW > 0)
            {
                micWaveFill.Width = maxW * eqCurrentNorm;
                micWaveFill.Opacity = eqIsVoiceActive ? 0.96 : 0.72;
            }
        }

        private void OnMicLevel(double rms)
        {
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (!liveSessionActive || isMicMuted)
                {
                    eqTargetNorm = 0;
                    eqIsVoiceActive = false;
                    return;
                }
                eqTargetNorm = Math.Min(1.0, rms / 0.06);
                eqIsVoiceActive = rms >= config.VadThreshold;
            }));
        }

        private void OnMicSpeechState(bool speaking)
        {
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (speaking && liveSessionActive && !isMicMuted)
                    txtStatusMini.Text = AppConfig.NormalizeVoiceMode(config.VoiceMode) == "ptt"
                        ? L10n.T("StatusPttHolding")
                        : L10n.T("StatusHearing");
            }));
        }

        private void OnMicUtterance(byte[] wavBytes)
        {
            if (isMicMuted || !liveSessionActive) return;

            int q = Interlocked.Increment(ref queuedUtterances);
            if (q > 2)
            {
                Interlocked.Decrement(ref queuedUtterances);
                return;
            }

            Dispatcher.BeginInvoke(new Action(async delegate
            {
                bool acquired = false;
                bool counted = true;
                string text = null;
                CapturedFrame preCaptured = null;
                long sttMs = 0;

                try
                {
                    if (!liveSessionActive || isMicMuted) return;

                    Task<CapturedFrame> captureTask = Task.Run(() =>
                    {
                        try { return orchestrator.SnapshotNow(); }
                        catch { return null; }
                    });

                    await sttGate.WaitAsync();
                    acquired = true;
                    if (!liveSessionActive || isMicMuted) return;

                    txtStatusMini.Text = L10n.T("StatusTranscribing");
                    System.Diagnostics.Stopwatch sttWatch = System.Diagnostics.Stopwatch.StartNew();

                    if (IsCloudSttActive())
                    {
                        text = await CloudTranscriber.TranscribeAsync(
                            config.BaseUrl, config.GetApiKey(), wavBytes, config.SpeechLanguage, CancellationToken.None);
                    }

                    if (text == null && whisper.IsAvailable)
                    {
                        string pref = ResolveWhisperPref(config.SttProvider);
                        string ctxPrompt = orchestrator.GetRecentSpeechContext();
                        try
                        {
                            text = await whisper.TranscribeWavAsync(wavBytes, config.SpeechLanguage, pref, ctxPrompt, CancellationToken.None);
                        }
                        catch { }
                    }
                    sttWatch.Stop();
                    sttMs = sttWatch.ElapsedMilliseconds;

                    try { preCaptured = await captureTask; } catch { }
                }
                finally
                {
                    if (acquired)
                    {
                        sttGate.Release();
                        acquired = false;
                    }
                    if (counted)
                    {
                        Interlocked.Decrement(ref queuedUtterances);
                        counted = false;
                    }
                }

                if (!liveSessionActive || isMicMuted) return;

                if (string.IsNullOrWhiteSpace(text))
                {
                    if (!orchestrator.IsBusy)
                        txtStatusMini.Text = GetIdleLiveStatusText();
                    return;
                }

                string norm = text.Trim().ToLowerInvariant().TrimEnd('.', '!', '?', ',', '…');
                if (approvalBar.Visibility == Visibility.Visible &&
                    (norm == "да" || norm == "выполняй" || norm == "ок" || norm == "окей" ||
                     norm == "yes" || norm == "run" || norm == "ok"))
                {
                    CompleteApproval(true);
                    return;
                }

                if (AgentOrchestrator.IsStopCommand(text))
                {
                    if (approvalBar.Visibility == Visibility.Visible)
                        CompleteApproval(false);
                    orchestrator.CancelCurrent();
                    overlay.ClearAnnotations();
                    wakeFollowUpUntilUtc = DateTime.UtcNow.AddSeconds(12);
                    txtStatusMini.Text = L10n.T("StatusStopped");
                    return;
                }

                if (norm == "очисти экран" || norm == "убери рисунки" || norm == "clear screen")
                {
                    overlay.ClearAnnotations();
                    txtStatusMini.Text = GetIdleLiveStatusText();
                    return;
                }

                if (AppConfig.NormalizeVoiceMode(config.VoiceMode) == "wake")
                {
                    bool inFollowUp = DateTime.UtcNow <= wakeFollowUpUntilUtc;
                    string stripped;
                    bool wokeByName;
                    if (!FastReflexRouter.TryStripWakeWord(text, inFollowUp, out stripped, out wokeByName))
                    {
                        txtStatusMini.Text = L10n.T("StatusWakeIgnored");
                        return;
                    }
                    wakeFollowUpUntilUtc = DateTime.UtcNow.AddSeconds(12);
                    if (string.IsNullOrWhiteSpace(stripped))
                    {
                        txtStatusMini.Text = L10n.T("StatusWakeListening");
                        ShowSubtitle(L10n.T("StatusWakeListening"), true);
                        return;
                    }
                    text = stripped;
                }

                if (!orchestrator.IsBusy)
                    ShowSubtitle("«" + text + "»", false);

                string finalText = text;
                CapturedFrame finalFrame = preCaptured;
                long finalSttMs = sttMs;
                Task dispatchTask = Task.Run(async () =>
                {
                    try
                    {
                        await orchestrator.SubmitVoiceFragmentAsync(
                            finalText, () => mic.IsCurrentlySpeaking, finalFrame, finalSttMs).ConfigureAwait(false);
                    }
                    catch { }
                });
                GC.KeepAlive(dispatchTask);
            }));
        }

        private async void SubmitTypedPrompt()
        {
            string prompt = (txtPrompt.Text ?? "").Trim();
            if (prompt.Length == 0) return;
            txtPrompt.Clear();
            ShowSubtitle("«" + prompt + "»", false);
            await orchestrator.RunGoalAsync(prompt, liveSessionActive);
        }

        private void BuildUi()
        {
            var rootStack = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Bottom,
                HorizontalAlignment = HorizontalAlignment.Center,
                Width = 620,
                Margin = new Thickness(0, 0, 0, 14)
            };
            rootStackPanel = rootStack;
            Content = rootStack;

            // 1. Upward frosted white Apple Liquid Glass settings drawer
            settingsCard = BuildSettingsCard();
            settingsCard.Visibility = Visibility.Collapsed;
            settingsSlide = new TranslateTransform(0, 0);
            settingsScale = new ScaleTransform(1.0, 1.0);
            var settingsTransforms = new TransformGroup();
            settingsTransforms.Children.Add(settingsScale);
            settingsTransforms.Children.Add(settingsSlide);
            settingsCard.RenderTransform = settingsTransforms;
            settingsCard.RenderTransformOrigin = new Point(0.5, 1.0);
            rootStack.Children.Add(settingsCard);

            // 2. Approval confirmation strip (Apple Liquid Glass)
            approvalBar = new Border
            {
                Visibility = Visibility.Collapsed,
                Background = MakeLiquidCardFill(),
                BorderBrush = MakeLiquidGlassBorder(Color.FromArgb(215, 10, 132, 255)),
                BorderThickness = new Thickness(1.2),
                CornerRadius = new CornerRadius(16),
                Padding = new Thickness(14, 9, 10, 9),
                Margin = new Thickness(8, 0, 8, 8),
                Effect = MakeGlassShadow(24, 6, 0.20)
            };
            var appGrid = new Grid();
            appGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            appGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            approvalBar.Child = appGrid;

            txtApprovalInfo = new TextBlock
            {
                Foreground = InkPrimary,
                FontFamily = new FontFamily("Segoe UI Semibold"),
                FontSize = 12.2,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0)
            };
            Grid.SetColumn(txtApprovalInfo, 0);
            appGrid.Children.Add(txtApprovalInfo);

            var appBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            btnApprove = MakeGlassButton(AppleGreen, Brushes.White, true);
            btnReject = MakeGlassButton(GlassBtnFill, InkPrimary, false);
            btnApprove.Margin = new Thickness(0, 0, 6, 0);
            btnApprove.Click += delegate { CompleteApproval(true); };
            btnReject.Click += delegate { CompleteApproval(false); };
            appBtns.Children.Add(btnApprove);
            appBtns.Children.Add(btnReject);
            Grid.SetColumn(appBtns, 1);
            appGrid.Children.Add(appBtns);
            rootStack.Children.Add(approvalBar);

            // 3. Single-surface frosted matte subtitle bubble (492px) — zero nested boxes
            subtitleSlide = new TranslateTransform(0, 0);
            subtitleBubble = new Border
            {
                Visibility = Visibility.Collapsed,
                Width = 492,
                HorizontalAlignment = HorizontalAlignment.Center,
                Background = Brushes.Transparent,
                BorderBrush = MakePillHairlineBorder(false),
                BorderThickness = new Thickness(1.0),
                CornerRadius = new CornerRadius(15),
                Effect = MakeGlassShadow(22, 6, 0.20),
                Margin = new Thickness(0, 0, 0, 7),
                RenderTransform = subtitleSlide
            };
            var subOuter = new Grid();
            subtitleBubble.Child = subOuter;

            subBackdropClip = new Grid
            {
                IsHitTestVisible = false,
                Clip = new RectangleGeometry(new Rect(0, 0, 490, 40), 14, 14)
            };
            double blurRadius = DeviceProfile.ComputeBackdropBlurRadius(
                DeviceProfile.Current.GpuTier, DeviceProfile.Current.IsOnBattery());
            Thickness backdropMargin = blurRadius > 0 ? new Thickness(-20) : new Thickness(0);

            subBackdropImg = new Image
            {
                Stretch = Stretch.Fill,
                Margin = backdropMargin,
                Effect = blurRadius > 0 ? new BlurEffect { Radius = blurRadius, KernelType = KernelType.Gaussian } : null
            };
            RenderOptions.SetBitmapScalingMode(subBackdropImg, BitmapScalingMode.Linear);
            subFrostVeil = new Border
            {
                Background = BrushOf(240, 245, 255, 62)
            };
            subBackdropClip.Children.Add(subBackdropImg);
            subBackdropClip.Children.Add(subFrostVeil);
            subOuter.Children.Add(subBackdropClip);

            subtitleBubble.SizeChanged += delegate
            {
                double bw = subtitleBubble.ActualWidth;
                double bh = subtitleBubble.ActualHeight;
                if (bw > 2 && bh > 2)
                    subBackdropClip.Clip = new RectangleGeometry(new Rect(0, 0, bw - 2, bh - 2), 14, 14);
            };

            var subGrid = new Grid { Margin = new Thickness(14, 8, 9, 8) };
            subGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            subGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            subOuter.Children.Add(subGrid);

            var subTextStack = new StackPanel();
            txtSubtitle = new TextBlock
            {
                Foreground = Brushes.White,
                FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
                FontWeight = FontWeights.Medium,
                FontSize = 12.6,
                TextWrapping = TextWrapping.Wrap,
                MaxHeight = 96,
                Effect = MakeLegibilityShadow(0.45)
            };
            txtStatusMini = new TextBlock
            {
                Foreground = BrushOf(226, 232, 240, 225),
                FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
                FontSize = 10.6,
                Margin = new Thickness(0, 1, 0, 0),
                Effect = MakeLegibilityShadow(0.35)
            };
            subTextStack.Children.Add(txtSubtitle);
            subTextStack.Children.Add(txtStatusMini);
            Grid.SetColumn(subTextStack, 0);
            subGrid.Children.Add(subTextStack);

            btnClearSub = new Button
            {
                Content = LoadUiAssetImage("icon-close.png", 9, 9, "M 2,2 L 10,10 M 10,2 L 2,10"),
                Width = 22,
                Height = 22,
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Top,
                Cursor = Cursors.Hand,
                ToolTip = L10n.T("ClearTip"),
                Template = MakeCircleButtonTemplate(11)
            };
            btnClearSub.MouseEnter += delegate { btnClearSub.Background = isLightBackdrop ? BrushOf(15, 23, 42, 18) : BrushOf(255, 255, 255, 34); };
            btnClearSub.MouseLeave += delegate { btnClearSub.Background = Brushes.Transparent; };
            btnClearSub.Click += delegate
            {
                HideSubtitleAnimated();
                overlay.ClearAnnotations();
            };
            Grid.SetColumn(btnClearSub, 1);
            subGrid.Children.Add(btnClearSub);
            rootStack.Children.Add(subtitleBubble);

            // 4. Pure Single-Surface Matte Frosted Glass Pill (492x44)
            pillBorder = new Border
            {
                Width = 492,
                Height = 44,
                HorizontalAlignment = HorizontalAlignment.Center,
                CornerRadius = new CornerRadius(22),
                Background = Brushes.Transparent,
                BorderBrush = MakePillHairlineBorder(false),
                BorderThickness = new Thickness(1.0),
                Effect = MakeGlassShadow(24, 7, 0.22)
            };
            var pillOuter = new Grid();
            pillBorder.Child = pillOuter;

            // Clipped live Gaussian-blurred backdrop + uniform matte frost veil (zero inner sheen rectangle!)
            pillBackdropClip = new Grid
            {
                IsHitTestVisible = false,
                Clip = new RectangleGeometry(new Rect(0, 0, 490, 42), 21, 21)
            };
            pillBackdropImg = new Image
            {
                Stretch = Stretch.Fill,
                Margin = backdropMargin,
                Effect = blurRadius > 0 ? new BlurEffect { Radius = blurRadius, KernelType = KernelType.Gaussian } : null
            };
            RenderOptions.SetBitmapScalingMode(pillBackdropImg, BitmapScalingMode.Linear);
            pillFrostVeil = new Border
            {
                Background = BrushOf(240, 245, 255, 62)
            };
            pillBackdropClip.Children.Add(pillBackdropImg);
            pillBackdropClip.Children.Add(pillFrostVeil);
            pillOuter.Children.Add(pillBackdropClip);

            // Smooth prismatic bottom audio equalizer ribbon
            micWaveTrack = new Border
            {
                Height = 2.4,
                VerticalAlignment = VerticalAlignment.Bottom,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Margin = new Thickness(24, 0, 24, 2),
                CornerRadius = new CornerRadius(1.2),
                Background = Brushes.Transparent,
                IsHitTestVisible = false
            };
            var waveBrush = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0.5),
                EndPoint = new Point(1, 0.5)
            };
            waveBrush.GradientStops.Add(new GradientStop(Color.FromRgb(56, 189, 248), 0.0));
            waveBrush.GradientStops.Add(new GradientStop(Color.FromRgb(129, 140, 248), 0.52));
            waveBrush.GradientStops.Add(new GradientStop(Color.FromRgb(244, 114, 182), 1.0));
            waveBrush.Freeze();
            micWaveFill = new Border
            {
                Height = 2.4,
                Width = 0,
                HorizontalAlignment = HorizontalAlignment.Left,
                CornerRadius = new CornerRadius(1.2),
                Background = waveBrush
            };
            micWaveTrack.Child = micWaveFill;
            pillOuter.Children.Add(micWaveTrack);

            var pillRow = new Grid { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, 7, 0) };
            pillRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // Col 0: drag + logo morph
            pillRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); // Col 1: input
            pillRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // Col 2: Flash | Work capsule
            pillRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // Col 3: Mic button
            pillRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // Col 4: Conditional red Mute bud
            pillRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // Col 5: Settings <-> Close X
            pillOuter.Children.Add(pillRow);

            // Col 0: Icon-only drag handle + liquid-morphing Dagaz rune (smoked <-> prism) + status jewel dot
            var dragStack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.SizeAll,
                Margin = new Thickness(1, 0, 8, 0),
                Background = Brushes.Transparent
            };
            dragArea = dragStack;
            dragArea.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs args)
            {
                if (args.ChangedButton == MouseButton.Left)
                {
                    try { DragMove(); } catch { }
                    EnsureTopmostAboveTaskbar();
                }
            };
            dragArea.MouseEnter += delegate
            {
                logoHovered = true;
                UpdateLogoState(true);
            };
            dragArea.MouseLeave += delegate
            {
                logoHovered = false;
                UpdateLogoState(true);
            };

            logoBreatheScale = new ScaleTransform(1.0, 1.0);
            var logoGrid = new Grid
            {
                Width = 28,
                Height = 28,
                RenderTransform = logoBreatheScale,
                RenderTransformOrigin = new Point(0.5, 0.5)
            };
            logoHost = logoGrid;

            logoDarkScale = new ScaleTransform(1.0, 1.0);
            logoPrismScale = new ScaleTransform(0.76, 0.76);
            imgLogoDark = LoadUiAssetImage("dag-logo-dark.png", 24, 24, "M 2,2 L 2,18 L 10,10 L 18,18 L 18,2 L 10,10 Z");
            imgLogoPrism = LoadUiAssetImage("dag-logo-prism.png", 24, 24, "M 2,2 L 2,18 L 10,10 L 18,18 L 18,2 L 10,10 Z");
            imgLogoDark.RenderTransform = logoDarkScale;
            imgLogoDark.RenderTransformOrigin = new Point(0.5, 0.5);
            imgLogoPrism.RenderTransform = logoPrismScale;
            imgLogoPrism.RenderTransformOrigin = new Point(0.5, 0.5);
            imgLogoPrism.Opacity = 0.0;
            logoGrid.Children.Add(imgLogoDark);
            logoGrid.Children.Add(imgLogoPrism);

            liveDot = new Ellipse
            {
                Width = 7,
                Height = 7,
                Fill = BrushOf(148, 163, 184, 220),
                Stroke = Brushes.White,
                StrokeThickness = 1.2,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom
            };
            logoGrid.Children.Add(liveDot);
            dragStack.Children.Add(logoGrid);
            Grid.SetColumn(dragStack, 0);
            pillRow.Children.Add(dragStack);

            // Col 1: Prompt input box (adaptive white/dark ink over matte frosted blur)
            var inputWrap = new Grid { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            txtPlaceholder = new TextBlock
            {
                Foreground = BrushOf(241, 245, 249, 200),
                FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
                FontSize = 13.0,
                IsHitTestVisible = false,
                VerticalAlignment = VerticalAlignment.Center,
                Effect = MakeLegibilityShadow(0.35)
            };
            txtPrompt = new TextBox
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = Brushes.White,
                CaretBrush = BrushOf(56, 189, 248, 255),
                SelectionBrush = BrushOf(56, 189, 248, 110),
                FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
                FontSize = 13.0,
                VerticalContentAlignment = VerticalAlignment.Center,
                Effect = MakeLegibilityShadow(0.45)
            };
            txtPrompt.TextChanged += delegate
            {
                txtPlaceholder.Visibility = string.IsNullOrEmpty(txtPrompt.Text) ? Visibility.Visible : Visibility.Collapsed;
            };
            txtPrompt.PreviewKeyDown += delegate(object s, KeyEventArgs args)
            {
                if (args.Key == Key.Enter)
                {
                    args.Handled = true;
                    SubmitTypedPrompt();
                }
            };
            inputWrap.Children.Add(txtPlaceholder);
            inputWrap.Children.Add(txtPrompt);
            Grid.SetColumn(inputWrap, 1);
            pillRow.Children.Add(inputWrap);

            // Col 2: Concentric rounded glass capsule (134x32 R=16) + 5-layer spring optical lens (64x26 R=13)
            modeSwitchBorder = new Border
            {
                Width = 134,
                Height = 32,
                CornerRadius = new CornerRadius(16),
                BorderThickness = new Thickness(1.0),
                Padding = new Thickness(2.0),
                Background = SharedTrackFillDark,
                BorderBrush = SharedTrackBorderDark,
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center,
                ClipToBounds = false
            };
            var modeGrid = new Grid
            {
                Width = ModeSlotWidth * 2.0,
                Height = ModeSlotHeight,
                ClipToBounds = false
            };

            modeThumbTranslate = new TranslateTransform(0, 0);
            modeThumbScale = new ScaleTransform(1.0, 1.0);
            var thumbTransforms = new TransformGroup();
            thumbTransforms.Children.Add(modeThumbScale);
            thumbTransforms.Children.Add(modeThumbTranslate);

            // Inner 5-layer optical Apple Liquid Glass droplet (64x26, R=13)
            modeThumb = new Border
            {
                Width = ModeSlotWidth,
                Height = ModeSlotHeight,
                CornerRadius = new CornerRadius(13.0),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Background = SharedLensFillFlashDark,
                BorderBrush = SharedLensBorderFlashDark,
                BorderThickness = new Thickness(1.1),
                IsHitTestVisible = false,
                Effect = MakeLensShadow(),
                RenderTransform = thumbTransforms,
                RenderTransformOrigin = new Point(0.5, 0.5)
            };
            var lensClipGrid = new Grid
            {
                IsHitTestVisible = false,
                Clip = new RectangleGeometry(new Rect(0, 0, ModeSlotWidth - 2.2, ModeSlotHeight - 2.2), 11.9, 11.9)
            };
            modeLensDome = new Border
            {
                Background = SharedLensDomeDark,
                IsHitTestVisible = false
            };
            modeLensCaustic = new Border
            {
                Background = SharedLensCausticFlashDark,
                IsHitTestVisible = false
            };
            modeLensInnerBevel = new Border
            {
                CornerRadius = new CornerRadius(11.4),
                BorderThickness = new Thickness(0.75),
                Margin = new Thickness(0.4),
                BorderBrush = SharedLensInnerBevelDark,
                IsHitTestVisible = false
            };
            lensClipGrid.Children.Add(modeLensDome);
            lensClipGrid.Children.Add(modeLensCaustic);
            lensClipGrid.Children.Add(modeLensInnerBevel);
            modeThumb.Child = lensClipGrid;
            modeGrid.Children.Add(modeThumb);

            var modeBtnsGrid = new Grid
            {
                Width = ModeSlotWidth * 2.0,
                Height = ModeSlotHeight,
                ClipToBounds = false
            };
            modeBtnsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ModeSlotWidth) });
            modeBtnsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ModeSlotWidth) });

            var flashIconHost = new Grid { Width = 12, Height = 14, VerticalAlignment = VerticalAlignment.Center, ClipToBounds = false };
            flashDarkScale = new ScaleTransform(0.74, 0.74);
            flashActiveScale = new ScaleTransform(1.0, 1.0);
            imgModeFlash = LoadUiAssetImage("icon-flash.png", 14, 14, "M 9,1 L 2,10 H 8 L 7,17 L 14,8 H 8 Z");
            imgModeFlashActive = LoadUiAssetImage("icon-flash-active.png", 14, 14, "M 9,1 L 2,10 H 8 L 7,17 L 14,8 H 8 Z");
            ((FrameworkElement)imgModeFlash).Margin = new Thickness(-1, 0, -1, 0);
            ((FrameworkElement)imgModeFlashActive).Margin = new Thickness(-1, 0, -1, 0);
            imgModeFlash.RenderTransform = flashDarkScale;
            imgModeFlash.RenderTransformOrigin = new Point(0.5, 0.5);
            imgModeFlashActive.RenderTransform = flashActiveScale;
            imgModeFlashActive.RenderTransformOrigin = new Point(0.5, 0.5);
            imgModeFlash.Opacity = 0.0;
            imgModeFlashActive.Opacity = 1.0;
            flashIconHost.Children.Add(imgModeFlash);
            flashIconHost.Children.Add(imgModeFlashActive);

            lblModeFlash = new TextBlock
            {
                FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"),
                FontSize = 11.0,
                LineHeight = 14.0,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                Padding = new Thickness(0),
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(3.5, 0, 0, 0.5),
                VerticalAlignment = VerticalAlignment.Center
            };
            TextOptions.SetTextFormattingMode(lblModeFlash, TextFormattingMode.Ideal);

            flashContentScale = new ScaleTransform(1.12, 1.12);
            flashContentPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                UseLayoutRounding = false,
                SnapsToDevicePixels = false,
                RenderTransform = flashContentScale,
                RenderTransformOrigin = new Point(0.5, 0.5)
            };
            flashContentPanel.Children.Add(flashIconHost);
            flashContentPanel.Children.Add(lblModeFlash);

            var workIconHost = new Grid { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center };
            workDarkScale = new ScaleTransform(1.0, 1.0);
            workActiveScale = new ScaleTransform(0.74, 0.74);
            imgModeWork = LoadUiAssetImage("icon-work.png", 14, 14, "M 8,1 L 10,6 L 15,8 L 10,10 L 8,15 L 6,10 L 1,8 L 6,6 Z");
            imgModeWorkActive = LoadUiAssetImage("icon-work-active.png", 14, 14, "M 8,1 L 10,6 L 15,8 L 10,10 L 8,15 L 6,10 L 1,8 L 6,6 Z");
            imgModeWork.RenderTransform = workDarkScale;
            imgModeWork.RenderTransformOrigin = new Point(0.5, 0.5);
            imgModeWorkActive.RenderTransform = workActiveScale;
            imgModeWorkActive.RenderTransformOrigin = new Point(0.5, 0.5);
            imgModeWork.Opacity = 1.0;
            imgModeWorkActive.Opacity = 0.0;
            workIconHost.Children.Add(imgModeWork);
            workIconHost.Children.Add(imgModeWorkActive);

            lblModeWork = new TextBlock
            {
                FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"),
                FontSize = 11.0,
                LineHeight = 14.0,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                Padding = new Thickness(0),
                FontWeight = FontWeights.Medium,
                Margin = new Thickness(3.5, 0, 0, 0.5),
                VerticalAlignment = VerticalAlignment.Center
            };
            TextOptions.SetTextFormattingMode(lblModeWork, TextFormattingMode.Ideal);

            workContentScale = new ScaleTransform(0.94, 0.94);
            workContentPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                UseLayoutRounding = false,
                SnapsToDevicePixels = false,
                RenderTransform = workContentScale,
                RenderTransformOrigin = new Point(0.5, 0.5)
            };
            workContentPanel.Children.Add(workIconHost);
            workContentPanel.Children.Add(lblModeWork);

            btnModeFlash = new Button
            {
                Width = ModeSlotWidth,
                Height = ModeSlotHeight,
                Padding = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Content = flashContentPanel,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                Template = MakeSegmentButtonTemplate()
            };
            btnModeWork = new Button
            {
                Width = ModeSlotWidth,
                Height = ModeSlotHeight,
                Padding = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Content = workContentPanel,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                Template = MakeSegmentButtonTemplate()
            };

            btnModeFlash.MouseEnter += delegate { flashHovered = true; AttachModeLensLoop(); };
            btnModeFlash.MouseLeave += delegate { flashHovered = false; flashPressed = false; AttachModeLensLoop(); };
            btnModeFlash.PreviewMouseLeftButtonDown += delegate { flashPressed = true; AttachModeLensLoop(); };
            btnModeFlash.PreviewMouseLeftButtonUp += delegate { flashPressed = false; AttachModeLensLoop(); };

            btnModeWork.MouseEnter += delegate { workHovered = true; AttachModeLensLoop(); };
            btnModeWork.MouseLeave += delegate { workHovered = false; workPressed = false; AttachModeLensLoop(); };
            btnModeWork.PreviewMouseLeftButtonDown += delegate { workPressed = true; AttachModeLensLoop(); };
            btnModeWork.PreviewMouseLeftButtonUp += delegate { workPressed = false; AttachModeLensLoop(); };

            btnModeFlash.Click += delegate
            {
                if (AppConfig.NormalizeWorkMode(config.WorkMode) == "flash") return;
                orchestrator.SetWorkMode("flash");
                UpdateWorkModeVisuals(true);
                Task.Run(() => { try { config.Save(); } catch { } });
                ShowSubtitle(L10n.T("StatusModeFlash"), true);
            };
            btnModeWork.Click += delegate
            {
                if (AppConfig.NormalizeWorkMode(config.WorkMode) == "work") return;
                orchestrator.SetWorkMode("work");
                UpdateWorkModeVisuals(true);
                Task.Run(() => { try { config.Save(); } catch { } });
                ShowSubtitle(L10n.T("StatusModeWork"), true);
            };
            Grid.SetColumn(btnModeFlash, 0);
            Grid.SetColumn(btnModeWork, 1);
            modeBtnsGrid.Children.Add(btnModeFlash);
            modeBtnsGrid.Children.Add(btnModeWork);
            modeGrid.Children.Add(modeBtnsGrid);
            modeSwitchBorder.Child = modeGrid;
            Grid.SetColumn(modeSwitchBorder, 2);
            pillRow.Children.Add(modeSwitchBorder);

            // Col 3: Borderless floating Microphone icon (32x32, zero nested glass circle)
            var micIconGrid = new Grid { Width = 22, Height = 22 };
            micDarkScale = new ScaleTransform(1.0, 1.0);
            micActiveScale = new ScaleTransform(0.76, 0.76);
            imgMicDark = LoadUiAssetImage("icon-mic.png", 21, 21, "M12,14 A3,3 0 0 0 15,11 V5 A3,3 0 0 0 9,5 V11 A3,3 0 0 0 12,14 Z");
            imgMicActive = LoadUiAssetImage("icon-mic-active.png", 21, 21, "M12,14 A3,3 0 0 0 15,11 V5 A3,3 0 0 0 9,5 V11 A3,3 0 0 0 12,14 Z");
            imgMicDark.RenderTransform = micDarkScale;
            imgMicDark.RenderTransformOrigin = new Point(0.5, 0.5);
            imgMicActive.RenderTransform = micActiveScale;
            imgMicActive.RenderTransformOrigin = new Point(0.5, 0.5);
            imgMicActive.Opacity = 0.0;
            micIconGrid.Children.Add(imgMicDark);
            micIconGrid.Children.Add(imgMicActive);

            btnMicScale = new ScaleTransform(1.0, 1.0);
            btnMic = new Button
            {
                Width = 30,
                Height = 30,
                Margin = new Thickness(0, 0, 2, 0),
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                Content = micIconGrid,
                Template = MakeCircleButtonTemplate(15),
                RenderTransform = btnMicScale,
                RenderTransformOrigin = new Point(0.5, 0.5)
            };
            btnMic.MouseEnter += delegate
            {
                btnMic.Background = isLightBackdrop ? BrushOf(15, 23, 42, 16) : BrushOf(255, 255, 255, 28);
            };
            btnMic.MouseLeave += delegate
            {
                btnMic.Background = Brushes.Transparent;
            };
            AttachLiquidPressHover(btnMic, btnMicScale);
            btnMic.Click += delegate { ToggleLiveSession(); };
            Grid.SetColumn(btnMic, 3);
            pillRow.Children.Add(btnMic);

            // Col 4: Conditional compact borderless ruby Mute button (24x24, buds out ONLY when mic is live)
            micMuteSlot = new Border
            {
                Width = 0,
                ClipToBounds = true,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            btnMicMuteScale = new ScaleTransform(0.72, 0.72);
            btnMicMuteSlide = new TranslateTransform(-8, 0);
            var muteTransforms = new TransformGroup();
            muteTransforms.Children.Add(btnMicMuteScale);
            muteTransforms.Children.Add(btnMicMuteSlide);

            var muteIconGrid = new Grid { Width = 16, Height = 16 };
            imgMicMute = LoadUiAssetImage("icon-mic-mute.png", 15, 15, "M 4,4 L 20,20");
            pathMicMuteWhite = new Path
            {
                Data = Geometry.Parse("M19,11 H17.3 C17.3,11.74 17.14,12.43 16.87,13.05 L18.1,14.28 C18.66,13.3 19,12.19 19,11 Z M14.98,11.17 C14.98,11.11 15,11.06 15,11 V5 C15,3.34 13.66,2 12,2 C10.34,2 9,3.34 9,5 V5.18 L14.98,11.17 Z M4.27,3 L3,4.27 L9.01,10.28 V11 C9.01,12.66 10.34,14 12,14 C12.22,14 12.44,13.97 12.65,13.92 L14.31,15.58 C13.6,15.91 12.81,16.1 12,16.1 C9.24,16.1 6.7,14 6.7,11 H5 C5,14.41 7.72,17.23 11,17.72 V21 H13 V17.72 C13.91,17.59 14.77,17.27 15.54,16.82 L19.73,21 L21,19.73 L4.27,3 Z"),
                Fill = Brushes.White,
                Width = 12,
                Height = 12,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Opacity = 0.0
            };
            muteIconGrid.Children.Add(imgMicMute);
            muteIconGrid.Children.Add(pathMicMuteWhite);
            btnMicMute = new Button
            {
                Width = 24,
                Height = 24,
                Margin = new Thickness(1, 0, 2, 0),
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                Content = muteIconGrid,
                Opacity = 0.0,
                Template = MakeCircleButtonTemplate(12),
                RenderTransform = muteTransforms,
                RenderTransformOrigin = new Point(0.5, 0.5),
                ToolTip = L10n.T("MicMuteTip")
            };
            AttachLiquidPressHover(btnMicMute, btnMicMuteScale);
            btnMicMute.Click += delegate { ToggleMicMute(); };
            micMuteSlot.Child = btnMicMute;
            Grid.SetColumn(micMuteSlot, 4);
            pillRow.Children.Add(micMuteSlot);

            // Col 5: Borderless floating Settings gear (32x32) -> rotate + liquid morph to close X
            var gearGrid = new Grid { Width = 20, Height = 20 };
            gearRotate = new RotateTransform(0);
            gearScale = new ScaleTransform(1.0, 1.0);
            var gearTg = new TransformGroup();
            gearTg.Children.Add(gearScale);
            gearTg.Children.Add(gearRotate);

            closeRotate = new RotateTransform(-55);
            closeScale = new ScaleTransform(0.74, 0.74);
            var closeTg = new TransformGroup();
            closeTg.Children.Add(closeScale);
            closeTg.Children.Add(closeRotate);

            imgSettingsGear = LoadUiAssetImage("icon-gear.png", 18, 18, "M12,8 A4,4 0 1 0 12,16 A4,4 0 1 0 12,8 Z");
            imgSettingsClose = LoadUiAssetImage("icon-close.png", 15, 15, "M4,4 L20,20 M20,4 L4,20");
            imgSettingsGear.RenderTransform = gearTg;
            imgSettingsGear.RenderTransformOrigin = new Point(0.5, 0.5);
            imgSettingsClose.RenderTransform = closeTg;
            imgSettingsClose.RenderTransformOrigin = new Point(0.5, 0.5);
            imgSettingsClose.Opacity = 0.0;
            gearGrid.Children.Add(imgSettingsGear);
            gearGrid.Children.Add(imgSettingsClose);

            btnSettingsScale = new ScaleTransform(1.0, 1.0);
            btnSettings = new Button
            {
                Width = 30,
                Height = 30,
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                Content = gearGrid,
                Template = MakeCircleButtonTemplate(15),
                RenderTransform = btnSettingsScale,
                RenderTransformOrigin = new Point(0.5, 0.5)
            };
            btnSettings.MouseEnter += delegate { btnSettings.Background = isLightBackdrop ? BrushOf(15, 23, 42, 16) : BrushOf(255, 255, 255, 28); };
            btnSettings.MouseLeave += delegate { btnSettings.Background = Brushes.Transparent; };
            AttachLiquidPressHover(btnSettings, btnSettingsScale);
            btnSettings.Click += delegate { SetSettingsOpen(!settingsOpen, true); };
            Grid.SetColumn(btnSettings, 5);
            pillRow.Children.Add(btnSettings);

            rootStack.Children.Add(pillBorder);
        }

        private Border BuildSettingsCard()
        {
            var card = new Border
            {
                Width = 548,
                HorizontalAlignment = HorizontalAlignment.Center,
                Background = Brushes.Transparent,
                BorderBrush = MakeSettingsGlassBorder(),
                BorderThickness = new Thickness(1.0),
                CornerRadius = new CornerRadius(24),
                Margin = new Thickness(0, 0, 0, 10),
                Effect = MakeGlassShadow(30, 8, 0.24)
            };

            var outer = new Grid();
            card.Child = outer;

            double blurRadius = DeviceProfile.ComputeBackdropBlurRadius(
                DeviceProfile.Current.GpuTier, DeviceProfile.Current.IsOnBattery());
            Thickness backdropMargin = blurRadius > 0 ? new Thickness(-22) : new Thickness(0);

            settingsBackdropClip = new Grid
            {
                IsHitTestVisible = false,
                Clip = new RectangleGeometry(new Rect(0, 0, 546, 360), 23, 23)
            };
            settingsBackdropImg = new Image
            {
                Stretch = Stretch.Fill,
                Margin = backdropMargin,
                Effect = blurRadius > 0 ? new BlurEffect { Radius = blurRadius, KernelType = KernelType.Gaussian } : null
            };
            RenderOptions.SetBitmapScalingMode(settingsBackdropImg, BitmapScalingMode.Linear);

            settingsFrostVeil = new Border
            {
                Background = MakeSettingsFrostVeilBrush()
            };
            var topSpecular = new Border
            {
                Height = 1.0,
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Margin = new Thickness(24, 0, 24, 0),
                Background = BrushOf(255, 255, 255, 220),
                IsHitTestVisible = false
            };

            settingsBackdropClip.Children.Add(settingsBackdropImg);
            settingsBackdropClip.Children.Add(settingsFrostVeil);
            settingsBackdropClip.Children.Add(topSpecular);
            outer.Children.Add(settingsBackdropClip);

            card.SizeChanged += delegate
            {
                double cw = card.ActualWidth;
                double ch = card.ActualHeight;
                if (cw > 2 && ch > 2)
                    settingsBackdropClip.Clip = new RectangleGeometry(new Rect(0, 0, cw - 2, ch - 2), 23, 23);
            };

            var mainGrid = new Grid { Margin = new Thickness(18, 15, 18, 15) };
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Header
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Tabs
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Body
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Footer
            outer.Children.Add(mainGrid);

            // Row 0: Smoked-glass Dag V0.6 wordmark + RU/EN glass toggle
            var hdr = new Grid { Margin = new Thickness(2, 0, 0, 11) };
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            UIElement wordmark = LoadWordmarkImage("wordmark-dag-v06.png", 26.0);
            var hdrLeft = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            hdrLeft.Children.Add(wordmark);
            lblSettingsTitle = new TextBlock { Visibility = Visibility.Collapsed };
            hdrLeft.Children.Add(lblSettingsTitle);

            btnLang = MakeGlassButton(BrushOf(255, 255, 255, 165), InkPrimary, false);
            btnLang.Height = 28;
            btnLang.MinWidth = 48;
            btnLang.Padding = new Thickness(12, 0, 12, 0);
            btnLang.Click += delegate
            {
                config.UiLanguage = L10n.Language == "ru" ? "en" : "ru";
                L10n.Language = config.UiLanguage;
                ApplyLocalization();
                config.Save();
            };
            Grid.SetColumn(hdrLeft, 0);
            Grid.SetColumn(btnLang, 1);
            hdr.Children.Add(hdrLeft);
            hdr.Children.Add(btnLang);
            Grid.SetRow(hdr, 0);
            mainGrid.Children.Add(hdr);

            // Row 1: 3-tab frosted glass segmented capsule
            var tabCapsule = new Border
            {
                Height = 34,
                CornerRadius = new CornerRadius(17),
                Padding = new Thickness(3),
                Margin = new Thickness(0, 0, 0, 12),
                Background = BrushOf(15, 23, 42, 18),
                BorderBrush = BrushOf(255, 255, 255, 175),
                BorderThickness = new Thickness(1.0)
            };
            var tabGrid = new Grid();
            tabGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            tabGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            tabGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            btnTabApi = MakeSettingsTabButton();
            btnTabVoice = MakeSettingsTabButton();
            btnTabControl = MakeSettingsTabButton();
            btnTabApi.Click += delegate { SwitchSettingsTab(0, true); };
            btnTabVoice.Click += delegate { SwitchSettingsTab(1, true); };
            btnTabControl.Click += delegate { SwitchSettingsTab(2, true); };

            Grid.SetColumn(btnTabApi, 0);
            Grid.SetColumn(btnTabVoice, 1);
            Grid.SetColumn(btnTabControl, 2);
            tabGrid.Children.Add(btnTabApi);
            tabGrid.Children.Add(btnTabVoice);
            tabGrid.Children.Add(btnTabControl);
            tabCapsule.Child = tabGrid;
            Grid.SetRow(tabCapsule, 1);
            mainGrid.Children.Add(tabCapsule);

            // Row 2: Tab body container (compact, zero scrollbar at rest)
            var bodyHost = new StackPanel();
            var scroller = new ScrollViewer
            {
                MaxHeight = 420,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = bodyHost
            };
            settingsScroller = scroller;
            Grid.SetRow(scroller, 2);
            mainGrid.Children.Add(scroller);

            // --- Tab 0: API & Models ---
            settingsTabApi = new StackPanel { RenderTransform = new TranslateTransform(0, 0) };
            lblPresets = MakeFieldLabel();
            settingsTabApi.Children.Add(lblPresets);

            var presetGrid = new Grid { Margin = new Thickness(0, 2, 0, 9) };
            for (int p = 0; p < 5; p++)
                presetGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            btnPresetOpenAi = MakeTinyGlassButton("OpenAI");
            btnPresetOpenRouter = MakeTinyGlassButton("OpenRouter");
            btnPresetGemini = MakeTinyGlassButton("Gemini");
            btnPresetGroq = MakeTinyGlassButton("Groq");
            btnPresetLocal = MakeTinyGlassButton("Local");
            btnPresetOpenAi.Margin = new Thickness(0, 0, 5, 0);
            btnPresetOpenRouter.Margin = new Thickness(0, 0, 5, 0);
            btnPresetGemini.Margin = new Thickness(0, 0, 5, 0);
            btnPresetGroq.Margin = new Thickness(0, 0, 5, 0);
            btnPresetLocal.Margin = new Thickness(0);

            btnPresetOpenAi.Click += delegate { txtBaseUrl.Text = "https://api.openai.com/v1"; cmbModel.Text = "gpt-4o-mini"; };
            btnPresetOpenRouter.Click += delegate { txtBaseUrl.Text = "https://openrouter.ai/api/v1"; cmbModel.Text = "google/gemini-2.5-flash"; };
            btnPresetGemini.Click += delegate { txtBaseUrl.Text = "https://generativelanguage.googleapis.com/v1beta/openai"; cmbModel.Text = "gemini-2.5-flash"; };
            btnPresetGroq.Click += delegate { txtBaseUrl.Text = "https://api.groq.com/openai/v1"; cmbModel.Text = "meta-llama/llama-4-scout-17b-16e-instruct"; };
            btnPresetLocal.Click += delegate { txtBaseUrl.Text = "http://127.0.0.1:11434/v1"; cmbModel.Text = "qwen2.5vl"; };

            Grid.SetColumn(btnPresetOpenAi, 0);
            Grid.SetColumn(btnPresetOpenRouter, 1);
            Grid.SetColumn(btnPresetGemini, 2);
            Grid.SetColumn(btnPresetGroq, 3);
            Grid.SetColumn(btnPresetLocal, 4);
            presetGrid.Children.Add(btnPresetOpenAi);
            presetGrid.Children.Add(btnPresetOpenRouter);
            presetGrid.Children.Add(btnPresetGemini);
            presetGrid.Children.Add(btnPresetGroq);
            presetGrid.Children.Add(btnPresetLocal);
            settingsTabApi.Children.Add(presetGrid);

            lblBaseUrl = MakeFieldLabel();
            txtBaseUrl = MakeGlassTextBox();
            settingsTabApi.Children.Add(lblBaseUrl);
            settingsTabApi.Children.Add(txtBaseUrl);

            lblApiKey = MakeFieldLabel();
            txtApiKey = new PasswordBox
            {
                Background = GlassInputBg,
                Foreground = InkPrimary,
                CaretBrush = AppleBlue,
                BorderBrush = GlassRimSubtle,
                BorderThickness = new Thickness(1),
                FontFamily = UiFont,
                FontSize = TileFontSize,
                Height = 32,
                Padding = new Thickness(10, 0, 10, 0),
                Margin = new Thickness(0, 2, 0, 8),
                VerticalContentAlignment = VerticalAlignment.Center,
                Template = MakeGlassPasswordBoxTemplate()
            };
            txtApiKey.PasswordChanged += delegate { apiKeyDirty = true; };
            settingsTabApi.Children.Add(lblApiKey);
            settingsTabApi.Children.Add(txtApiKey);

            lblModel = MakeFieldLabel();
            settingsTabApi.Children.Add(lblModel);
            var modelGrid = new Grid { Margin = new Thickness(0, 2, 0, 8) };
            modelGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            modelGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            cmbModel = new ComboBox { IsEditable = true, Height = 32, FontFamily = UiFont, FontSize = TileFontSize, Margin = new Thickness(0, 0, 7, 0) };
            btnFetchModels = MakeGlassButton(GlassInputBg, InkPrimary, false);
            btnFetchModels.Height = 32;
            btnFetchModels.Padding = new Thickness(14, 0, 14, 0);
            btnFetchModels.Click += async delegate { await FetchModelsAsync(); };
            Grid.SetColumn(cmbModel, 0);
            Grid.SetColumn(btnFetchModels, 1);
            modelGrid.Children.Add(cmbModel);
            modelGrid.Children.Add(btnFetchModels);
            settingsTabApi.Children.Add(modelGrid);

            lblSmartModel = MakeFieldLabel();
            settingsTabApi.Children.Add(lblSmartModel);
            cmbSmartModel = new ComboBox { IsEditable = true, Height = 32, FontFamily = UiFont, FontSize = TileFontSize, Margin = new Thickness(0, 2, 0, 4) };
            settingsTabApi.Children.Add(cmbSmartModel);

            // --- Tab 1: Voice & STT ---
            settingsTabVoice = new StackPanel { Visibility = Visibility.Collapsed, RenderTransform = new TranslateTransform(0, 0) };
            var sttRow = new Grid { Margin = new Thickness(0, 0, 0, 9) };
            sttRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.65, GridUnitType.Star) });
            sttRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.75, GridUnitType.Star) });

            var s0 = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
            lblStt = MakeFieldLabel();
            cmbSttProvider = new ComboBox { Height = 32, FontFamily = UiFont, FontSize = TileFontSize, Margin = new Thickness(0, 2, 0, 0) };
            s0.Children.Add(lblStt);
            s0.Children.Add(cmbSttProvider);
            Grid.SetColumn(s0, 0);
            sttRow.Children.Add(s0);

            var s1 = new StackPanel();
            lblSpeechLang = MakeFieldLabel();
            cmbSpeechLang = new ComboBox { Height = 32, FontFamily = UiFont, FontSize = TileFontSize, Margin = new Thickness(0, 2, 0, 0) };
            cmbSpeechLang.Items.Add("auto");
            cmbSpeechLang.Items.Add("ru");
            cmbSpeechLang.Items.Add("en");
            s1.Children.Add(lblSpeechLang);
            s1.Children.Add(cmbSpeechLang);
            Grid.SetColumn(s1, 1);
            sttRow.Children.Add(s1);
            settingsTabVoice.Children.Add(sttRow);

            lblMicDevice = MakeFieldLabel();
            cmbMicDevice = new ComboBox { Height = 32, FontFamily = UiFont, FontSize = TileFontSize, Margin = new Thickness(0, 2, 0, 9) };
            settingsTabVoice.Children.Add(lblMicDevice);
            settingsTabVoice.Children.Add(cmbMicDevice);

            lblVoiceMode = MakeFieldLabel();
            cmbVoiceMode = new ComboBox { Height = 32, FontFamily = UiFont, FontSize = TileFontSize, Margin = new Thickness(0, 2, 0, 11) };
            settingsTabVoice.Children.Add(lblVoiceMode);
            settingsTabVoice.Children.Add(cmbVoiceMode);

            var vadTile = new Border
            {
                Background = BrushOf(255, 255, 255, 118),
                BorderBrush = BrushOf(255, 255, 255, 195),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(12, 9, 12, 8),
                Margin = new Thickness(0, 0, 0, 4)
            };
            var vadStack = new StackPanel();
            lblVad = MakeFieldLabel();
            lblVad.Margin = new Thickness(0, 0, 0, 5);
            sldVad = new Slider
            {
                Minimum = 0.002,
                Maximum = 0.040,
                SmallChange = 0.001,
                LargeChange = 0.005
            };
            sldVad.ValueChanged += delegate
            {
                mic.VadThreshold = sldVad.Value;
                lblVad.Text = L10n.T("VadLabel") + " (" + sldVad.Value.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) + ")";
            };
            vadStack.Children.Add(lblVad);
            vadStack.Children.Add(sldVad);
            vadTile.Child = vadStack;
            settingsTabVoice.Children.Add(vadTile);

            // --- Tab 2: Control, Safety & Memory ---
            settingsTabControl = new StackPanel { Visibility = Visibility.Collapsed, RenderTransform = new TranslateTransform(0, 0) };
            lblSafety = MakeFieldLabel();
            settingsTabControl.Children.Add(lblSafety);
            var safetyGrid = new Grid { Margin = new Thickness(0, 2, 0, 10) };
            safetyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            safetyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            safetyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            btnSafetyReview = MakeGlassButton(GlassTrackBg, InkSecondary, false);
            btnSafetyAuto = MakeGlassButton(GlassTrackBg, InkSecondary, false);
            btnSafetyTurbo = MakeGlassButton(GlassTrackBg, InkSecondary, false);
            btnSafetyReview.Height = 32;
            btnSafetyAuto.Height = 32;
            btnSafetyTurbo.Height = 32;
            btnSafetyReview.Margin = new Thickness(0, 0, 6, 0);
            btnSafetyAuto.Margin = new Thickness(0, 0, 6, 0);
            btnSafetyReview.Click += delegate { pendingSafety = SafetyLevel.RequestReview; UpdateSafetyButtons(); };
            btnSafetyAuto.Click += delegate { pendingSafety = SafetyLevel.Auto; UpdateSafetyButtons(); };
            btnSafetyTurbo.Click += delegate { pendingSafety = SafetyLevel.Turbo; UpdateSafetyButtons(); };
            Grid.SetColumn(btnSafetyReview, 0);
            Grid.SetColumn(btnSafetyAuto, 1);
            Grid.SetColumn(btnSafetyTurbo, 2);
            safetyGrid.Children.Add(btnSafetyReview);
            safetyGrid.Children.Add(btnSafetyAuto);
            safetyGrid.Children.Add(btnSafetyTurbo);
            settingsTabControl.Children.Add(safetyGrid);

            var chkCard = new Border
            {
                Background = BrushOf(255, 255, 255, 118),
                BorderBrush = BrushOf(255, 255, 255, 195),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 0, 0, 10)
            };
            var chkStack = new StackPanel();
            chkAllowControl = new CheckBox { Foreground = InkPrimary, FontFamily = UiFont, FontSize = TileFontSize, Margin = new Thickness(0, 2, 0, 6) };
            chkAllowWeb = new CheckBox { Foreground = InkPrimary, FontFamily = UiFont, FontSize = TileFontSize, Margin = new Thickness(0, 0, 0, 6) };
            chkZeroSteal = new CheckBox { Foreground = InkPrimary, FontFamily = UiFont, FontSize = TileFontSize, Margin = new Thickness(0, 0, 0, 2) };
            chkStack.Children.Add(chkAllowControl);
            chkStack.Children.Add(chkAllowWeb);
            chkStack.Children.Add(chkZeroSteal);
            chkCard.Child = chkStack;
            settingsTabControl.Children.Add(chkCard);

            var perfRow = new Grid { Margin = new Thickness(0, 0, 0, 9) };
            perfRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            perfRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var p0 = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
            lblCaptureW = MakeFieldLabel();
            cmbCaptureWidth = new ComboBox { Height = 32, FontFamily = UiFont, FontSize = TileFontSize, Margin = new Thickness(0, 2, 0, 0) };
            cmbCaptureWidth.Items.Add("1024");
            cmbCaptureWidth.Items.Add("1280");
            cmbCaptureWidth.Items.Add("1440");
            cmbCaptureWidth.Items.Add("1920");
            p0.Children.Add(lblCaptureW);
            p0.Children.Add(cmbCaptureWidth);
            Grid.SetColumn(p0, 0);
            perfRow.Children.Add(p0);

            var p1 = new StackPanel();
            lblMouseIdle = MakeFieldLabel();
            txtMouseIdle = MakeGlassTextBox();
            txtMouseIdle.Height = 32;
            txtMouseIdle.Margin = new Thickness(0, 2, 0, 0);
            p1.Children.Add(lblMouseIdle);
            p1.Children.Add(txtMouseIdle);
            Grid.SetColumn(p1, 1);
            perfRow.Children.Add(p1);
            settingsTabControl.Children.Add(perfRow);

            lblMemoryMode = MakeFieldLabel();
            settingsTabControl.Children.Add(lblMemoryMode);
            var memRow = new Grid { Margin = new Thickness(0, 2, 0, 4) };
            memRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });
            memRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.92, GridUnitType.Star) });
            memRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.98, GridUnitType.Star) });

            cmbMemoryMode = new ComboBox { Height = 32, FontFamily = UiFont, FontSize = TileFontSize, Margin = new Thickness(0, 0, 6, 0) };
            btnClearMemory = MakeGlassButton(GlassInputBg, InkPrimary, false);
            btnClearMemory.Height = 32;
            btnClearMemory.Padding = new Thickness(8, 0, 8, 0);
            btnClearMemory.Margin = new Thickness(0, 0, 6, 0);
            btnClearMemory.Click += delegate
            {
                orchestrator.ClearMemory();
                ShowSubtitle(L10n.T("StatusMemoryCleared"), true);
            };
            btnClearLearning = MakeGlassButton(AppleBlueSoft, AppleBlue, false);
            btnClearLearning.Height = 32;
            btnClearLearning.Padding = new Thickness(8, 0, 8, 0);
            btnClearLearning.Click += delegate
            {
                orchestrator.ClearLearnedSkills();
                ShowSubtitle(L10n.T("StatusLearningCleared"), true);
            };
            Grid.SetColumn(cmbMemoryMode, 0);
            Grid.SetColumn(btnClearMemory, 1);
            Grid.SetColumn(btnClearLearning, 2);
            memRow.Children.Add(cmbMemoryMode);
            memRow.Children.Add(btnClearMemory);
            memRow.Children.Add(btnClearLearning);
            settingsTabControl.Children.Add(memRow);

            bodyHost.Children.Add(settingsTabApi);
            bodyHost.Children.Add(settingsTabVoice);
            bodyHost.Children.Add(settingsTabControl);

            // Row 3: Footer bar (always visible)
            var footerWrap = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            footerWrap.Children.Add(MakeGlassDivider());

            var footer = new Grid { Margin = new Thickness(0, 2, 0, 0) };
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            btnExitApp = MakeGlassButton(AppleRubySoft, AppleRuby, false);
            btnExitApp.Height = 32;
            btnExitApp.Padding = new Thickness(14, 0, 14, 0);
            btnExitApp.Click += delegate { Close(); };
            Grid.SetColumn(btnExitApp, 0);
            footer.Children.Add(btnExitApp);

            var creatorMark = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Opacity = 0.78,
                ToolTip = "by ZEL"
            };
            creatorMark.Children.Add(new TextBlock
            {
                Text = "by",
                FontFamily = UiFont,
                FontSize = 10.5,
                FontWeight = FontWeights.Medium,
                Foreground = InkMuted,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 1, 5, 0)
            });
            UIElement zelLogo = LoadWordmarkImage("creator-zel.png", 13.5);
            creatorMark.Children.Add(zelLogo);
            creatorMark.MouseEnter += delegate
            {
                AnimateOpacity(creatorMark, 1.0, 140, CubicOut(), null);
            };
            creatorMark.MouseLeave += delegate
            {
                AnimateOpacity(creatorMark, 0.78, 180, CubicOut(), null);
            };
            Grid.SetColumn(creatorMark, 1);
            footer.Children.Add(creatorMark);

            var rightBtns = new StackPanel { Orientation = Orientation.Horizontal };
            btnSaveSettings = MakeGlassButton(BrushOf(17, 24, 39, 232), Brushes.White, true);
            btnSaveSettings.Height = 32;
            btnSaveSettings.Padding = new Thickness(16, 0, 16, 0);
            btnSaveSettings.Margin = new Thickness(0, 0, 7, 0);
            btnSaveSettings.Click += delegate { SaveSettingsFromUi(); };

            btnCloseSettings = MakeGlassButton(GlassInputBg, InkPrimary, false);
            btnCloseSettings.Height = 32;
            btnCloseSettings.Padding = new Thickness(14, 0, 14, 0);
            btnCloseSettings.Click += delegate { SetSettingsOpen(false, true); };

            rightBtns.Children.Add(btnSaveSettings);
            rightBtns.Children.Add(btnCloseSettings);
            Grid.SetColumn(rightBtns, 2);
            footer.Children.Add(rightBtns);
            footerWrap.Children.Add(footer);

            Grid.SetRow(footerWrap, 3);
            mainGrid.Children.Add(footerWrap);

            SwitchSettingsTab(0, false);
            return card;
        }

        private Button MakeSettingsTabButton()
        {
            return new Button
            {
                Height = 28,
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = InkSecondary,
                FontFamily = UiFont,
                FontSize = TileFontSize,
                FontWeight = FontWeights.Medium,
                Cursor = Cursors.Hand,
                Padding = new Thickness(8, 0, 8, 0),
                Template = MakeRoundedButtonTemplate(14)
            };
        }

        private void SwitchSettingsTab(int tabIndex, bool animate)
        {
            if (tabIndex < 0) tabIndex = 0;
            if (tabIndex > 2) tabIndex = 2;
            activeSettingsTab = tabIndex;

            Button[] tabs = new[] { btnTabApi, btnTabVoice, btnTabControl };
            StackPanel[] panels = new[] { settingsTabApi, settingsTabVoice, settingsTabControl };
            for (int i = 0; i < 3; i++)
            {
                bool active = (i == tabIndex);
                if (tabs[i] != null)
                {
                    tabs[i].Background = active ? BrushOf(255, 255, 255, 232) : Brushes.Transparent;
                    tabs[i].BorderBrush = active ? BrushOf(255, 255, 255, 255) : Brushes.Transparent;
                    tabs[i].BorderThickness = new Thickness(active ? 1.0 : 0.0);
                    tabs[i].Foreground = active ? InkPrimary : InkSecondary;
                    tabs[i].FontWeight = active ? FontWeights.SemiBold : FontWeights.Medium;
                    tabs[i].Effect = active ? MakeLensShadow() : null;
                }
                if (panels[i] != null)
                {
                    if (active)
                    {
                        panels[i].Visibility = Visibility.Visible;
                        var tr = panels[i].RenderTransform as TranslateTransform;
                        if (animate && tr != null)
                        {
                            panels[i].Opacity = 0.0;
                            tr.Y = 4.0;
                            AnimateOpacity(panels[i], 1.0, 150, QuintOut(), null);
                            AnimateDouble(tr, TranslateTransform.YProperty, 0.0, 170, QuintOut(), null);
                        }
                        else
                        {
                            panels[i].BeginAnimation(UIElement.OpacityProperty, null);
                            panels[i].Opacity = 1.0;
                            if (tr != null)
                            {
                                tr.BeginAnimation(TranslateTransform.YProperty, null);
                                tr.Y = 0.0;
                            }
                        }
                    }
                    else
                    {
                        panels[i].Visibility = Visibility.Collapsed;
                    }
                }
            }
            if (settingsScroller != null)
                settingsScroller.ScrollToTop();
        }

        private void LoadConfigIntoUi()
        {
            txtBaseUrl.Text = config.BaseUrl;
            cmbModel.Text = config.ModelId;
            cmbSmartModel.Text = config.SmartModelId ?? "";
            txtApiKey.Password = config.GetApiKey();
            apiKeyDirty = false;
            pendingSafety = config.Safety;
            UpdateSafetyButtons();

            chkAllowControl.IsChecked = config.AllowDesktopControl;
            chkAllowWeb.IsChecked = config.AllowWebSearch;
            chkZeroSteal.IsChecked = config.ZeroStealCursor;
            string stt = AppConfig.NormalizeSttProvider(config.SttProvider);
            cmbSttProvider.SelectedIndex = SttProviderToIndex(stt);
            cmbSpeechLang.SelectedItem = config.SpeechLanguage;
            if (cmbSpeechLang.SelectedItem == null) cmbSpeechLang.SelectedIndex = 0;

            RefreshMicDevicesUi(config.MicDeviceIndex);
            cmbVoiceMode.SelectedIndex = VoiceModeToIndex(config.VoiceMode);
            cmbMemoryMode.SelectedIndex = AppConfig.NormalizeMemoryMode(config.MemoryMode) == "disk" ? 1 : 0;
            btnClearMemory.Content = L10n.F("MemoryClear", orchestrator.MemoryEpisodeCount);
            btnClearLearning.Content = L10n.F("LearnClear", orchestrator.LearnedCount);

            txtMouseIdle.Text = config.MouseIdleMs.ToString();
            cmbCaptureWidth.SelectedItem = config.MaxCaptureWidth.ToString();
            if (cmbCaptureWidth.SelectedItem == null) cmbCaptureWidth.SelectedIndex = 2;
            sldVad.Value = Math.Max(sldVad.Minimum, Math.Min(sldVad.Maximum, config.VadThreshold));
            lblVad.Text = L10n.T("VadLabel") + " (" + sldVad.Value.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) + ")";
            UpdateWorkModeVisuals(false);
        }

        private static int VoiceModeToIndex(string mode)
        {
            string m = AppConfig.NormalizeVoiceMode(mode);
            if (m == "wake") return 1;
            if (m == "ptt") return 2;
            return 0;
        }

        private static string IndexToVoiceMode(int idx)
        {
            if (idx == 1) return "wake";
            if (idx == 2) return "ptt";
            return "live";
        }

        private static int SttProviderToIndex(string stt)
        {
            if (stt == "local_turbo") return 0;
            if (stt == "cloud") return 1;
            if (stt == "local_small") return 2;
            return 3;
        }

        private static string IndexToSttProvider(int idx)
        {
            if (idx == 0) return "local_turbo";
            if (idx == 1) return "cloud";
            if (idx == 2) return "local_small";
            return "local_base";
        }

        private void RefreshMicDevicesUi(int selectedDeviceIndex)
        {
            micDevices = MicrophoneVad.ListDevices();
            cmbMicDevice.Items.Clear();
            cmbMicDevice.Items.Add(L10n.T("MicDefault"));
            int sel = 0;
            for (int i = 0; i < micDevices.Count; i++)
            {
                cmbMicDevice.Items.Add(micDevices[i].Name);
                if (micDevices[i].Index == selectedDeviceIndex)
                    sel = i + 1;
            }
            cmbMicDevice.SelectedIndex = sel;
        }

        private async void SaveSettingsFromUi()
        {
            config.BaseUrl = (txtBaseUrl.Text ?? "").Trim();
            string rawModel = (cmbModel.Text ?? "").Trim();
            int tagIdx = rawModel.IndexOf("  [vision]", StringComparison.Ordinal);
            if (tagIdx > 0) rawModel = rawModel.Substring(0, tagIdx).Trim();
            config.ModelId = rawModel;
            cmbModel.Text = rawModel;

            string rawSmart = (cmbSmartModel.Text ?? "").Trim();
            int smartTagIdx = rawSmart.IndexOf("  [vision]", StringComparison.Ordinal);
            if (smartTagIdx > 0) rawSmart = rawSmart.Substring(0, smartTagIdx).Trim();
            config.SmartModelId = rawSmart;
            cmbSmartModel.Text = rawSmart;

            if (apiKeyDirty)
            {
                config.SetApiKey(txtApiKey.Password);
                apiKeyDirty = false;
            }

            config.Safety = pendingSafety;
            config.AllowDesktopControl = chkAllowControl.IsChecked == true;
            config.AllowWebSearch = chkAllowWeb.IsChecked == true;
            config.ZeroStealCursor = chkZeroSteal.IsChecked == true;

            string newStt = IndexToSttProvider(cmbSttProvider.SelectedIndex);
            string newLang = (cmbSpeechLang.SelectedItem as string) ?? "auto";
            bool whisperChanged = !string.Equals(config.SttProvider, newStt, StringComparison.OrdinalIgnoreCase) ||
                                  !string.Equals(config.SpeechLanguage, newLang, StringComparison.OrdinalIgnoreCase);
            config.SttProvider = newStt;
            config.WhisperModel = ResolveWhisperPref(newStt);
            config.SpeechLanguage = newLang;

            int newMicIdx = -1;
            if (cmbMicDevice.SelectedIndex > 0 && cmbMicDevice.SelectedIndex - 1 < micDevices.Count)
                newMicIdx = micDevices[cmbMicDevice.SelectedIndex - 1].Index;
            bool micChanged = newMicIdx != config.MicDeviceIndex;
            config.MicDeviceIndex = newMicIdx;
            mic.DeviceIndex = newMicIdx;

            string newVoiceMode = IndexToVoiceMode(cmbVoiceMode.SelectedIndex);
            bool voiceModeChanged = !string.Equals(AppConfig.NormalizeVoiceMode(config.VoiceMode), newVoiceMode, StringComparison.OrdinalIgnoreCase);
            config.VoiceMode = newVoiceMode;

            string newMemMode = cmbMemoryMode.SelectedIndex == 1 ? "disk" : "ram";
            config.MemoryMode = newMemMode;
            orchestrator.SetMemoryMode(newMemMode);

            int idleMs;
            if (int.TryParse((txtMouseIdle.Text ?? "").Trim(), out idleMs))
                config.MouseIdleMs = Math.Max(100, Math.Min(2000, idleMs));

            int capW;
            if (int.TryParse(cmbCaptureWidth.SelectedItem as string, out capW))
                config.MaxCaptureWidth = capW;

            config.VadThreshold = sldVad.Value;
            mic.VadThreshold = config.VadThreshold;

            orchestrator.ReconfigureStream();
            config.Save();
            SetSettingsOpen(false, true);
            ShowSubtitle(L10n.T("StatusSettingsSaved"), true);

            if (voiceModeChanged && liveSessionActive)
            {
                mic.PushToTalkMode = (config.VoiceMode == "ptt");
                pttWasDown = false;
                wakeFollowUpUntilUtc = DateTime.MinValue;
                if (config.VoiceMode == "ptt") pttPollTimer.Start();
                else pttPollTimer.Stop();
                txtStatusMini.Text = GetIdleLiveStatusText();
                UpdateMicVisuals(true);
            }

            if (micChanged && liveSessionActive)
            {
                mic.Stop();
                mic.StartContinuous();
            }

            if (whisperChanged && newStt != "cloud" && whisper.IsAvailable)
            {
                try { await whisper.EnsureStartedAsync(config.SpeechLanguage, config.WhisperModel, CancellationToken.None); }
                catch { }
            }
        }

        private async Task FetchModelsAsync()
        {
            string url = (txtBaseUrl.Text ?? "").Trim();
            string key = apiKeyDirty ? txtApiKey.Password : config.GetApiKey();
            btnFetchModels.IsEnabled = false;
            ShowSubtitle(L10n.T("StatusModelsLoading"), false);
            try
            {
                List<ModelInfoItem> models = await ApiClient.FetchModelsAsync(url, key, CancellationToken.None);
                string prev = cmbModel.Text;
                string prevSmart = cmbSmartModel.Text;
                cmbModel.Items.Clear();
                cmbSmartModel.Items.Clear();
                int visionCount = 0;
                for (int i = 0; i < models.Count; i++)
                {
                    if (models[i].SupportsVision) visionCount++;
                    string itemText = models[i].ToString();
                    cmbModel.Items.Add(itemText);
                    cmbSmartModel.Items.Add(itemText);
                }
                cmbModel.Text = prev;
                cmbSmartModel.Text = prevSmart;
                cmbModel.IsDropDownOpen = models.Count > 0;
                ShowSubtitle(L10n.F("StatusModelsLoaded", models.Count, visionCount), true);
            }
            catch (ApiException ex)
            {
                ShowSubtitle(ex.Message, true);
            }
            catch
            {
                ShowSubtitle(L10n.T("ErrNetwork"), true);
            }
            finally
            {
                btnFetchModels.IsEnabled = true;
            }
        }

        private void UpdateSafetyButtons()
        {
            StyleSafetyButton(btnSafetyReview, pendingSafety == SafetyLevel.RequestReview, AppleAmber, AppleAmberSoft);
            StyleSafetyButton(btnSafetyAuto, pendingSafety == SafetyLevel.Auto, AppleBlue, AppleBlueSoft);
            StyleSafetyButton(btnSafetyTurbo, pendingSafety == SafetyLevel.Turbo, AppleRuby, AppleRubySoft);
        }

        private static void StyleSafetyButton(Button btn, bool active, SolidColorBrush accent, SolidColorBrush softBg)
        {
            btn.Background = active ? accent : softBg;
            btn.Foreground = active ? Brushes.White : InkSecondary;
            btn.BorderBrush = active ? accent : GlassRimSubtle;
            btn.BorderThickness = new Thickness(1);
        }

        private void ApplyLocalization()
        {
            Title = L10n.T("AppTitle");
            txtPlaceholder.Text = L10n.T("InputPlaceholder");
            btnSettings.ToolTip = L10n.T("SettingsTip");
            btnApprove.Content = L10n.T("Approve");
            btnReject.Content = L10n.T("Reject");

            lblSettingsTitle.Text = L10n.T("SettingsTitle");
            btnLang.Content = L10n.Language.ToUpperInvariant();
            if (btnTabApi != null) btnTabApi.Content = L10n.T("TabApi");
            if (btnTabVoice != null) btnTabVoice.Content = L10n.T("TabVoice");
            if (btnTabControl != null) btnTabControl.Content = L10n.T("TabControl");
            lblPresets.Text = L10n.T("PresetsLabel");
            btnPresetLocal.Content = L10n.T("PresetLocal");
            lblBaseUrl.Text = L10n.T("BaseUrlLabel");
            lblApiKey.Text = L10n.T("ApiKeyLabel");
            lblModel.Text = L10n.T("ModelLabel");
            lblSmartModel.Text = L10n.T("SmartModelLabel");
            btnFetchModels.Content = L10n.T("LoadModels");

            lblSafety.Text = L10n.T("SafetyLabel");
            btnSafetyReview.Content = L10n.T("SafetyReview");
            btnSafetyAuto.Content = L10n.T("SafetyAuto");
            btnSafetyTurbo.Content = L10n.T("SafetyTurbo");
            btnSafetyReview.ToolTip = L10n.T("SafetyReviewTip");
            btnSafetyAuto.ToolTip = L10n.T("SafetyAutoTip");
            btnSafetyTurbo.ToolTip = L10n.T("SafetyTurboTip");

            chkAllowControl.Content = L10n.T("AllowControlLabel");
            chkAllowWeb.Content = L10n.T("AllowWebLabel");
            chkZeroSteal.Content = L10n.T("ZeroStealLabel");
            btnClearLearning.Content = L10n.F("LearnClear", orchestrator.LearnedCount);

            lblStt.Text = L10n.T("SttLabel");
            int prevIdx = cmbSttProvider.SelectedIndex;
            cmbSttProvider.Items.Clear();
            cmbSttProvider.Items.Add(L10n.T("SttLocalTurbo"));
            cmbSttProvider.Items.Add(L10n.T("SttCloud"));
            cmbSttProvider.Items.Add(L10n.T("SttLocalSmall"));
            cmbSttProvider.Items.Add(L10n.T("SttLocalBase"));
            string stt = AppConfig.NormalizeSttProvider(config.SttProvider);
            cmbSttProvider.SelectedIndex = prevIdx >= 0 ? prevIdx : SttProviderToIndex(stt);

            lblMicDevice.Text = L10n.T("MicDeviceLabel");
            RefreshMicDevicesUi(config.MicDeviceIndex);

            lblVoiceMode.Text = L10n.T("VoiceModeLabel");
            int prevVm = cmbVoiceMode.SelectedIndex;
            cmbVoiceMode.Items.Clear();
            cmbVoiceMode.Items.Add(L10n.T("VoiceModeLive"));
            cmbVoiceMode.Items.Add(L10n.T("VoiceModeWake"));
            cmbVoiceMode.Items.Add(L10n.T("VoiceModePtt"));
            cmbVoiceMode.SelectedIndex = prevVm >= 0 ? prevVm : VoiceModeToIndex(config.VoiceMode);

            lblMemoryMode.Text = L10n.T("MemoryModeLabel");
            int prevMem = cmbMemoryMode.SelectedIndex;
            cmbMemoryMode.Items.Clear();
            cmbMemoryMode.Items.Add(L10n.T("MemoryRam"));
            cmbMemoryMode.Items.Add(L10n.T("MemoryDisk"));
            cmbMemoryMode.SelectedIndex = prevMem >= 0 ? prevMem : (AppConfig.NormalizeMemoryMode(config.MemoryMode) == "disk" ? 1 : 0);
            btnClearMemory.Content = L10n.F("MemoryClear", orchestrator.MemoryEpisodeCount);

            lblSpeechLang.Text = L10n.T("SpeechLangLabel");
            lblMouseIdle.Text = L10n.T("MouseIdleLabel");
            lblCaptureW.Text = L10n.T("CaptureWidthLabel");
            lblVad.Text = L10n.T("VadLabel") + " (" + sldVad.Value.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) + ")";

            btnSaveSettings.Content = L10n.T("SaveSettings");
            btnCloseSettings.Content = L10n.T("CloseSettings");
            btnExitApp.Content = L10n.T("ExitApp");
            if (lblModeFlash != null) lblModeFlash.Text = L10n.T("ModeFlash");
            if (lblModeWork != null) lblModeWork.Text = L10n.T("ModeWork");
            if (btnModeFlash != null) btnModeFlash.ToolTip = L10n.T("ModeFlashTip");
            if (btnModeWork != null) btnModeWork.ToolTip = L10n.T("ModeWorkTip");
            if (btnMicMute != null) btnMicMute.ToolTip = isMicMuted ? L10n.T("MicUnmuteTip") : L10n.T("MicMuteTip");
            UpdateWorkModeVisuals(false);
            UpdateMicVisuals(false);
        }

        // ------------------------------------------------------------------
        // Asset Loading & 60 FPS Liquid Morph Animation Helpers
        // ------------------------------------------------------------------

        private UIElement LoadWordmarkImage(string fileName, double height)
        {
            string assetPath = System.IO.Path.Combine(appDir ?? "", "ui_assets", fileName);
            if (System.IO.File.Exists(assetPath))
            {
                try
                {
                    int decodeH = Math.Max(32, Math.Min(128, (int)Math.Ceiling(height * 3.0)));
                    string cacheKey = "wm|" + fileName + "|" + decodeH;
                    BitmapImage bmp;
                    lock (IconCacheGate)
                    {
                        if (!IconCache.TryGetValue(cacheKey, out bmp))
                        {
                            bmp = new BitmapImage();
                            bmp.BeginInit();
                            bmp.CacheOption = BitmapCacheOption.OnLoad;
                            bmp.DecodePixelHeight = decodeH;
                            bmp.UriSource = new Uri(assetPath, UriKind.Absolute);
                            bmp.EndInit();
                            bmp.Freeze();
                            IconCache[cacheKey] = bmp;
                        }
                    }
                    var img = new Image
                    {
                        Source = bmp,
                        Height = height,
                        Stretch = Stretch.Uniform,
                        VerticalAlignment = VerticalAlignment.Center,
                        HorizontalAlignment = HorizontalAlignment.Left
                    };
                    RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                    return img;
                }
                catch { }
            }
            return new TextBlock
            {
                Text = L10n.T("AppTitle"),
                Foreground = InkPrimary,
                FontFamily = UiFont,
                FontWeight = FontWeights.SemiBold,
                FontSize = 16.0,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        private UIElement LoadUiAssetImage(string fileName, double width, double height, string fallbackPathData)
        {
            string assetPath = System.IO.Path.Combine(appDir ?? "", "ui_assets", fileName);
            if (System.IO.File.Exists(assetPath))
            {
                try
                {
                    int decodePx = Math.Max(16, Math.Min(512, (int)Math.Ceiling(Math.Max(width, height) * 2.0)));
                    string cacheKey = fileName + "|" + decodePx;
                    BitmapImage bmp;
                    lock (IconCacheGate)
                    {
                        if (!IconCache.TryGetValue(cacheKey, out bmp))
                        {
                            bmp = new BitmapImage();
                            bmp.BeginInit();
                            bmp.CacheOption = BitmapCacheOption.OnLoad;
                            bmp.DecodePixelWidth = decodePx;
                            bmp.UriSource = new Uri(assetPath, UriKind.Absolute);
                            bmp.EndInit();
                            bmp.Freeze();
                            IconCache[cacheKey] = bmp;
                        }
                    }
                    var img = new Image
                    {
                        Source = bmp,
                        Width = width,
                        Height = height,
                        VerticalAlignment = VerticalAlignment.Center,
                        HorizontalAlignment = HorizontalAlignment.Center
                    };
                    RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                    return img;
                }
                catch { }
            }
            return new Path
            {
                Data = Geometry.Parse(fallbackPathData),
                Stroke = InkPrimary,
                Fill = InkPrimary,
                StrokeThickness = 1.6,
                StrokeLineJoin = PenLineJoin.Round,
                Width = width,
                Height = height,
                Stretch = Stretch.Uniform,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
        }

        private static void AnimateLiquidSwap(
            FrameworkElement outEl, FrameworkElement inEl,
            RotateTransform outRot, RotateTransform inRot,
            ScaleTransform outScale, ScaleTransform inScale,
            double rotateDeg, int ms, bool animate)
        {
            if (!animate)
            {
                outEl.BeginAnimation(UIElement.OpacityProperty, null);
                inEl.BeginAnimation(UIElement.OpacityProperty, null);
                outEl.Opacity = 0.0;
                inEl.Opacity = 1.0;
                outEl.Effect = null;
                inEl.Effect = null;
                if (outScale != null)
                {
                    outScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                    outScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                    outScale.ScaleX = 0.74;
                    outScale.ScaleY = 0.74;
                }
                if (inScale != null)
                {
                    inScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                    inScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                    inScale.ScaleX = 1.0;
                    inScale.ScaleY = 1.0;
                }
                if (outRot != null)
                {
                    outRot.BeginAnimation(RotateTransform.AngleProperty, null);
                    outRot.Angle = rotateDeg;
                }
                if (inRot != null)
                {
                    inRot.BeginAnimation(RotateTransform.AngleProperty, null);
                    inRot.Angle = 0.0;
                }
                return;
            }

            // Blur bridge creates authentic liquid-glass flow melt between two icons
            var outBlur = outEl.Effect as BlurEffect ?? new BlurEffect { Radius = 0.0, KernelType = KernelType.Gaussian };
            var inBlur = inEl.Effect as BlurEffect ?? new BlurEffect { Radius = 4.2, KernelType = KernelType.Gaussian };
            outEl.Effect = outBlur;
            inEl.Effect = inBlur;

            AnimateDouble(outBlur, BlurEffect.RadiusProperty, 4.2, ms, CubicOut(), null);
            AnimateDouble(inBlur, BlurEffect.RadiusProperty, 0.0, ms, QuintOut(), delegate
            {
                if (inEl.Opacity > 0.9)
                    inEl.Effect = null;
            });

            AnimateOpacity(outEl, 0.0, ms - 20, CubicOut(), delegate
            {
                if (outEl.Opacity <= 0.02)
                    outEl.Effect = null;
            });
            AnimateOpacity(inEl, 1.0, ms, QuintOut(), null);

            if (outScale != null)
            {
                AnimateDouble(outScale, ScaleTransform.ScaleXProperty, 0.74, ms, CubicOut(), null);
                AnimateDouble(outScale, ScaleTransform.ScaleYProperty, 0.74, ms, CubicOut(), null);
            }
            if (inScale != null)
            {
                AnimateDouble(inScale, ScaleTransform.ScaleXProperty, 1.0, ms, QuintOut(), null);
                AnimateDouble(inScale, ScaleTransform.ScaleYProperty, 1.0, ms, QuintOut(), null);
            }

            if (Math.Abs(rotateDeg) > 0.1)
            {
                if (outRot != null)
                    AnimateDouble(outRot, RotateTransform.AngleProperty, rotateDeg, ms, CubicOut(), null);
                if (inRot != null)
                {
                    inRot.Angle = -rotateDeg * 0.75;
                    AnimateDouble(inRot, RotateTransform.AngleProperty, 0.0, ms, QuintOut(), null);
                }
            }
        }

        private static void AttachLiquidPressHover(Button btn, ScaleTransform scale)
        {
            btn.MouseEnter += delegate
            {
                AnimateDouble(scale, ScaleTransform.ScaleXProperty, 1.06, 130, CubicOut(), null);
                AnimateDouble(scale, ScaleTransform.ScaleYProperty, 1.06, 130, CubicOut(), null);
            };
            btn.MouseLeave += delegate
            {
                AnimateDouble(scale, ScaleTransform.ScaleXProperty, 1.0, 140, CubicOut(), null);
                AnimateDouble(scale, ScaleTransform.ScaleYProperty, 1.0, 140, CubicOut(), null);
            };
            btn.PreviewMouseLeftButtonDown += delegate
            {
                AnimateDouble(scale, ScaleTransform.ScaleXProperty, 0.93, 95, CubicOut(), null);
                AnimateDouble(scale, ScaleTransform.ScaleYProperty, 0.93, 95, CubicOut(), null);
            };
            btn.PreviewMouseLeftButtonUp += delegate
            {
                double target = btn.IsMouseOver ? 1.06 : 1.0;
                AnimateDouble(scale, ScaleTransform.ScaleXProperty, target, 130, CubicOut(), null);
                AnimateDouble(scale, ScaleTransform.ScaleYProperty, target, 130, CubicOut(), null);
            };
        }

        private static void AnimateOpacity(UIElement el, double to, int ms, IEasingFunction ease, EventHandler onDone)
        {
            var anim = new DoubleAnimation(to, new Duration(TimeSpan.FromMilliseconds(Math.Max(1, ms))));
            anim.EasingFunction = ease;
            if (onDone != null) anim.Completed += onDone;
            el.BeginAnimation(UIElement.OpacityProperty, anim, HandoffBehavior.SnapshotAndReplace);
        }

        private static void AnimateDouble(IAnimatable target, DependencyProperty prop, double to, int ms, IEasingFunction ease, EventHandler onDone)
        {
            var anim = new DoubleAnimation(to, new Duration(TimeSpan.FromMilliseconds(Math.Max(1, ms))));
            anim.EasingFunction = ease;
            if (onDone != null) anim.Completed += onDone;
            target.BeginAnimation(prop, anim, HandoffBehavior.SnapshotAndReplace);
        }

        private static IEasingFunction QuintOut()
        {
            return new QuinticEase { EasingMode = EasingMode.EaseOut };
        }

        private static IEasingFunction CubicOut()
        {
            return new CubicEase { EasingMode = EasingMode.EaseOut };
        }

        private static IEasingFunction CrispPop()
        {
            return new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.25 };
        }

        // ------------------------------------------------------------------
        // Apple Liquid Glass Brushes, Templates & Styles
        // ------------------------------------------------------------------

        private void OnWindowLocationChanged(object sender, EventArgs e)
        {
            if (backdropSuspendedForPreview) return;
            DateTime now = DateTime.UtcNow;
            if ((now - lastDragBackdropUtc).TotalMilliseconds < 48) return;
            lastDragBackdropUtc = now;
            backdropStaticStreak = 0;
            RefreshFrostedBackdrops(false);
        }

        private void RefreshFrostedBackdrops(bool force)
        {
            if (backdropSuspendedForPreview || !IsVisible || WindowState == WindowState.Minimized) return;
            PresentationSource src = PresentationSource.FromVisual(this);
            if (src == null || src.CompositionTarget == null) return;
            if (Interlocked.CompareExchange(ref backdropInFlight, 1, 0) != 0) return;

            bool hasPill = false;
            int px = 0, py = 0, pw = 0, ph = 0;
            ulong prevPillHash = force ? 0UL : lastPillBackdropHash;

            bool hasSub = false;
            int sx = 0, sy = 0, sw = 0, sh = 0;
            ulong prevSubHash = force ? 0UL : lastSubBackdropHash;

            bool hasSet = false;
            int tx = 0, ty = 0, tw = 0, th = 0;
            ulong prevSetHash = force ? 0UL : lastSettingsBackdropHash;

            try
            {
                if (pillBorder != null && pillBorder.ActualWidth > 4 && pillBorder.ActualHeight > 4)
                {
                    Point tl = pillBorder.PointToScreen(new Point(0, 0));
                    Point br = pillBorder.PointToScreen(new Point(pillBorder.ActualWidth, pillBorder.ActualHeight));
                    px = (int)Math.Round(tl.X);
                    py = (int)Math.Round(tl.Y);
                    pw = Math.Max(4, (int)Math.Round(br.X - tl.X));
                    ph = Math.Max(4, (int)Math.Round(br.Y - tl.Y));
                    hasPill = true;
                }
                if (subtitleBubble != null && subtitleBubble.Visibility == Visibility.Visible &&
                    subtitleBubble.ActualWidth > 4 && subtitleBubble.ActualHeight > 4)
                {
                    Point tl = subtitleBubble.PointToScreen(new Point(0, 0));
                    Point br = subtitleBubble.PointToScreen(new Point(subtitleBubble.ActualWidth, subtitleBubble.ActualHeight));
                    sx = (int)Math.Round(tl.X);
                    sy = (int)Math.Round(tl.Y);
                    sw = Math.Max(4, (int)Math.Round(br.X - tl.X));
                    sh = Math.Max(4, (int)Math.Round(br.Y - tl.Y));
                    hasSub = true;
                }
                if (settingsCard != null && settingsCard.Visibility == Visibility.Visible &&
                    settingsCard.ActualWidth > 4 && settingsCard.ActualHeight > 4)
                {
                    Point tl = settingsCard.PointToScreen(new Point(0, 0));
                    Point br = settingsCard.PointToScreen(new Point(settingsCard.ActualWidth, settingsCard.ActualHeight));
                    tx = (int)Math.Round(tl.X);
                    ty = (int)Math.Round(tl.Y);
                    tw = Math.Max(4, (int)Math.Round(br.X - tl.X));
                    th = Math.Max(4, (int)Math.Round(br.Y - tl.Y));
                    hasSet = true;
                }
            }
            catch
            {
                Interlocked.Exchange(ref backdropInFlight, 0);
                return;
            }

            if (!hasPill && !hasSub && !hasSet)
            {
                Interlocked.Exchange(ref backdropInFlight, 0);
                return;
            }

            int gpuTier = DeviceProfile.Current.GpuTier;
            bool onBattery = DeviceProfile.Current.IsOnBattery();
            int ds = DeviceProfile.ComputeBackdropDownsample(gpuTier);
            int cpuBlurPasses = gpuTier <= 0 ? 2 : 0;
            int activeMs, idleMs;
            DeviceProfile.ComputeBackdropPollIntervals(gpuTier, onBattery, out activeMs, out idleMs);

            Task bgTask = Task.Run(() =>
            {
                ScreenCapture.BackdropSample pillSample = null;
                ScreenCapture.BackdropSample subSample = null;
                ScreenCapture.BackdropSample setSample = null;
                try
                {
                    if (hasPill)
                        pillSample = ScreenCapture.CaptureBackdropRegionIfChanged(px, py, pw, ph, 18, ds, cpuBlurPasses, prevPillHash);
                    if (hasSub)
                        subSample = ScreenCapture.CaptureBackdropRegionIfChanged(sx, sy, sw, sh, 16, ds, cpuBlurPasses, prevSubHash);
                    if (hasSet)
                        setSample = ScreenCapture.CaptureBackdropRegionIfChanged(tx, ty, tw, th, 20, ds, cpuBlurPasses, prevSetHash);
                }
                catch { }

                try
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        try
                        {
                            if (backdropSuspendedForPreview || !IsVisible) return;

                            bool anyChanged = false;
                            double avgLuma = -1.0;

                            if (pillSample != null)
                            {
                                avgLuma = pillSample.AvgLuma;
                                if (!pillSample.Unchanged && pillSample.BgraPixels != null && pillBackdropImg != null)
                                {
                                    lastPillBackdropHash = pillSample.QuickHash;
                                    BitmapSource bmp = BitmapSource.Create(
                                        pillSample.Width, pillSample.Height, 96, 96,
                                        PixelFormats.Bgra32, null, pillSample.BgraPixels, pillSample.Stride);
                                    bmp.Freeze();
                                    pillBackdropImg.Source = bmp;
                                    anyChanged = true;
                                }
                            }
                            if (subSample != null)
                            {
                                if (avgLuma < 0) avgLuma = subSample.AvgLuma;
                                if (!subSample.Unchanged && subSample.BgraPixels != null && subBackdropImg != null)
                                {
                                    lastSubBackdropHash = subSample.QuickHash;
                                    BitmapSource bmp = BitmapSource.Create(
                                        subSample.Width, subSample.Height, 96, 96,
                                        PixelFormats.Bgra32, null, subSample.BgraPixels, subSample.Stride);
                                    bmp.Freeze();
                                    subBackdropImg.Source = bmp;
                                    anyChanged = true;
                                }
                            }
                            if (setSample != null)
                            {
                                if (!setSample.Unchanged && setSample.BgraPixels != null && settingsBackdropImg != null)
                                {
                                    lastSettingsBackdropHash = setSample.QuickHash;
                                    BitmapSource bmp = BitmapSource.Create(
                                        setSample.Width, setSample.Height, 96, 96,
                                        PixelFormats.Bgra32, null, setSample.BgraPixels, setSample.Stride);
                                    bmp.Freeze();
                                    settingsBackdropImg.Source = bmp;
                                    anyChanged = true;
                                }
                            }

                            if (avgLuma >= 0)
                                ApplyAdaptiveGlassContrast(avgLuma, force);

                            if (backdropTimer != null)
                            {
                                if (anyChanged || force)
                                {
                                    backdropStaticStreak = 0;
                                    TimeSpan want = TimeSpan.FromMilliseconds(activeMs);
                                    if (backdropTimer.Interval != want) backdropTimer.Interval = want;
                                }
                                else
                                {
                                    backdropStaticStreak++;
                                    if (backdropStaticStreak >= 3)
                                    {
                                        TimeSpan want = TimeSpan.FromMilliseconds(idleMs);
                                        if (backdropTimer.Interval != want) backdropTimer.Interval = want;
                                    }
                                }
                            }
                        }
                        finally
                        {
                            Interlocked.Exchange(ref backdropInFlight, 0);
                        }
                    }), DispatcherPriority.Background);
                }
                catch
                {
                    Interlocked.Exchange(ref backdropInFlight, 0);
                }
            });
            GC.KeepAlive(bgTask);
        }

        private void ApplyAdaptiveGlassContrast(double avgLuma, bool force)
        {
            bool nextLight = isLightBackdrop;
            if (force)
                nextLight = avgLuma >= 148.0;
            else if (!isLightBackdrop && avgLuma >= 156.0)
                nextLight = true;
            else if (isLightBackdrop && avgLuma <= 140.0)
                nextLight = false;

            bool changed = force || (nextLight != isLightBackdrop);
            isLightBackdrop = nextLight;
            if (!changed) return;

            bool isWork = AppConfig.NormalizeWorkMode(config.WorkMode) == "work";
            if (isLightBackdrop)
            {
                if (pillFrostVeil != null)
                    pillFrostVeil.Background = BrushOf(238, 242, 248, 136);
                if (subFrostVeil != null)
                    subFrostVeil.Background = BrushOf(238, 242, 248, 142);
                if (txtPrompt != null)
                {
                    txtPrompt.Foreground = InkPrimary;
                    txtPrompt.CaretBrush = AppleBlue;
                    txtPrompt.Effect = null;
                }
                if (txtPlaceholder != null)
                {
                    txtPlaceholder.Foreground = InkMuted;
                    txtPlaceholder.Effect = null;
                }
                if (txtSubtitle != null)
                {
                    txtSubtitle.Foreground = InkPrimary;
                    txtSubtitle.Effect = null;
                }
                if (txtStatusMini != null)
                {
                    txtStatusMini.Foreground = InkSecondary;
                    txtStatusMini.Effect = null;
                }
            }
            else
            {
                if (pillFrostVeil != null)
                    pillFrostVeil.Background = BrushOf(240, 245, 255, 62);
                if (subFrostVeil != null)
                    subFrostVeil.Background = BrushOf(240, 245, 255, 62);
                if (txtPrompt != null)
                {
                    txtPrompt.Foreground = Brushes.White;
                    txtPrompt.CaretBrush = BrushOf(56, 189, 248, 255);
                    txtPrompt.Effect = MakeLegibilityShadow(0.45);
                }
                if (txtPlaceholder != null)
                {
                    txtPlaceholder.Foreground = BrushOf(241, 245, 249, 200);
                    txtPlaceholder.Effect = MakeLegibilityShadow(0.35);
                }
                if (txtSubtitle != null)
                {
                    txtSubtitle.Foreground = Brushes.White;
                    txtSubtitle.Effect = MakeLegibilityShadow(0.45);
                }
                if (txtStatusMini != null)
                {
                    txtStatusMini.Foreground = BrushOf(226, 232, 240, 225);
                    txtStatusMini.Effect = MakeLegibilityShadow(0.35);
                }
            }

            if (subtitleBubble != null)
                subtitleBubble.BorderBrush = MakePillHairlineBorder(false);
            if (!liveSessionActive && pillBorder != null)
                pillBorder.BorderBrush = MakePillHairlineBorder(isWork);
            UpdateModeLensPaletteOnly();
        }

        private SolidColorBrush MakePillHairlineBorder(bool isWork)
        {
            if (isWork)
                return BrushOf(245, 158, 11, 175);
            if (isLightBackdrop)
                return BrushOf(15, 23, 42, 42);
            return BrushOf(255, 255, 255, 95);
        }

        internal FrameworkElement GetPillElementForPreview() { return pillBorder; }
        internal FrameworkElement GetSubtitleElementForPreview() { return subtitleBubble; }
        internal FrameworkElement GetSettingsElementForPreview() { return settingsCard; }

        internal void ApplyPreviewBackdrop(BitmapSource pillBg, BitmapSource subBg, BitmapSource settingsBg, double avgLuma)
        {
            if (pillBackdropImg != null && pillBg != null) pillBackdropImg.Source = pillBg;
            if (subBackdropImg != null && subBg != null) subBackdropImg.Source = subBg;
            if (settingsBackdropImg != null && settingsBg != null) settingsBackdropImg.Source = settingsBg;
            ApplyAdaptiveGlassContrast(avgLuma, true);
        }

        private static LinearGradientBrush MakeSettingsFrostVeilBrush()
        {
            var br = new LinearGradientBrush
            {
                StartPoint = new Point(0.5, 0.0),
                EndPoint = new Point(0.5, 1.0)
            };
            br.GradientStops.Add(new GradientStop(Color.FromArgb(198, 255, 255, 255), 0.0));
            br.GradientStops.Add(new GradientStop(Color.FromArgb(168, 242, 247, 255), 0.50));
            br.GradientStops.Add(new GradientStop(Color.FromArgb(184, 236, 243, 253), 1.0));
            br.Freeze();
            return br;
        }

        private static LinearGradientBrush MakeSettingsGlassBorder()
        {
            var br = new LinearGradientBrush
            {
                StartPoint = new Point(0.2, 0.0),
                EndPoint = new Point(0.8, 1.0)
            };
            br.GradientStops.Add(new GradientStop(Color.FromArgb(245, 255, 255, 255), 0.0));
            br.GradientStops.Add(new GradientStop(Color.FromArgb(128, 255, 255, 255), 0.45));
            br.GradientStops.Add(new GradientStop(Color.FromArgb(72, 15, 23, 42), 0.78));
            br.GradientStops.Add(new GradientStop(Color.FromArgb(196, 255, 255, 255), 1.0));
            br.Freeze();
            return br;
        }

        private static LinearGradientBrush MakeLiquidGlassFill()
        {
            var br = new LinearGradientBrush
            {
                StartPoint = new Point(0.5, 0.0),
                EndPoint = new Point(0.5, 1.0)
            };
            // True crystal-clear translucent Apple Liquid Glass so wallpaper shines straight through
            br.GradientStops.Add(new GradientStop(Color.FromArgb(104, 255, 255, 255), 0.0));  // 41% specular crest
            br.GradientStops.Add(new GradientStop(Color.FromArgb(52, 236, 245, 255), 0.30));  // 20% clear glass body
            br.GradientStops.Add(new GradientStop(Color.FromArgb(44, 224, 238, 255), 0.78));  // 17% clear core
            br.GradientStops.Add(new GradientStop(Color.FromArgb(80, 244, 250, 255), 1.0));   // 31% bottom caustic
            br.Freeze();
            return br;
        }

        private static LinearGradientBrush MakeClearSubtitleFill()
        {
            var br = new LinearGradientBrush
            {
                StartPoint = new Point(0.5, 0.0),
                EndPoint = new Point(0.5, 1.0)
            };
            br.GradientStops.Add(new GradientStop(Color.FromArgb(118, 255, 255, 255), 0.0));
            br.GradientStops.Add(new GradientStop(Color.FromArgb(62, 232, 242, 255), 0.55));
            br.GradientStops.Add(new GradientStop(Color.FromArgb(88, 240, 246, 255), 1.0));
            br.Freeze();
            return br;
        }

        private static LinearGradientBrush MakeLiquidCardFill()
        {
            var br = new LinearGradientBrush
            {
                StartPoint = new Point(0.5, 0.0),
                EndPoint = new Point(0.5, 1.0)
            };
            br.GradientStops.Add(new GradientStop(Color.FromArgb(214, 255, 255, 255), 0.0));
            br.GradientStops.Add(new GradientStop(Color.FromArgb(192, 240, 246, 254), 1.0));
            br.Freeze();
            return br;
        }

        private static DropShadowEffect CreateFrozenShadow(Color color, double blur, double depth, double opacity)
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

        private static DropShadowEffect MakeLegibilityShadow(double opacity)
        {
            if (!DeviceProfile.ShouldUseHardwareEffects(DeviceProfile.Current.GpuTier))
                return null;
            return opacity >= 0.40 ? SharedLegibilityStrong : SharedLegibilitySoft;
        }

        private static DropShadowEffect MakeLegibilityHalo()
        {
            if (!DeviceProfile.ShouldUseHardwareEffects(DeviceProfile.Current.GpuTier))
                return null;
            return SharedLegibilityHalo;
        }

        private static DropShadowEffect MakeLensShadow()
        {
            if (!DeviceProfile.ShouldUseHardwareEffects(DeviceProfile.Current.GpuTier))
                return null;
            return SharedLensShadow;
        }

        private static LinearGradientBrush MakeModeTrackBorder(bool lightBg)
        {
            var br = new LinearGradientBrush
            {
                StartPoint = new Point(0.5, 0.0),
                EndPoint = new Point(0.5, 1.0)
            };
            if (lightBg)
            {
                br.GradientStops.Add(new GradientStop(Color.FromArgb(56, 15, 23, 42), 0.0));
                br.GradientStops.Add(new GradientStop(Color.FromArgb(32, 15, 23, 42), 0.48));
                br.GradientStops.Add(new GradientStop(Color.FromArgb(204, 255, 255, 255), 1.0));
            }
            else
            {
                br.GradientStops.Add(new GradientStop(Color.FromArgb(42, 255, 255, 255), 0.0));
                br.GradientStops.Add(new GradientStop(Color.FromArgb(54, 255, 255, 255), 0.50));
                br.GradientStops.Add(new GradientStop(Color.FromArgb(98, 255, 255, 255), 1.0));
            }
            br.Freeze();
            return br;
        }

        private static RadialGradientBrush MakeLensDomeBrush(bool lightBg)
        {
            var br = new RadialGradientBrush
            {
                Center = new Point(0.5, -0.10),
                GradientOrigin = new Point(0.5, -0.10),
                RadiusX = 0.72,
                RadiusY = 0.62
            };
            if (lightBg)
            {
                br.GradientStops.Add(new GradientStop(Color.FromArgb(216, 255, 255, 255), 0.0));
                br.GradientStops.Add(new GradientStop(Color.FromArgb(68, 255, 255, 255), 0.50));
                br.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1.0));
            }
            else
            {
                br.GradientStops.Add(new GradientStop(Color.FromArgb(122, 255, 255, 255), 0.0));
                br.GradientStops.Add(new GradientStop(Color.FromArgb(36, 255, 255, 255), 0.48));
                br.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1.0));
            }
            br.Freeze();
            return br;
        }

        private static RadialGradientBrush MakeLensCausticBrush(bool isWork, bool lightBg)
        {
            var br = new RadialGradientBrush
            {
                Center = new Point(0.5, 1.15),
                GradientOrigin = new Point(0.5, 1.15),
                RadiusX = 0.68,
                RadiusY = 0.50
            };
            if (lightBg)
            {
                Color c = isWork ? Color.FromArgb(58, 217, 119, 6) : Color.FromArgb(48, 10, 132, 255);
                Color c0 = isWork ? Color.FromArgb(0, 217, 119, 6) : Color.FromArgb(0, 10, 132, 255);
                br.GradientStops.Add(new GradientStop(c, 0.0));
                br.GradientStops.Add(new GradientStop(c0, 1.0));
            }
            else
            {
                Color c = isWork ? Color.FromArgb(88, 251, 191, 36) : Color.FromArgb(72, 120, 220, 255);
                Color c0 = isWork ? Color.FromArgb(0, 251, 191, 36) : Color.FromArgb(0, 120, 220, 255);
                br.GradientStops.Add(new GradientStop(c, 0.0));
                br.GradientStops.Add(new GradientStop(c0, 1.0));
            }
            br.Freeze();
            return br;
        }

        private static LinearGradientBrush MakeLensInnerBevel(bool lightBg)
        {
            var br = new LinearGradientBrush
            {
                StartPoint = new Point(0.5, 0.0),
                EndPoint = new Point(0.5, 1.0)
            };
            if (lightBg)
            {
                br.GradientStops.Add(new GradientStop(Color.FromArgb(140, 255, 255, 255), 0.0));
                br.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.50));
                br.GradientStops.Add(new GradientStop(Color.FromArgb(90, 255, 255, 255), 1.0));
            }
            else
            {
                br.GradientStops.Add(new GradientStop(Color.FromArgb(68, 255, 255, 255), 0.0));
                br.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.50));
                br.GradientStops.Add(new GradientStop(Color.FromArgb(44, 255, 255, 255), 1.0));
            }
            br.Freeze();
            return br;
        }

        private static LinearGradientBrush MakeModeLensFill(bool isWork, bool lightBg)
        {
            var br = new LinearGradientBrush
            {
                StartPoint = new Point(0.5, 0.0),
                EndPoint = new Point(0.5, 1.0)
            };
            if (lightBg)
            {
                br.GradientStops.Add(new GradientStop(Color.FromArgb(168, 255, 255, 255), 0.0));
                br.GradientStops.Add(new GradientStop(Color.FromArgb(62, 255, 255, 255), 0.42));
                br.GradientStops.Add(new GradientStop(isWork ? Color.FromArgb(48, 255, 242, 214) : Color.FromArgb(42, 228, 242, 255), 0.82));
                br.GradientStops.Add(new GradientStop(Color.FromArgb(136, 255, 255, 255), 1.0));
            }
            else
            {
                br.GradientStops.Add(new GradientStop(Color.FromArgb(66, 255, 255, 255), 0.0));
                br.GradientStops.Add(new GradientStop(isWork ? Color.FromArgb(24, 255, 240, 200) : Color.FromArgb(20, 226, 242, 255), 0.38));
                br.GradientStops.Add(new GradientStop(isWork ? Color.FromArgb(22, 255, 208, 122) : Color.FromArgb(18, 176, 224, 255), 0.80));
                br.GradientStops.Add(new GradientStop(isWork ? Color.FromArgb(66, 255, 218, 140) : Color.FromArgb(56, 200, 236, 255), 1.0));
            }
            br.Freeze();
            return br;
        }

        private static LinearGradientBrush MakeModeLensBorder(bool isWork, bool lightBg)
        {
            var br = new LinearGradientBrush
            {
                StartPoint = new Point(0.12, 0.0),
                EndPoint = new Point(0.88, 1.0)
            };
            if (lightBg)
            {
                br.GradientStops.Add(new GradientStop(Color.FromArgb(255, 255, 255, 255), 0.0));
                br.GradientStops.Add(new GradientStop(Color.FromArgb(120, 255, 255, 255), 0.35));
                br.GradientStops.Add(new GradientStop(isWork ? Color.FromArgb(128, 217, 119, 6) : Color.FromArgb(112, 10, 132, 255), 0.68));
                br.GradientStops.Add(new GradientStop(Color.FromArgb(226, 255, 255, 255), 1.0));
            }
            else
            {
                br.GradientStops.Add(new GradientStop(Color.FromArgb(244, 255, 255, 255), 0.0));
                br.GradientStops.Add(new GradientStop(Color.FromArgb(76, 255, 255, 255), 0.35));
                br.GradientStops.Add(new GradientStop(isWork ? Color.FromArgb(144, 251, 191, 36) : Color.FromArgb(120, 128, 216, 255), 0.68));
                br.GradientStops.Add(new GradientStop(Color.FromArgb(196, 255, 255, 255), 1.0));
            }
            br.Freeze();
            return br;
        }

        private static LinearGradientBrush MakeLiquidCircleFill(Color baseTint)
        {
            var br = new LinearGradientBrush
            {
                StartPoint = new Point(0.5, 0.0),
                EndPoint = new Point(0.5, 1.0)
            };
            byte aTop = (byte)Math.Min(255, baseTint.A + 40);
            br.GradientStops.Add(new GradientStop(Color.FromArgb(aTop, 255, 255, 255), 0.0));
            br.GradientStops.Add(new GradientStop(baseTint, 1.0));
            br.Freeze();
            return br;
        }

        private static LinearGradientBrush MakeLiquidGlassBorder(Color midTint)
        {
            var br = new LinearGradientBrush
            {
                StartPoint = new Point(0.5, 0.0),
                EndPoint = new Point(0.5, 1.0)
            };
            br.GradientStops.Add(new GradientStop(Color.FromArgb(238, 255, 255, 255), 0.0));  // #EEFFFFFF
            br.GradientStops.Add(new GradientStop(midTint, 0.52));
            br.GradientStops.Add(new GradientStop(Color.FromArgb(196, 255, 255, 255), 1.0));  // #C4FFFFFF
            br.Freeze();
            return br;
        }

        private static LinearGradientBrush MakeGradientBrush(Color top, Color bottom)
        {
            var br = new LinearGradientBrush
            {
                StartPoint = new Point(0.5, 0.0),
                EndPoint = new Point(0.5, 1.0)
            };
            br.GradientStops.Add(new GradientStop(top, 0.0));
            br.GradientStops.Add(new GradientStop(bottom, 1.0));
            br.Freeze();
            return br;
        }

        private static SolidColorBrush BrushOf(byte r, byte g, byte b, byte a)
        {
            var br = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            br.Freeze();
            return br;
        }

        private static DropShadowEffect MakeGlassShadow(double blur, double depth, double opacity)
        {
            if (!DeviceProfile.ShouldUseHardwareEffects(DeviceProfile.Current.GpuTier))
                return null;
            if (blur >= 28) return SharedCardShadow;
            if (blur >= 23 && depth >= 6.5) return SharedPillShadow;
            if (blur >= 23) return SharedApprovalShadow;
            return SharedSubShadow;
        }

        private static Border MakeGlassDivider()
        {
            return new Border
            {
                Height = 1,
                Background = BrushOf(15, 23, 42, 18),
                Margin = new Thickness(0, 2, 0, 8)
            };
        }

        private static TextBlock MakeFieldLabel()
        {
            return new TextBlock
            {
                Foreground = InkSecondary,
                FontFamily = UiFont,
                FontWeight = FontWeights.SemiBold,
                FontSize = LabelFontSize,
                Margin = new Thickness(2, 2, 0, 2)
            };
        }

        private static TextBox MakeGlassTextBox()
        {
            return new TextBox
            {
                Background = GlassInputBg,
                Foreground = InkPrimary,
                CaretBrush = AppleBlue,
                SelectionBrush = AppleBlueSoft,
                BorderBrush = GlassRimSubtle,
                BorderThickness = new Thickness(1),
                FontFamily = UiFont,
                FontSize = TileFontSize,
                Height = 32,
                Padding = new Thickness(10, 0, 10, 0),
                Margin = new Thickness(0, 2, 0, 8),
                VerticalContentAlignment = VerticalAlignment.Center,
                Template = MakeGlassTextBoxTemplate()
            };
        }

        private static Button MakeGlassButton(Brush bg, Brush fg, bool primary)
        {
            return new Button
            {
                Background = bg,
                Foreground = fg,
                BorderBrush = primary ? bg : GlassRimSubtle,
                BorderThickness = new Thickness(primary ? 0 : 1),
                Padding = new Thickness(12, 0, 12, 0),
                FontFamily = UiFont,
                FontWeight = FontWeights.SemiBold,
                FontSize = TileFontSize,
                Cursor = Cursors.Hand,
                Template = MakeRoundedButtonTemplate(10)
            };
        }

        private static Button MakeTinyGlassButton(string text)
        {
            return new Button
            {
                Content = text,
                Background = GlassInputBg,
                Foreground = InkPrimary,
                BorderBrush = GlassRimSubtle,
                BorderThickness = new Thickness(1),
                Height = 28,
                Padding = new Thickness(6, 0, 6, 0),
                Margin = new Thickness(0, 0, 6, 0),
                FontFamily = UiFont,
                FontWeight = FontWeights.Medium,
                FontSize = TileFontSize,
                Cursor = Cursors.Hand,
                Template = MakeRoundedButtonTemplate(9)
            };
        }

        private static ControlTemplate MakeCircleButtonTemplate(double radius)
        {
            var template = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Button.BorderThicknessProperty));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            var content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            content.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(content);
            template.VisualTree = border;
            return template;
        }

        private static ControlTemplate MakeRoundedButtonTemplate(double radius)
        {
            var template = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border));
            border.Name = "bd";
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Button.BorderThicknessProperty));
            border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            var content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            content.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(content);
            template.VisualTree = border;

            var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hoverTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.90, "bd"));
            template.Triggers.Add(hoverTrigger);

            var pressTrigger = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            pressTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.78, "bd"));
            template.Triggers.Add(pressTrigger);

            var disabledTrigger = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabledTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45, "bd"));
            template.Triggers.Add(disabledTrigger);

            return template;
        }

        private static ControlTemplate MakeSegmentButtonTemplate()
        {
            var template = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(13.0));
            var content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            content.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(content);
            template.VisualTree = border;
            return template;
        }

        private static ControlTemplate MakeGlassTextBoxTemplate()
        {
            var template = new ControlTemplate(typeof(TextBox));
            var border = new FrameworkElementFactory(typeof(Border));
            border.Name = "bd";
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
            var host = new FrameworkElementFactory(typeof(ScrollViewer));
            host.Name = "PART_ContentHost";
            host.SetValue(FrameworkElement.MarginProperty, new TemplateBindingExtension(Control.PaddingProperty));
            host.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(host);
            template.VisualTree = border;

            var focus = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
            focus.Setters.Add(new Setter(Border.BorderBrushProperty, AppleBlue, "bd"));
            focus.Setters.Add(new Setter(Border.BackgroundProperty, Brushes.White, "bd"));
            template.Triggers.Add(focus);
            return template;
        }

        private static ControlTemplate MakeGlassPasswordBoxTemplate()
        {
            var template = new ControlTemplate(typeof(PasswordBox));
            var border = new FrameworkElementFactory(typeof(Border));
            border.Name = "bd";
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
            var host = new FrameworkElementFactory(typeof(ScrollViewer));
            host.Name = "PART_ContentHost";
            host.SetValue(FrameworkElement.MarginProperty, new TemplateBindingExtension(Control.PaddingProperty));
            host.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(host);
            template.VisualTree = border;

            var focus = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
            focus.Setters.Add(new Setter(Border.BorderBrushProperty, AppleBlue, "bd"));
            focus.Setters.Add(new Setter(Border.BackgroundProperty, Brushes.White, "bd"));
            template.Triggers.Add(focus);
            return template;
        }

        private static Style MakeGlassComboBoxStyle()
        {
            var style = new Style(typeof(ComboBox));
            style.Setters.Add(new Setter(Control.ForegroundProperty, InkPrimary));
            style.Setters.Add(new Setter(Control.BackgroundProperty, GlassInputBg));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, GlassRimSubtle));
            style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
            style.Setters.Add(new Setter(Control.FontFamilyProperty, UiFont));
            style.Setters.Add(new Setter(Control.FontSizeProperty, TileFontSize));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 0, 28, 0)));
            style.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));

            var template = new ControlTemplate(typeof(ComboBox));
            var root = new FrameworkElementFactory(typeof(Grid));

            var border = new FrameworkElementFactory(typeof(Border));
            border.Name = "bd";
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
            root.AppendChild(border);

            var toggle = new FrameworkElementFactory(typeof(ToggleButton));
            toggle.Name = "toggle";
            toggle.SetValue(ToggleButton.FocusableProperty, false);
            toggle.SetValue(ToggleButton.ClickModeProperty, ClickMode.Press);
            toggle.SetBinding(ToggleButton.IsCheckedProperty, new System.Windows.Data.Binding("IsDropDownOpen")
            {
                RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent,
                Mode = System.Windows.Data.BindingMode.TwoWay
            });
            toggle.SetValue(Control.TemplateProperty, MakeComboToggleTemplate());
            root.AppendChild(toggle);

            var content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.Name = "ContentSite";
            content.SetValue(UIElement.IsHitTestVisibleProperty, false);
            content.SetBinding(ContentPresenter.ContentProperty, new System.Windows.Data.Binding("SelectionBoxItem")
            {
                RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent
            });
            content.SetBinding(ContentPresenter.ContentTemplateProperty, new System.Windows.Data.Binding("SelectionBoxItemTemplate")
            {
                RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent
            });
            content.SetValue(FrameworkElement.MarginProperty, new Thickness(9, 2, 26, 2));
            content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            content.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            root.AppendChild(content);

            var editable = new FrameworkElementFactory(typeof(TextBox));
            editable.Name = "PART_EditableTextBox";
            editable.SetValue(UIElement.VisibilityProperty, Visibility.Hidden);
            editable.SetValue(Control.BackgroundProperty, Brushes.Transparent);
            editable.SetValue(Control.ForegroundProperty, InkPrimary);
            editable.SetValue(TextBoxBase.CaretBrushProperty, AppleBlue);
            editable.SetValue(Control.BorderThicknessProperty, new Thickness(0));
            editable.SetValue(FrameworkElement.MarginProperty, new Thickness(8, 2, 26, 2));
            editable.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            editable.SetValue(Control.FocusableProperty, true);
            root.AppendChild(editable);

            var popup = new FrameworkElementFactory(typeof(Popup));
            popup.Name = "Popup";
            popup.SetValue(Popup.PlacementProperty, PlacementMode.Bottom);
            popup.SetValue(Popup.AllowsTransparencyProperty, true);
            popup.SetValue(Popup.FocusableProperty, false);
            popup.SetValue(Popup.PopupAnimationProperty, PopupAnimation.Slide);
            popup.SetBinding(Popup.IsOpenProperty, new System.Windows.Data.Binding("IsDropDownOpen")
            {
                RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent
            });

            var dropBorder = new FrameworkElementFactory(typeof(Border));
            dropBorder.SetValue(Border.BackgroundProperty, BrushOf(252, 253, 255, 248));
            dropBorder.SetValue(Border.BorderBrushProperty, GlassRimSubtle);
            dropBorder.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            dropBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(11));
            dropBorder.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 4, 0, 8));
            dropBorder.SetValue(FrameworkElement.MinWidthProperty, 120.0);
            dropBorder.SetValue(FrameworkElement.MaxHeightProperty, 240.0);
            dropBorder.SetBinding(FrameworkElement.MinWidthProperty, new System.Windows.Data.Binding("ActualWidth")
            {
                RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent
            });

            var dropScroll = new FrameworkElementFactory(typeof(ScrollViewer));
            dropScroll.SetValue(FrameworkElement.MarginProperty, new Thickness(3));
            dropScroll.SetValue(ScrollViewer.SnapsToDevicePixelsProperty, true);
            var itemsHost = new FrameworkElementFactory(typeof(StackPanel));
            itemsHost.SetValue(Panel.IsItemsHostProperty, true);
            dropScroll.AppendChild(itemsHost);
            dropBorder.AppendChild(dropScroll);
            popup.AppendChild(dropBorder);
            root.AppendChild(popup);

            template.VisualTree = root;

            var editTrigger = new Trigger { Property = ComboBox.IsEditableProperty, Value = true };
            editTrigger.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "PART_EditableTextBox"));
            editTrigger.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Hidden, "ContentSite"));
            template.Triggers.Add(editTrigger);

            var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, GlassInputHover, "bd"));
            template.Triggers.Add(hoverTrigger);

            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            return style;
        }

        private static ControlTemplate MakeComboToggleTemplate()
        {
            var t = new ControlTemplate(typeof(ToggleButton));
            var grid = new FrameworkElementFactory(typeof(Grid));
            grid.SetValue(Panel.BackgroundProperty, Brushes.Transparent);
            var arrow = new FrameworkElementFactory(typeof(Path));
            arrow.SetValue(Path.DataProperty, Geometry.Parse("M 0,0 L 4,4 L 8,0"));
            arrow.SetValue(Shape.StrokeProperty, InkSecondary);
            arrow.SetValue(Shape.StrokeThicknessProperty, 1.4);
            arrow.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right);
            arrow.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            arrow.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 10, 0));
            grid.AppendChild(arrow);
            t.VisualTree = grid;
            return t;
        }

        private static Style MakeGlassComboBoxItemStyle()
        {
            var style = new Style(typeof(ComboBoxItem));
            style.Setters.Add(new Setter(Control.ForegroundProperty, InkPrimary));
            style.Setters.Add(new Setter(Control.FontFamilyProperty, UiFont));
            style.Setters.Add(new Setter(Control.FontSizeProperty, TileFontSize));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(9, 6, 9, 6)));
            style.Setters.Add(new Setter(Control.CursorProperty, Cursors.Hand));
            var t = new ControlTemplate(typeof(ComboBoxItem));
            var bd = new FrameworkElementFactory(typeof(Border));
            bd.Name = "bd";
            bd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
            bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            bd.AppendChild(cp);
            t.VisualTree = bd;

            var hi = new Trigger { Property = ComboBoxItem.IsHighlightedProperty, Value = true };
            hi.Setters.Add(new Setter(Border.BackgroundProperty, AppleBlueSoft, "bd"));
            t.Triggers.Add(hi);

            style.Setters.Add(new Setter(Control.TemplateProperty, t));
            return style;
        }

        private static Style MakeGlassCheckBoxStyle()
        {
            var style = new Style(typeof(CheckBox));
            style.Setters.Add(new Setter(Control.CursorProperty, Cursors.Hand));
            var t = new ControlTemplate(typeof(CheckBox));
            var sp = new FrameworkElementFactory(typeof(StackPanel));
            sp.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            sp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);

            var box = new FrameworkElementFactory(typeof(Border));
            box.Name = "box";
            box.SetValue(FrameworkElement.WidthProperty, 16.0);
            box.SetValue(FrameworkElement.HeightProperty, 16.0);
            box.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            box.SetValue(Border.BackgroundProperty, GlassInputBg);
            box.SetValue(Border.BorderBrushProperty, GlassRimSubtle);
            box.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            box.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 6, 0));

            var mark = new FrameworkElementFactory(typeof(Path));
            mark.Name = "mark";
            mark.SetValue(Path.DataProperty, Geometry.Parse("M 3,8 L 6.5,11.5 L 13,4.5"));
            mark.SetValue(Shape.StrokeProperty, Brushes.White);
            mark.SetValue(Shape.StrokeThicknessProperty, 1.8);
            mark.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
            box.AppendChild(mark);
            sp.AppendChild(box);

            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            sp.AppendChild(cp);
            t.VisualTree = sp;

            var chk = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
            chk.Setters.Add(new Setter(Border.BackgroundProperty, AppleBlue, "box"));
            chk.Setters.Add(new Setter(Border.BorderBrushProperty, AppleBlue, "box"));
            chk.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "mark"));
            t.Triggers.Add(chk);

            style.Setters.Add(new Setter(Control.TemplateProperty, t));
            return style;
        }

        private static Style MakeGlassSliderStyle()
        {
            string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Slider'>" +
                "<Setter Property='SnapsToDevicePixels' Value='True'/>" +
                "<Setter Property='Height' Value='20'/>" +
                "<Setter Property='Template'><Setter.Value>" +
                "<ControlTemplate TargetType='Slider'>" +
                "<Grid VerticalAlignment='Center'>" +
                "<Track x:Name='PART_Track'>" +
                "<Track.DecreaseRepeatButton><RepeatButton Command='Slider.DecreaseLarge'>" +
                "<RepeatButton.Template><ControlTemplate TargetType='RepeatButton'>" +
                "<Border Height='4' CornerRadius='2' Background='#FF0A84FF' VerticalAlignment='Center'/>" +
                "</ControlTemplate></RepeatButton.Template></RepeatButton></Track.DecreaseRepeatButton>" +
                "<Track.IncreaseRepeatButton><RepeatButton Command='Slider.IncreaseLarge'>" +
                "<RepeatButton.Template><ControlTemplate TargetType='RepeatButton'>" +
                "<Border Height='4' CornerRadius='2' Background='#220F172A' VerticalAlignment='Center'/>" +
                "</ControlTemplate></RepeatButton.Template></RepeatButton></Track.IncreaseRepeatButton>" +
                "<Track.Thumb><Thumb Cursor='Hand'><Thumb.Template><ControlTemplate TargetType='Thumb'>" +
                "<Border Width='16' Height='16' CornerRadius='8' Background='White' BorderBrush='#280F172A' BorderThickness='1'>" +
                "<Border.Effect><DropShadowEffect Color='#0F172A' BlurRadius='6' ShadowDepth='1' Opacity='0.24'/></Border.Effect>" +
                "</Border></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>" +
                "</Track></Grid></ControlTemplate></Setter.Value></Setter></Style>";
            return (Style)System.Windows.Markup.XamlReader.Parse(xaml);
        }

        private static Style MakeGlassScrollBarStyle()
        {
            string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ScrollBar'>" +
                "<Setter Property='Width' Value='6'/>" +
                "<Setter Property='Background' Value='Transparent'/>" +
                "<Setter Property='Template'><Setter.Value>" +
                "<ControlTemplate TargetType='ScrollBar'>" +
                "<Grid Background='Transparent'>" +
                "<Track x:Name='PART_Track' IsDirectionReversed='True'>" +
                "<Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'>" +
                "<Border CornerRadius='3' Background='#5564748B' Margin='1,0,1,0'/>" +
                "</ControlTemplate></Thumb.Template></Thumb></Track.Thumb>" +
                "</Track></Grid></ControlTemplate></Setter.Value></Setter></Style>";
            return (Style)System.Windows.Markup.XamlReader.Parse(xaml);
        }

        private static Style MakeGlassToolTipStyle()
        {
            var style = new Style(typeof(ToolTip));
            style.Setters.Add(new Setter(Control.BackgroundProperty, BrushOf(255, 255, 255, 240)));
            style.Setters.Add(new Setter(Control.ForegroundProperty, InkPrimary));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, GlassRimSubtle));
            style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 4, 8, 4)));
            style.Setters.Add(new Setter(Control.FontSizeProperty, 11.2));
            return style;
        }

        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint GW_HWNDPREV = 3;

        [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);
        [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
    }
}
