using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace ScreenAssistant
{
    internal sealed class IdleCursorArbitrator
    {
        private readonly object gate = new object();
        private System.Drawing.Point lastAgentPos;
        private int lastAgentInputTick;
        private long lastEscDownTicks;
        private bool prevEscDown;

        internal void MarkAgentInput(System.Drawing.Point pos)
        {
            lock (gate)
            {
                lastAgentPos = pos;
                lastAgentInputTick = Environment.TickCount;
            }
        }

        internal bool PollDoubleEscape()
        {
            bool down = (GetAsyncKeyState(0x1B) & 0x8000) != 0;
            bool triggered = false;
            long now = Stopwatch.GetTimestamp();
            if (down && !prevEscDown)
            {
                long elapsedMs = (now - lastEscDownTicks) * 1000L / Stopwatch.Frequency;
                if (lastEscDownTicks != 0 && elapsedMs <= 600)
                {
                    triggered = true;
                    lastEscDownTicks = 0;
                }
                else
                {
                    lastEscDownTicks = now;
                }
            }
            prevEscDown = down;
            return triggered;
        }

        internal async Task WaitForHumanIdleAsync(int requiredIdleMs, Action<bool> onWaitingChanged, CancellationToken ct)
        {
            int targetMs = Math.Max(100, Math.Min(2000, requiredIdleMs));
            ct.ThrowIfCancellationRequested();
            if (PollDoubleEscape())
                throw new OperationCanceledException();

            // Fast path: if human has already been idle for >= targetMs (e.g. while model was thinking), act in 0 ms!
            if (GetExternalIdleMs() >= targetMs)
                return;

            System.Drawing.Point anchor = DesktopExecutor.GetCursorPhysicalPosition();
            long stationarySince = Stopwatch.GetTimestamp();
            bool reportedWaiting = false;

            while (true)
            {
                ct.ThrowIfCancellationRequested();
                if (PollDoubleEscape())
                    throw new OperationCanceledException();

                System.Drawing.Point curr = DesktopExecutor.GetCursorPhysicalPosition();
                int dx = curr.X - anchor.X;
                int dy = curr.Y - anchor.Y;
                bool mouseMoved = (dx * dx + dy * dy) > 100; // > 10px

                int userIdleMs = GetExternalIdleMs();
                if (mouseMoved)
                {
                    anchor = curr;
                    stationarySince = Stopwatch.GetTimestamp();
                }

                long stationaryMs = (Stopwatch.GetTimestamp() - stationarySince) * 1000L / Stopwatch.Frequency;
                if (userIdleMs >= targetMs || (stationaryMs >= targetMs && userIdleMs >= Math.Min(targetMs, 250)))
                {
                    if (reportedWaiting && onWaitingChanged != null)
                        onWaitingChanged(false);
                    return;
                }

                if (!reportedWaiting && onWaitingChanged != null)
                {
                    reportedWaiting = true;
                    onWaitingChanged(true);
                }
                await Task.Delay(40, ct).ConfigureAwait(false);
            }
        }

        internal bool DidUserIntervene(System.Drawing.Point expectedPos, int thresholdPx)
        {
            if (PollDoubleEscape())
                return true;
            System.Drawing.Point actual = DesktopExecutor.GetCursorPhysicalPosition();
            int dx = actual.X - expectedPos.X;
            int dy = actual.Y - expectedPos.Y;
            return (dx * dx + dy * dy) > (thresholdPx * thresholdPx);
        }

        private int GetExternalIdleMs()
        {
            var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO)) };
            if (!GetLastInputInfo(ref info))
                return 1000;

            int nowTick = Environment.TickCount;
            int idleMs = unchecked(nowTick - (int)info.dwTime);
            if (idleMs < 0) idleMs = 0;

            int agentAge;
            lock (gate)
            {
                agentAge = unchecked(nowTick - lastAgentInputTick);
            }
            // If last system input happened right after our own SendInput, don't block on ourselves
            if (agentAge >= 0 && agentAge < 300)
                return 1000;

            return idleMs;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct LASTINPUTINFO
        {
            internal uint cbSize;
            internal uint dwTime;
        }

        [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
    }

    internal sealed class WindowSnapshot
    {
        internal readonly string ProcessName;
        internal readonly string Title;
        internal readonly int X;
        internal readonly int Y;
        internal readonly int W;
        internal readonly int H;
        internal readonly bool HasBounds;
        internal readonly bool IsMinimized;
        internal readonly bool IsForeground;

        internal WindowSnapshot(string processName, string title, int x, int y, int w, int h, bool hasBounds, bool isMinimized, bool isForeground)
        {
            ProcessName = processName ?? "";
            Title = title ?? "";
            X = x;
            Y = y;
            W = w;
            H = h;
            HasBounds = hasBounds;
            IsMinimized = isMinimized;
            IsForeground = isForeground;
        }
    }

    internal static class DesktopExecutor
    {
        private const uint INPUT_MOUSE = 0;
        private const uint INPUT_KEYBOARD = 1;
        private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint KEYEVENTF_UNICODE = 0x0004;
        private const uint KEYEVENTF_SCANCODE = 0x0008;
        private const uint MOUSEEVENTF_MOVE = 0x0001;
        private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        private const uint MOUSEEVENTF_LEFTUP = 0x0004;
        private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
        private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
        private const uint MOUSEEVENTF_WHEEL = 0x0800;
        private const uint MOUSEEVENTF_VIRTUALDESK = 0x4000;
        private const uint MOUSEEVENTF_ABSOLUTE = 0x8000;
        private const int SW_MAXIMIZE = 3;
        private const int SW_SHOW = 5;
        private const int SW_MINIMIZE = 6;
        private const int SW_RESTORE = 9;
        private const uint WM_CLOSE = 0x0010;
        private static readonly UIntPtr AgentTag = new UIntPtr(0x534B5944); // "SKYD"

        private sealed class SafeAppEntry
        {
            internal readonly string Target;
            internal readonly string[] ProcessNames;
            internal readonly string WindowClass;

            internal SafeAppEntry(string target, string[] processNames, string windowClass = null)
            {
                Target = target;
                ProcessNames = processNames ?? new string[0];
                WindowClass = windowClass;
            }
        }

        private static readonly HashSet<string> ProtectedProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "cmd", "powershell", "powershell_ise", "pwsh", "conhost", "OpenConsole",
            "WindowsTerminal", "wt", "wsl", "bash", "mintty", "wezterm-gui", "alacritty",
            "regedit", "mmc", "taskmgr", "SecHealthUI"
        };

        private static readonly HashSet<string> DangerousHotkeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ALT+F4", "WIN+R", "WIN+X", "CTRL+ALT+DELETE", "CTRL+ALT+DEL",
            "CTRL+SHIFT+ESC", "CTRL+SHIFT+ESCAPE", "SHIFT+DELETE", "SHIFT+DEL"
        };

        private static readonly Dictionary<string, SafeAppEntry> SafeApps = new Dictionary<string, SafeAppEntry>(StringComparer.OrdinalIgnoreCase)
        {
            { "notepad", new SafeAppEntry("notepad.exe", new[] { "notepad" }) },
            { "calc", new SafeAppEntry("calc.exe", new[] { "CalculatorApp", "Calculator" }) },
            { "calculator", new SafeAppEntry("calc.exe", new[] { "CalculatorApp", "Calculator" }) },
            { "mspaint", new SafeAppEntry("mspaint.exe", new[] { "mspaint" }) },
            { "paint", new SafeAppEntry("mspaint.exe", new[] { "mspaint" }) },
            { "explorer", new SafeAppEntry("explorer.exe", new string[0], "CabinetWClass") },
            { "chrome", new SafeAppEntry("chrome.exe", new[] { "chrome" }) },
            { "msedge", new SafeAppEntry("msedge.exe", new[] { "msedge" }) },
            { "edge", new SafeAppEntry("msedge.exe", new[] { "msedge" }) },
            { "firefox", new SafeAppEntry("firefox.exe", new[] { "firefox" }) },
            { "code", new SafeAppEntry("code", new[] { "Code" }) },
            { "winword", new SafeAppEntry("winword.exe", new[] { "WINWORD" }) },
            { "word", new SafeAppEntry("winword.exe", new[] { "WINWORD" }) },
            { "excel", new SafeAppEntry("excel.exe", new[] { "EXCEL" }) },
            { "telegram", new SafeAppEntry("tg://", new[] { "Telegram" }) },
            { "discord", new SafeAppEntry("discord://", new[] { "Discord" }) },
            { "spotify", new SafeAppEntry("spotify:", new[] { "Spotify" }) }
        };

        private static readonly Dictionary<string, ushort> KeyMap = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase)
        {
            { "ENTER", 0x0D }, { "RETURN", 0x0D }, { "ESCAPE", 0x1B }, { "ESC", 0x1B },
            { "TAB", 0x09 }, { "BACKSPACE", 0x08 }, { "DELETE", 0x2E }, { "DEL", 0x2E },
            { "SPACE", 0x20 }, { "LEFT", 0x25 }, { "UP", 0x26 }, { "RIGHT", 0x27 }, { "DOWN", 0x28 },
            { "HOME", 0x24 }, { "END", 0x23 }, { "PAGEUP", 0x21 }, { "PAGEDOWN", 0x22 },
            { "F1", 0x70 }, { "F2", 0x71 }, { "F3", 0x72 }, { "F4", 0x73 },
            { "F5", 0x74 }, { "F6", 0x75 }, { "F7", 0x76 }, { "F8", 0x77 },
            { "F9", 0x78 }, { "F10", 0x79 }, { "F11", 0x7A }, { "F12", 0x7B },
            { "VOLUME_MUTE", 0xAD }, { "VOLUME_DOWN", 0xAE }, { "VOLUME_UP", 0xAF },
            { "MEDIA_NEXT", 0xB0 }, { "MEDIA_PREV", 0xB1 }, { "MEDIA_STOP", 0xB2 }, { "MEDIA_PLAY_PAUSE", 0xB3 },
            { "CTRL", 0x11 }, { "CONTROL", 0x11 }, { "ALT", 0x12 }, { "SHIFT", 0x10 }, { "WIN", 0x5B }
        };

        internal static System.Drawing.Point GetCursorPhysicalPosition()
        {
            System.Drawing.Point pt;
            GetPhysicalCursorPos(out pt);
            return pt;
        }

        private static readonly string[] BlockedAppKeywords = new[]
        {
            "cmd", "command prompt", "powershell", "pwsh", "terminal",
            "regedit", "registry", "taskmgr", "task manager", "uninstall", "удалить",
            "diskpart", "format", "mmc", "gpedit", "secpol", "control panel"
        };

        private static readonly object StartMenuCacheGate = new object();
        private static DateTime startMenuCachedUtc = DateTime.MinValue;
        private static List<KeyValuePair<string, string>> startMenuShortcuts = new List<KeyValuePair<string, string>>();

        internal static bool IsBlockedAppQuery(string appQuery)
        {
            string q = (appQuery ?? "").Trim().ToLowerInvariant();
            if (q.Length == 0) return true;
            if (ProtectedProcesses.Contains(q)) return true;
            for (int i = 0; i < BlockedAppKeywords.Length; i++)
            {
                if (q.IndexOf(BlockedAppKeywords[i], StringComparison.Ordinal) >= 0)
                    return true;
            }
            return false;
        }

        internal static bool TryResolveStartMenuShortcut(string appQuery, out string shortcutPath)
        {
            shortcutPath = "";
            string q = (appQuery ?? "").Trim();
            if (q.Length < 2 || IsBlockedAppQuery(q))
                return false;

            List<KeyValuePair<string, string>> items = GetCachedStartMenuShortcuts();
            string bestPath = "";
            int bestScore = 0;
            for (int i = 0; i < items.Count; i++)
            {
                string name = items[i].Key;
                if (IsBlockedAppQuery(name)) continue;

                int score = 0;
                if (string.Equals(name, q, StringComparison.OrdinalIgnoreCase))
                    score = 100;
                else if (name.StartsWith(q, StringComparison.OrdinalIgnoreCase))
                    score = 80;
                else if (name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                    score = 60;

                if (score > bestScore)
                {
                    bestScore = score;
                    bestPath = items[i].Value;
                }
            }
            if (bestScore > 0 && bestPath.Length > 0)
            {
                shortcutPath = bestPath;
                return true;
            }
            return false;
        }

        private static List<KeyValuePair<string, string>> GetCachedStartMenuShortcuts()
        {
            lock (StartMenuCacheGate)
            {
                if ((DateTime.UtcNow - startMenuCachedUtc).TotalSeconds < 60 && startMenuShortcuts.Count > 0)
                    return startMenuShortcuts;
            }

            var found = new List<KeyValuePair<string, string>>();
            string[] roots = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
                Environment.GetFolderPath(Environment.SpecialFolder.Programs)
            };
            for (int r = 0; r < roots.Length; r++)
            {
                string root = roots[r];
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
                try
                {
                    string[] files = Directory.GetFiles(root, "*.lnk", SearchOption.AllDirectories);
                    for (int i = 0; i < files.Length; i++)
                    {
                        string baseName = Path.GetFileNameWithoutExtension(files[i]) ?? "";
                        if (baseName.Length > 0)
                            found.Add(new KeyValuePair<string, string>(baseName, files[i]));
                    }
                }
                catch { }
            }

            lock (StartMenuCacheGate)
            {
                startMenuShortcuts = found;
                startMenuCachedUtc = DateTime.UtcNow;
                return startMenuShortcuts;
            }
        }

        internal static bool IsSafeAppAllowed(string appName)
        {
            if (string.IsNullOrWhiteSpace(appName)) return false;
            string key = appName.Trim();
            if (IsBlockedAppQuery(key)) return false;
            if (SafeApps.ContainsKey(key)) return true;
            string lnk;
            return TryResolveStartMenuShortcut(key, out lnk);
        }

        internal static bool IsBatchDangerous(IList<AssistantAction> batch, CaptureGeometry geometry)
        {
            if (batch == null) return false;
            for (int i = 0; i < batch.Count; i++)
            {
                if (IsDangerousAction(batch[i], geometry))
                    return true;
            }
            return false;
        }

        internal static bool IsDangerousAction(AssistantAction action, CaptureGeometry geometry)
        {
            if (action == null) return false;
            if (action.Type == ActionType.Hotkey)
            {
                string norm = NormalizeHotkey(action.Key);
                if (DangerousHotkeys.Contains(norm) || norm.Contains("WIN+"))
                    return true;
            }
            if (action.Type == ActionType.LaunchApp && !IsSafeAppAllowed(action.Text))
                return true;

            if (action.HasPoint && action.Type != ActionType.Move && geometry != null)
            {
                System.Drawing.Point screenPt = geometry.NormalizedToPhysicalScreen(action.X, action.Y);
                IntPtr hwnd = GetAncestor(WindowFromPhysicalPoint(screenPt), 2);
                if (IsProtectedWindow(hwnd))
                    return true;
            }
            if (action.Type == ActionType.TypeText || action.Type == ActionType.ClipboardPaste ||
                action.Type == ActionType.Key || action.Type == ActionType.KeyHold ||
                action.Type == ActionType.Hotkey || action.Type == ActionType.MouseMoveRel ||
                action.Type == ActionType.UiInvoke || action.Type == ActionType.UiSetValue)
            {
                IntPtr fg = GetForegroundWindow();
                if (IsProtectedWindow(fg))
                    return true;
            }
            return false;
        }

        internal static bool IsProtectedWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return false;
            uint pid;
            GetWindowThreadProcessId(hwnd, out pid);
            if (pid == 0) return false;
            try
            {
                using (Process p = Process.GetProcessById((int)pid))
                {
                    if (ProtectedProcesses.Contains(p.ProcessName))
                        return true;
                }
            }
            catch { }

            var cls = new StringBuilder(128);
            if (GetClassName(hwnd, cls, cls.Capacity) > 0)
            {
                string c = cls.ToString();
                if (c == "ConsoleWindowClass" || c == "CASCADIA_HOSTING_WINDOW_CLASS")
                    return true;
            }
            return false;
        }

        internal static bool BatchHasDragOrStroke(IList<AssistantAction> batch)
        {
            if (batch == null) return false;
            for (int i = 0; i < batch.Count; i++)
            {
                if (batch[i] != null && (batch[i].Type == ActionType.Drag || batch[i].Type == ActionType.Stroke))
                    return true;
            }
            return false;
        }

        internal static System.Drawing.Point ExecuteBatch(
            IList<AssistantAction> actions,
            CaptureGeometry geometry,
            IdleCursorArbitrator arbitrator,
            Action<AssistantAction, bool> onAiCursorStep,
            out bool userIntervened,
            CancellationToken cancel)
        {
            return ExecuteBatch(actions, geometry, arbitrator, true, onAiCursorStep, out userIntervened, cancel);
        }

        internal static System.Drawing.Point ExecuteBatch(
            IList<AssistantAction> actions,
            CaptureGeometry geometry,
            IdleCursorArbitrator arbitrator,
            bool zeroStealCursor,
            Action<AssistantAction, bool> onAiCursorStep,
            out bool userIntervened,
            CancellationToken cancel)
        {
            userIntervened = false;
            System.Drawing.Point savedUserPos = GetCursorPhysicalPosition();
            System.Drawing.Point lastPos = savedUserPos;
            if (actions == null || actions.Count == 0)
                return lastPos;

            ActionType prevType = ActionType.None;
            for (int i = 0; i < actions.Count; i++)
            {
                cancel.ThrowIfCancellationRequested();
                AssistantAction act = actions[i];
                if (act == null) continue;

                // Only abort on mouse move when NOT using Ghost Cursor (or during physical drag/stroke)
                bool checkMove = !zeroStealCursor || act.Type == ActionType.Drag || act.Type == ActionType.Stroke;
                if (i > 0 && checkMove && act.IsDesktopMutation && arbitrator.DidUserIntervene(lastPos, 40))
                {
                    userIntervened = true;
                    return lastPos;
                }
                if (arbitrator.PollDoubleEscape())
                    throw new OperationCanceledException();

                // Give WinUI3 text boxes (e.g. Win11 Paint Text tool) time to gain keyboard focus after click!
                if (i > 0 &&
                    (act.Type == ActionType.TypeText || act.Type == ActionType.ClipboardPaste) &&
                    (prevType == ActionType.Click || prevType == ActionType.DoubleClick))
                {
                    Thread.Sleep(180);
                }

                if (onAiCursorStep != null && act.HasPoint)
                    onAiCursorStep(act, act.Type == ActionType.Click || act.Type == ActionType.DoubleClick || act.Type == ActionType.RightClick);

                lastPos = ExecuteSingle(act, geometry, arbitrator, zeroStealCursor, savedUserPos, cancel);
                prevType = act.Type;
                if (i < actions.Count - 1)
                    Thread.Sleep(zeroStealCursor ? 35 : 55);
            }
            if (zeroStealCursor && BatchHasDragOrStroke(actions))
            {
                SendMouseMoveAbsolute(savedUserPos);
                arbitrator.MarkAgentInput(savedUserPos);
                lastPos = savedUserPos;
            }
            return lastPos;
        }

        internal static System.Drawing.Point ExecuteSingle(
            AssistantAction action,
            CaptureGeometry geometry,
            IdleCursorArbitrator arbitrator,
            CancellationToken cancel)
        {
            return ExecuteSingle(action, geometry, arbitrator, false, GetCursorPhysicalPosition(), cancel);
        }

        internal static System.Drawing.Point ExecuteSingle(
            AssistantAction action,
            CaptureGeometry geometry,
            IdleCursorArbitrator arbitrator,
            bool zeroStealCursor,
            System.Drawing.Point savedUserPos,
            CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            if (action == null)
                return GetCursorPhysicalPosition();

            if (action.Type == ActionType.OpenUrl)
            {
                WebResearchTool.OpenUrl(action.Text);
                return GetCursorPhysicalPosition();
            }

            if (action.Type == ActionType.LaunchApp)
            {
                LaunchOrFocusApp(action.Text, arbitrator, cancel);
                return GetCursorPhysicalPosition();
            }

            if (action.Type == ActionType.FocusWindow)
            {
                FocusWindowSafe(action.Text);
                return GetCursorPhysicalPosition();
            }

            if (action.Type == ActionType.CloseWindow)
            {
                CloseWindowSafe(action.Text);
                return GetCursorPhysicalPosition();
            }

            if (action.Type == ActionType.MinimizeWindow)
            {
                MinimizeWindowSafe(action.Text);
                return GetCursorPhysicalPosition();
            }

            if (action.Type == ActionType.MaximizeWindow)
            {
                MaximizeWindowSafe(action.Text);
                return GetCursorPhysicalPosition();
            }

            if (action.Type == ActionType.UiInvoke)
            {
                int fx, fy;
                if (UiTreeInspector.TryInvokeElement(action.Label, geometry, 150, out fx, out fy))
                    return GetCursorPhysicalPosition();

                int cx = fx >= 0 ? fx : action.X;
                int cy = fy >= 0 ? fy : action.Y;
                if (geometry != null && (cx > 0 || cy > 0))
                {
                    var fallback = new AssistantAction { Type = ActionType.Click, X = cx, Y = cy, Label = action.Label };
                    return ExecuteSingle(fallback, geometry, arbitrator, zeroStealCursor, savedUserPos, cancel);
                }
                return GetCursorPhysicalPosition();
            }

            if (action.Type == ActionType.UiSetValue)
            {
                int fx, fy;
                if (UiTreeInspector.TrySetElementValue(action.Label, action.Text, geometry, 150, out fx, out fy))
                    return GetCursorPhysicalPosition();

                int cx = fx >= 0 ? fx : action.X;
                int cy = fy >= 0 ? fy : action.Y;
                if (geometry != null && (cx > 0 || cy > 0))
                {
                    var clickFallback = new AssistantAction { Type = ActionType.Click, X = cx, Y = cy, Label = action.Label };
                    ExecuteSingle(clickFallback, geometry, arbitrator, zeroStealCursor, savedUserPos, cancel);
                    Thread.Sleep(140);
                    cancel.ThrowIfCancellationRequested();
                }
                if (!string.IsNullOrEmpty(action.Text))
                {
                    PasteViaClipboard(action.Text);
                    arbitrator.MarkAgentInput(GetCursorPhysicalPosition());
                }
                return GetCursorPhysicalPosition();
            }

            if (action.Type == ActionType.Wait)
            {
                int waited = 0;
                while (waited < action.WaitMs)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (arbitrator.PollDoubleEscape())
                        throw new OperationCanceledException();
                    Thread.Sleep(50);
                    waited += 50;
                }
                return GetCursorPhysicalPosition();
            }

            if (action.Type == ActionType.Stroke && geometry != null && action.Points != null && action.Points.Count >= 2)
            {
                var physPts = new List<System.Drawing.Point>(action.Points.Count);
                for (int i = 0; i < action.Points.Count; i++)
                    physPts.Add(geometry.NormalizedToPhysicalScreen(action.Points[i].X, action.Points[i].Y));

                MoveCursorSmooth(physPts[0], arbitrator, cancel);
                Thread.Sleep(20);
                SendMouse(MOUSEEVENTF_LEFTDOWN);
                Thread.Sleep(20);

                System.Drawing.Point last = physPts[0];
                try
                {
                    for (int k = 0; k < physPts.Count - 1; k++)
                    {
                        System.Drawing.Point a = physPts[k];
                        System.Drawing.Point b = physPts[k + 1];
                        double dx = b.X - a.X;
                        double dy = b.Y - a.Y;
                        double dist = Math.Sqrt(dx * dx + dy * dy);
                        int steps = Math.Max(2, (int)Math.Ceiling(dist / 14.0));
                        for (int s = 1; s <= steps; s++)
                        {
                            cancel.ThrowIfCancellationRequested();
                            if (arbitrator.PollDoubleEscape())
                                throw new OperationCanceledException();
                            double t = (double)s / steps;
                            var p = new System.Drawing.Point(
                                a.X + (int)Math.Round(dx * t),
                                a.Y + (int)Math.Round(dy * t));
                            SendMouseMoveAbsolute(p);
                            arbitrator.MarkAgentInput(p);
                            last = p;
                            if (s % 3 == 0)
                                Thread.Sleep(1);
                        }
                    }
                }
                finally
                {
                    Thread.Sleep(18);
                    SendMouse(MOUSEEVENTF_LEFTUP);
                    arbitrator.MarkAgentInput(last);
                }
                return last;
            }

            if (action.Type == ActionType.Drag && geometry != null)
            {
                System.Drawing.Point from = geometry.NormalizedToPhysicalScreen(action.X, action.Y);
                System.Drawing.Point to = geometry.NormalizedToPhysicalScreen(action.X2, action.Y2);
                MoveCursorSmooth(from, arbitrator, cancel);
                SendMouse(MOUSEEVENTF_LEFTDOWN);
                Thread.Sleep(35);
                MoveCursorSmooth(to, arbitrator, cancel);
                Thread.Sleep(30);
                SendMouse(MOUSEEVENTF_LEFTUP);
                arbitrator.MarkAgentInput(to);
                return to;
            }

            if (action.HasPoint && geometry != null)
            {
                System.Drawing.Point target = geometry.NormalizedToPhysicalScreen(action.X, action.Y);

                // Zero-Steal Ghost Cursor: "Move" ONLY moves Dag's overlay cursor without touching user's mouse!
                if (action.Type == ActionType.Move)
                {
                    if (!zeroStealCursor)
                        MoveCursorSmooth(target, arbitrator, cancel);
                    return zeroStealCursor ? savedUserPos : target;
                }

                if (zeroStealCursor)
                {
                    // Zero-Steal Micro-Click: snapshot user cursor, teleport, click (~12ms), snap user cursor right back!
                    System.Drawing.Point returnPt = GetCursorPhysicalPosition();
                    SendMouseMoveAbsolute(target);
                    Thread.Sleep(10);
                    cancel.ThrowIfCancellationRequested();

                    if (action.Type == ActionType.Click)
                    {
                        SendMouse(MOUSEEVENTF_LEFTDOWN);
                        Thread.Sleep(12);
                        SendMouse(MOUSEEVENTF_LEFTUP);
                    }
                    else if (action.Type == ActionType.DoubleClick)
                    {
                        SendMouse(MOUSEEVENTF_LEFTDOWN);
                        Thread.Sleep(10);
                        SendMouse(MOUSEEVENTF_LEFTUP);
                        Thread.Sleep(35);
                        SendMouse(MOUSEEVENTF_LEFTDOWN);
                        Thread.Sleep(10);
                        SendMouse(MOUSEEVENTF_LEFTUP);
                    }
                    else if (action.Type == ActionType.RightClick)
                    {
                        SendMouse(MOUSEEVENTF_RIGHTDOWN);
                        Thread.Sleep(12);
                        SendMouse(MOUSEEVENTF_RIGHTUP);
                    }
                    else if (action.Type == ActionType.Scroll)
                    {
                        SendMouse(MOUSEEVENTF_WHEEL, unchecked((uint)(120 * action.Steps)));
                    }
                    Thread.Sleep(6);
                    SendMouseMoveAbsolute(returnPt);
                    arbitrator.MarkAgentInput(returnPt);
                    return returnPt;
                }

                MoveCursorSmooth(target, arbitrator, cancel);
                Thread.Sleep(25);
                cancel.ThrowIfCancellationRequested();

                if (action.Type == ActionType.Click)
                {
                    SendMouse(MOUSEEVENTF_LEFTDOWN);
                    Thread.Sleep(20);
                    SendMouse(MOUSEEVENTF_LEFTUP);
                }
                else if (action.Type == ActionType.DoubleClick)
                {
                    SendMouse(MOUSEEVENTF_LEFTDOWN);
                    Thread.Sleep(18);
                    SendMouse(MOUSEEVENTF_LEFTUP);
                    Thread.Sleep(55);
                    SendMouse(MOUSEEVENTF_LEFTDOWN);
                    Thread.Sleep(18);
                    SendMouse(MOUSEEVENTF_LEFTUP);
                }
                else if (action.Type == ActionType.RightClick)
                {
                    SendMouse(MOUSEEVENTF_RIGHTDOWN);
                    Thread.Sleep(20);
                    SendMouse(MOUSEEVENTF_RIGHTUP);
                }
                else if (action.Type == ActionType.Scroll)
                {
                    SendMouse(MOUSEEVENTF_WHEEL, unchecked((uint)(120 * action.Steps)));
                }
                arbitrator.MarkAgentInput(target);
                return target;
            }

            if (action.Type == ActionType.ClipboardPaste && !string.IsNullOrEmpty(action.Text))
            {
                PasteViaClipboard(action.Text);
                arbitrator.MarkAgentInput(GetCursorPhysicalPosition());
                return GetCursorPhysicalPosition();
            }

            if (action.Type == ActionType.TypeText && !string.IsNullOrEmpty(action.Text))
            {
                if (ShouldUseClipboardForTypeText(action.Text))
                {
                    PasteViaClipboard(action.Text);
                }
                else
                {
                    int inputSize = Marshal.SizeOf(typeof(Input));
                    var pair = new Input[2];
                    for (int i = 0; i < action.Text.Length; i++)
                    {
                        cancel.ThrowIfCancellationRequested();
                        pair[0] = MakeKeyboard(0, action.Text[i], KEYEVENTF_UNICODE);
                        pair[1] = MakeKeyboard(0, action.Text[i], KEYEVENTF_UNICODE | KEYEVENTF_KEYUP);
                        SendInput(2, pair, inputSize);
                        if (i < action.Text.Length - 1)
                            Thread.Sleep(6);
                    }
                }
                arbitrator.MarkAgentInput(GetCursorPhysicalPosition());
                return GetCursorPhysicalPosition();
            }

            if (action.Type == ActionType.Key)
            {
                ushort vk = ResolveVirtualKey(action.Key);
                if (vk != 0)
                {
                    int repeat = Math.Max(1, Math.Min(10, action.Steps > 0 ? action.Steps : 1));
                    var inputs = new[]
                    {
                        MakeKeyInput(vk, false, true),
                        MakeKeyInput(vk, true, true)
                    };
                    int sz = Marshal.SizeOf(typeof(Input));
                    for (int r = 0; r < repeat; r++)
                    {
                        cancel.ThrowIfCancellationRequested();
                        SendInput((uint)inputs.Length, inputs, sz);
                        if (r < repeat - 1)
                            Thread.Sleep(15);
                    }
                    arbitrator.MarkAgentInput(GetCursorPhysicalPosition());
                }
                return GetCursorPhysicalPosition();
            }

            if (action.Type == ActionType.KeyHold)
            {
                ExecuteKeyHold(action.Key, action.WaitMs, arbitrator, cancel);
                arbitrator.MarkAgentInput(GetCursorPhysicalPosition());
                return GetCursorPhysicalPosition();
            }

            if (action.Type == ActionType.MouseMoveRel)
            {
                ExecuteRelativeMouseMove(action.X, action.Y, action.Steps, arbitrator, cancel);
                arbitrator.MarkAgentInput(GetCursorPhysicalPosition());
                return GetCursorPhysicalPosition();
            }

            if (action.Type == ActionType.Hotkey)
            {
                ExecuteHotkey(action.Key);
                arbitrator.MarkAgentInput(GetCursorPhysicalPosition());
                return GetCursorPhysicalPosition();
            }

            return GetCursorPhysicalPosition();
        }

        internal static bool ShouldUseClipboardForTypeText(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            return text.Length > 36 || text.IndexOf('\n') >= 0 || text.IndexOf('\r') >= 0;
        }

        private static void PasteViaClipboard(string text)
        {
            if (string.IsNullOrEmpty(text)) return;

            string savedText = null;
            bool hadSavedText = false;
            bool setOk = false;

            var writeThread = new Thread(() =>
            {
                for (int i = 0; i < 2; i++)
                {
                    try
                    {
                        if (Clipboard.ContainsText())
                        {
                            savedText = Clipboard.GetText();
                            hadSavedText = savedText != null;
                        }
                        break;
                    }
                    catch { Thread.Sleep(20); }
                }

                for (int i = 0; i < 3; i++)
                {
                    try
                    {
                        Clipboard.SetText(text);
                        setOk = true;
                        break;
                    }
                    catch { Thread.Sleep(25); }
                }
            });
            writeThread.SetApartmentState(ApartmentState.STA);
            writeThread.Start();
            writeThread.Join(1500);

            if (!setOk) return;

            Thread.Sleep(80);
            ExecuteHotkey("CTRL+V");
            Thread.Sleep(140);

            if (hadSavedText && !string.Equals(savedText, text, StringComparison.Ordinal))
            {
                var restoreThread = new Thread(() =>
                {
                    try
                    {
                        if (Clipboard.ContainsText())
                        {
                            string cur = Clipboard.GetText();
                            if (!string.Equals(cur, text, StringComparison.Ordinal))
                                return;
                        }
                    }
                    catch { return; }

                    for (int i = 0; i < 2; i++)
                    {
                        try
                        {
                            Clipboard.SetText(savedText);
                            break;
                        }
                        catch { Thread.Sleep(20); }
                    }
                });
                restoreThread.SetApartmentState(ApartmentState.STA);
                restoreThread.Start();
                restoreThread.Join(800);
            }
        }

        internal static string GetForegroundWindowTitle()
        {
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return "";
            var sb = new StringBuilder(256);
            int len = GetWindowText(fg, sb, sb.Capacity);
            return len > 0 ? sb.ToString().Trim() : "";
        }

        internal static string GetForegroundProcessName()
        {
            IntPtr fg = GetForegroundWindow();
            return fg != IntPtr.Zero ? ReadWindowProcessName(fg) : "";
        }

        internal static bool IsAppForeground(string safeAppKey)
        {
            if (string.IsNullOrWhiteSpace(safeAppKey)) return false;
            SafeAppEntry entry;
            if (!SafeApps.TryGetValue(safeAppKey.Trim(), out entry))
                return false;
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return false;
            if (!string.IsNullOrEmpty(entry.WindowClass))
                return string.Equals(ReadWindowClass(fg), entry.WindowClass, StringComparison.OrdinalIgnoreCase);
            string proc = ReadWindowProcessName(fg);
            for (int i = 0; i < entry.ProcessNames.Length; i++)
            {
                if (string.Equals(proc, entry.ProcessNames[i], StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        internal static bool LaunchOrFocusAppPublic(string name, IdleCursorArbitrator arbitrator, CancellationToken cancel)
        {
            if (string.IsNullOrWhiteSpace(name) || !SafeApps.ContainsKey(name.Trim()))
                return false;
            LaunchOrFocusApp(name, arbitrator, cancel);
            return true;
        }

        internal static string GetDesktopContextSummary()
        {
            return GetDesktopContextSummary(null);
        }

        internal static string FormatWindowInventory(IList<WindowSnapshot> windows, int maxCount, int maxChars)
        {
            if (windows == null || windows.Count == 0 || maxCount <= 0 || maxChars <= 0)
                return "";

            var sb = new StringBuilder(Math.Min(maxChars, 512));
            int added = 0;
            for (int i = 0; i < windows.Count && added < maxCount; i++)
            {
                WindowSnapshot ws = windows[i];
                if (ws == null) continue;
                string title = (ws.Title ?? "").Replace('\r', ' ').Replace('\n', ' ').Replace('"', '\'').Trim();
                if (title.Length > 28) title = title.Substring(0, 25) + "...";

                var entry = new StringBuilder(80);
                entry.Append('[').Append(ws.ProcessName);
                if (title.Length > 0)
                    entry.Append(" \"").Append(title).Append('"');
                if (ws.IsMinimized)
                    entry.Append(" min");
                else if (ws.HasBounds)
                    entry.Append(" @(").Append(ws.X).Append(',').Append(ws.Y).Append(',').Append(ws.W).Append(',').Append(ws.H).Append(')');
                if (ws.IsForeground)
                    entry.Append('*');
                entry.Append(']');

                string item = entry.ToString();
                int extra = (sb.Length > 0 ? 3 : 0) + item.Length;
                if (sb.Length + extra > maxChars)
                    break;
                if (sb.Length > 0) sb.Append(" | ");
                sb.Append(item);
                added++;
            }
            return sb.ToString();
        }

        internal static string GetDesktopContextSummary(CaptureGeometry geometry)
        {
            Process selfProc = Process.GetCurrentProcess();
            int selfPid = selfProc.Id;
            string selfName = selfProc.ProcessName ?? "";
            string fgInfo = "none";
            IntPtr fg = GetForegroundWindow();
            if (fg != IntPtr.Zero)
            {
                string fgTitle = ReadWindowTitle(fg);
                string fgProc = ReadWindowProcessName(fg);
                if (!string.IsNullOrEmpty(fgProc) &&
                    !string.Equals(fgProc, selfName, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(fgProc, "Dag", StringComparison.OrdinalIgnoreCase))
                {
                    if (fgTitle.Length > 48) fgTitle = fgTitle.Substring(0, 45) + "...";
                    fgInfo = "\"" + fgTitle + "\" (" + fgProc + ")";
                }
            }

            var openApps = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var snapshots = new List<WindowSnapshot>();
            EnumWindows(delegate(IntPtr hwnd, IntPtr lp)
            {
                if (!IsWindowVisible(hwnd) || IsSelfOrShellWindow(hwnd, selfPid)) return true;
                string title = ReadWindowTitle(hwnd);
                if (title.Length == 0 || title == "Program Manager" || title == "Windows Input Experience")
                    return true;
                string proc = ReadWindowProcessName(hwnd);
                if (string.IsNullOrEmpty(proc)) return true;
                if (seen.Add(proc) && openApps.Count < 8)
                    openApps.Add(proc);

                if (snapshots.Count < 8)
                {
                    bool isMin = IsIconic(hwnd);
                    bool isFg = (hwnd == fg);
                    bool hasBounds = false;
                    int nx = 0, ny = 0, nw = 0, nh = 0;
                    if (geometry != null && !isMin)
                    {
                        RECT rect;
                        if (GetWindowRect(hwnd, out rect) && rect.Right > rect.Left && rect.Bottom > rect.Top)
                        {
                            System.Drawing.Rectangle sc = geometry.ScreenPixels;
                            double sw = Math.Max(1.0, sc.Width);
                            double sh = Math.Max(1.0, sc.Height);
                            int x1 = Math.Max(0, Math.Min(1000, (int)Math.Round((rect.Left - sc.Left) * 1000.0 / sw)));
                            int y1 = Math.Max(0, Math.Min(1000, (int)Math.Round((rect.Top - sc.Top) * 1000.0 / sh)));
                            int x2 = Math.Max(0, Math.Min(1000, (int)Math.Round((rect.Right - sc.Left) * 1000.0 / sw)));
                            int y2 = Math.Max(0, Math.Min(1000, (int)Math.Round((rect.Bottom - sc.Top) * 1000.0 / sh)));
                            if (x2 > x1 && y2 > y1)
                            {
                                nx = x1; ny = y1; nw = x2 - x1; nh = y2 - y1;
                                hasBounds = true;
                            }
                        }
                    }
                    snapshots.Add(new WindowSnapshot(proc, title, nx, ny, nw, nh, hasBounds, isMin, isFg));
                }
                return true;
            }, IntPtr.Zero);

            string openText = openApps.Count > 0 ? string.Join(", ", openApps.ToArray()) : "none";
            string baseSummary = "Foreground: " + fgInfo + " | Open: " + openText;
            string inv = FormatWindowInventory(snapshots, 6, 480);
            return inv.Length > 0 ? (baseSummary + " | Windows: " + inv) : baseSummary;
        }

        private static IntPtr FindAppWindowHwnd(SafeAppEntry entry)
        {
            if (entry == null) return IntPtr.Zero;
            int selfPid = Process.GetCurrentProcess().Id;
            IntPtr found = IntPtr.Zero;

            EnumWindows(delegate(IntPtr hwnd, IntPtr lp)
            {
                if (!IsWindowVisible(hwnd)) return true;
                uint pid;
                GetWindowThreadProcessId(hwnd, out pid);
                if (pid == 0 || (int)pid == selfPid) return true;
                string title = ReadWindowTitle(hwnd);
                if (title.Length == 0) return true;

                if (!string.IsNullOrEmpty(entry.WindowClass))
                {
                    string cls = ReadWindowClass(hwnd);
                    if (string.Equals(cls, entry.WindowClass, StringComparison.OrdinalIgnoreCase))
                    {
                        found = hwnd;
                        return false;
                    }
                    return true;
                }

                string proc = ReadWindowProcessName(hwnd);
                if (string.IsNullOrEmpty(proc)) return true;
                for (int i = 0; i < entry.ProcessNames.Length; i++)
                {
                    if (string.Equals(proc, entry.ProcessNames[i], StringComparison.OrdinalIgnoreCase))
                    {
                        found = hwnd;
                        return false;
                    }
                }
                return true;
            }, IntPtr.Zero);

            return found;
        }

        private static bool IsSelfOrShellWindow(IntPtr hwnd, int selfPid)
        {
            if (hwnd == IntPtr.Zero) return true;
            uint pid;
            GetWindowThreadProcessId(hwnd, out pid);
            if (pid == 0 || (int)pid == selfPid) return true;

            string proc = ReadWindowProcessName(hwnd);
            if (string.Equals(proc, "Dag", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(proc, "ScreenAssistant", StringComparison.OrdinalIgnoreCase))
                return true;

            string cls = ReadWindowClass(hwnd);
            if (cls == "Shell_TrayWnd" || cls == "Progman" || cls == "WorkerW" || cls == "Shell_SecondaryTrayWnd")
                return true;

            return false;
        }

        private static IntPtr FindTargetWindowHwnd(string appKey)
        {
            int selfPid = Process.GetCurrentProcess().Id;
            if (!string.IsNullOrWhiteSpace(appKey))
            {
                string key = appKey.Trim();
                SafeAppEntry entry;
                if (SafeApps.TryGetValue(key, out entry))
                {
                    IntPtr byEntry = FindAppWindowHwnd(entry);
                    if (byEntry != IntPtr.Zero)
                        return byEntry;
                }

                IntPtr bestHwnd = IntPtr.Zero;
                int bestScore = 0;
                EnumWindows(delegate(IntPtr hwnd, IntPtr lp)
                {
                    if (!IsWindowVisible(hwnd) || IsSelfOrShellWindow(hwnd, selfPid)) return true;
                    string title = ReadWindowTitle(hwnd);
                    string proc = ReadWindowProcessName(hwnd);
                    int score = 0;
                    if (!string.IsNullOrEmpty(proc) && string.Equals(proc, key, StringComparison.OrdinalIgnoreCase))
                        score = 100;
                    else if (!string.IsNullOrEmpty(title) && string.Equals(title, key, StringComparison.OrdinalIgnoreCase))
                        score = 100;
                    else if (!string.IsNullOrEmpty(title) && title.StartsWith(key, StringComparison.OrdinalIgnoreCase))
                        score = 80;
                    else if (!string.IsNullOrEmpty(title) && title.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0)
                        score = 65;
                    else if (!string.IsNullOrEmpty(proc) && proc.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0)
                        score = 60;

                    if (score > 0)
                    {
                        if (!IsIconic(hwnd)) score += 5;
                        if (score > bestScore)
                        {
                            bestScore = score;
                            bestHwnd = hwnd;
                        }
                    }
                    return true;
                }, IntPtr.Zero);
                return bestHwnd;
            }

            IntPtr fg = GetForegroundWindow();
            if (fg != IntPtr.Zero && !IsSelfOrShellWindow(fg, selfPid))
                return fg;

            // Fallback when user clicked Dag pill before saying/typing "закрой окно"
            IntPtr topOther = IntPtr.Zero;
            EnumWindows(delegate(IntPtr hwnd, IntPtr lp)
            {
                if (!IsWindowVisible(hwnd) || IsIconic(hwnd) || IsSelfOrShellWindow(hwnd, selfPid)) return true;
                string title = ReadWindowTitle(hwnd);
                if (title.Length == 0 || title == "Program Manager" || title == "Windows Input Experience")
                    return true;
                topOther = hwnd;
                return false;
            }, IntPtr.Zero);
            return topOther;
        }

        internal static bool FocusWindowSafe(string query)
        {
            if (string.IsNullOrWhiteSpace(query)) return false;
            IntPtr hwnd = FindTargetWindowHwnd(query);
            if (hwnd == IntPtr.Zero) return false;
            FocusWindowReliably(hwnd);
            Thread.Sleep(140);
            return true;
        }

        internal static bool CloseWindowSafe(string appKey)
        {
            IntPtr hwnd = FindTargetWindowHwnd(appKey);
            if (hwnd == IntPtr.Zero || IsProtectedWindow(hwnd))
                return false;
            return PostMessage(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        }

        internal static bool MinimizeWindowSafe(string appKey)
        {
            IntPtr hwnd = FindTargetWindowHwnd(appKey);
            if (hwnd == IntPtr.Zero)
                return false;
            return ShowWindow(hwnd, SW_MINIMIZE);
        }

        internal static bool MaximizeWindowSafe(string appKey)
        {
            IntPtr hwnd = FindTargetWindowHwnd(appKey);
            if (hwnd == IntPtr.Zero)
                return false;
            return ShowWindow(hwnd, SW_MAXIMIZE);
        }

        private static bool TryFocusExistingApp(SafeAppEntry entry)
        {
            IntPtr found = FindAppWindowHwnd(entry);
            if (found == IntPtr.Zero) return false;
            FocusWindowReliably(found);
            return true;
        }

        private static void FocusWindowReliably(IntPtr hwnd)
        {
            try
            {
                ShowWindow(hwnd, IsIconic(hwnd) ? SW_RESTORE : SW_SHOW);
                IntPtr fg = GetForegroundWindow();
                uint curThread = GetCurrentThreadId();
                uint ignored;
                uint fgThread = fg != IntPtr.Zero ? GetWindowThreadProcessId(fg, out ignored) : 0;
                uint targetThread = GetWindowThreadProcessId(hwnd, out ignored);

                if (fgThread != 0 && fgThread != curThread)
                    AttachThreadInput(curThread, fgThread, true);
                if (targetThread != 0 && targetThread != curThread)
                    AttachThreadInput(curThread, targetThread, true);
                try
                {
                    BringWindowToTop(hwnd);
                    SetForegroundWindow(hwnd);
                }
                finally
                {
                    if (fgThread != 0 && fgThread != curThread)
                        AttachThreadInput(curThread, fgThread, false);
                    if (targetThread != 0 && targetThread != curThread)
                        AttachThreadInput(curThread, targetThread, false);
                }
            }
            catch { }
        }

        private static void LaunchOrFocusApp(string name, IdleCursorArbitrator arbitrator, CancellationToken cancel)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            string trimmed = name.Trim();
            if (IsBlockedAppQuery(trimmed)) return;

            SafeAppEntry entry;
            if (!SafeApps.TryGetValue(trimmed, out entry))
            {
                if (FocusWindowSafe(trimmed))
                    return;

                string lnkPath;
                if (TryResolveStartMenuShortcut(trimmed, out lnkPath))
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo(lnkPath) { UseShellExecute = true });
                        Thread.Sleep(600);
                    }
                    catch { }
                }
                return;
            }

            // Single-instance focus-first: NEVER spawn a duplicate Paint/Chrome/Notepad window!
            if (TryFocusExistingApp(entry))
            {
                Thread.Sleep(260);
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo(entry.Target) { UseShellExecute = true });
            }
            catch { return; }

            // Poll until the newly launched window appears and is ready for drawing/input
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 3200)
            {
                cancel.ThrowIfCancellationRequested();
                if (arbitrator.PollDoubleEscape())
                    throw new OperationCanceledException();

                if (TryFocusExistingApp(entry))
                {
                    Thread.Sleep(450); // let WinUI toolbar & canvas finish rendering
                    return;
                }
                Thread.Sleep(100);
            }
        }

        private static string ReadWindowTitle(IntPtr hwnd)
        {
            var sb = new StringBuilder(256);
            int len = GetWindowText(hwnd, sb, sb.Capacity);
            return len > 0 ? sb.ToString().Trim() : "";
        }

        private static string ReadWindowClass(IntPtr hwnd)
        {
            var sb = new StringBuilder(128);
            int len = GetClassName(hwnd, sb, sb.Capacity);
            return len > 0 ? sb.ToString() : "";
        }

        private static string ReadWindowProcessName(IntPtr hwnd)
        {
            try
            {
                uint pid;
                GetWindowThreadProcessId(hwnd, out pid);
                if (pid == 0) return "";
                using (Process p = Process.GetProcessById((int)pid))
                    return p.ProcessName ?? "";
            }
            catch { return ""; }
        }

        private static void MoveCursorSmooth(System.Drawing.Point target, IdleCursorArbitrator arbitrator, CancellationToken cancel)
        {
            System.Drawing.Point start = GetCursorPhysicalPosition();
            double dist = Math.Sqrt(Math.Pow(target.X - start.X, 2) + Math.Pow(target.Y - start.Y, 2));
            int steps = Math.Max(4, Math.Min(12, (int)Math.Ceiling(dist / 90.0)));
            for (int i = 1; i <= steps; i++)
            {
                cancel.ThrowIfCancellationRequested();
                if (arbitrator.PollDoubleEscape())
                    throw new OperationCanceledException();
                double t = (double)i / steps;
                var pt = new System.Drawing.Point(
                    start.X + (int)Math.Round((target.X - start.X) * t),
                    start.Y + (int)Math.Round((target.Y - start.Y) * t));
                SendMouseMoveAbsolute(pt);
                arbitrator.MarkAgentInput(pt);
                Thread.Sleep(6);
            }
            SendMouseMoveAbsolute(target);
            arbitrator.MarkAgentInput(target);
        }

        private static void SendMouseMoveAbsolute(System.Drawing.Point phys)
        {
            int vx = GetSystemMetrics(76); // SM_XVIRTUALSCREEN
            int vy = GetSystemMetrics(77); // SM_YVIRTUALSCREEN
            int vw = Math.Max(1, GetSystemMetrics(78)); // SM_CXVIRTUALSCREEN
            int vh = Math.Max(1, GetSystemMetrics(79)); // SM_CYVIRTUALSCREEN

            int normX = (int)Math.Round(((double)(phys.X - vx) * 65535.0) / Math.Max(1, vw - 1));
            int normY = (int)Math.Round(((double)(phys.Y - vy) * 65535.0) / Math.Max(1, vh - 1));
            if (normX < 0) normX = 0; else if (normX > 65535) normX = 65535;
            if (normY < 0) normY = 0; else if (normY > 65535) normY = 65535;

            var input = new Input
            {
                Type = INPUT_MOUSE,
                Data = new InputData
                {
                    Mouse = new MousePacket
                    {
                        X = normX,
                        Y = normY,
                        Flags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK,
                        Extra = AgentTag
                    }
                }
            };
            SendInput(1, new[] { input }, Marshal.SizeOf(typeof(Input)));
        }

        internal static ushort VirtualKeyToScanCode(ushort vk)
        {
            if (vk == 0) return 0;
            return (ushort)(MapVirtualKey(vk, 0) & 0xFF);
        }

        private static Input MakeKeyInput(ushort vk, bool keyUp, bool preferScanCode)
        {
            ushort scan = VirtualKeyToScanCode(vk);
            bool isMedia = (vk >= 0xAD && vk <= 0xB3);
            uint ext = IsExtendedKey(vk) ? KEYEVENTF_EXTENDEDKEY : 0;
            uint up = keyUp ? KEYEVENTF_KEYUP : 0;

            if (preferScanCode && !isMedia && scan != 0)
            {
                return MakeKeyboard(0, scan, KEYEVENTF_SCANCODE | ext | up);
            }
            return MakeKeyboard(vk, scan, ext | up);
        }

        private static void ExecuteKeyHold(string combo, int holdMs, IdleCursorArbitrator arbitrator, CancellationToken cancel)
        {
            if (string.IsNullOrWhiteSpace(combo)) return;
            string[] parts = combo.Split(new[] { '+' }, StringSplitOptions.RemoveEmptyEntries);
            var keys = new List<ushort>();
            for (int i = 0; i < parts.Length; i++)
            {
                ushort vk = ResolveVirtualKey(parts[i].Trim());
                if (vk != 0) keys.Add(vk);
            }
            if (keys.Count == 0) return;

            int duration = Math.Max(100, Math.Min(5000, holdMs > 0 ? holdMs : 800));
            int sz = Marshal.SizeOf(typeof(Input));
            var downInputs = new Input[keys.Count];
            for (int i = 0; i < keys.Count; i++)
                downInputs[i] = MakeKeyInput(keys[i], false, true);

            SendInput((uint)downInputs.Length, downInputs, sz);
            try
            {
                int waited = 0;
                while (waited < duration)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (arbitrator != null && arbitrator.PollDoubleEscape())
                        throw new OperationCanceledException();
                    int slice = Math.Min(40, duration - waited);
                    Thread.Sleep(slice);
                    waited += slice;
                }
            }
            finally
            {
                var upInputs = new Input[keys.Count];
                for (int i = 0; i < keys.Count; i++)
                    upInputs[i] = MakeKeyInput(keys[keys.Count - 1 - i], true, true);
                SendInput((uint)upInputs.Length, upInputs, sz);
            }
        }

        private static void ExecuteRelativeMouseMove(int dx, int dy, int requestedSteps, IdleCursorArbitrator arbitrator, CancellationToken cancel)
        {
            int totalDx = Math.Max(-2000, Math.Min(2000, dx));
            int totalDy = Math.Max(-1200, Math.Min(1200, dy));
            if (totalDx == 0 && totalDy == 0) return;

            int maxAbs = Math.Max(Math.Abs(totalDx), Math.Abs(totalDy));
            int steps = requestedSteps > 0
                ? Math.Max(1, Math.Min(40, requestedSteps))
                : Math.Max(4, Math.Min(28, maxAbs / 24));

            int sz = Marshal.SizeOf(typeof(Input));
            int sentX = 0;
            int sentY = 0;
            for (int s = 1; s <= steps; s++)
            {
                cancel.ThrowIfCancellationRequested();
                if (arbitrator != null && arbitrator.PollDoubleEscape())
                    throw new OperationCanceledException();

                int targetX = (int)Math.Round((double)totalDx * s / steps);
                int targetY = (int)Math.Round((double)totalDy * s / steps);
                int stepDx = targetX - sentX;
                int stepDy = targetY - sentY;
                if (stepDx != 0 || stepDy != 0)
                {
                    var input = new Input
                    {
                        Type = INPUT_MOUSE,
                        Data = new InputData
                        {
                            Mouse = new MousePacket
                            {
                                X = stepDx,
                                Y = stepDy,
                                Flags = MOUSEEVENTF_MOVE,
                                Extra = AgentTag
                            }
                        }
                    };
                    SendInput(1, new[] { input }, sz);
                    sentX += stepDx;
                    sentY += stepDy;
                }
                if (s < steps)
                    Thread.Sleep(8);
            }
        }

        private static void ExecuteHotkey(string combo)
        {
            if (string.IsNullOrWhiteSpace(combo)) return;
            string[] parts = combo.Split(new[] { '+' }, StringSplitOptions.RemoveEmptyEntries);
            var keys = new List<ushort>();
            for (int i = 0; i < parts.Length; i++)
            {
                ushort vk = ResolveVirtualKey(parts[i].Trim());
                if (vk == 0) return;
                keys.Add(vk);
            }
            if (keys.Count == 0) return;

            var inputs = new List<Input>();
            for (int i = 0; i < keys.Count; i++)
                inputs.Add(MakeKeyInput(keys[i], false, false));
            for (int i = keys.Count - 1; i >= 0; i--)
                inputs.Add(MakeKeyInput(keys[i], true, false));
            SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf(typeof(Input)));
        }

        internal static string NormalizeHotkey(string combo)
        {
            if (string.IsNullOrWhiteSpace(combo)) return "";
            string[] parts = combo.ToUpperInvariant().Split(new[] { '+' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++) parts[i] = parts[i].Trim();
            return string.Join("+", parts);
        }

        private static ushort ResolveVirtualKey(string token)
        {
            if (string.IsNullOrWhiteSpace(token)) return 0;
            ushort vk;
            if (KeyMap.TryGetValue(token, out vk))
                return vk;
            if (token.Length == 1)
            {
                char c = char.ToUpperInvariant(token[0]);
                if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))
                    return (ushort)c;
            }
            return 0;
        }

        private static bool IsExtendedKey(ushort vk)
        {
            return (vk >= 0x21 && vk <= 0x28) || vk == 0x2E || vk == 0x5B || (vk >= 0xAD && vk <= 0xB3);
        }

        private static void SendMouse(uint flags, uint data = 0)
        {
            var input = new Input
            {
                Type = INPUT_MOUSE,
                Data = new InputData { Mouse = new MousePacket { Flags = flags, Data = data, Extra = AgentTag } }
            };
            SendInput(1, new[] { input }, Marshal.SizeOf(typeof(Input)));
        }

        private static Input MakeKeyboard(ushort vk, ushort scan, uint flags)
        {
            return new Input
            {
                Type = INPUT_KEYBOARD,
                Data = new InputData { Key = new KeyPacket { VirtualKey = vk, Scan = scan, Flags = flags, Extra = AgentTag } }
            };
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Input
        {
            internal uint Type;
            internal InputData Data;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct InputData
        {
            [FieldOffset(0)] internal MousePacket Mouse;
            [FieldOffset(0)] internal KeyPacket Key;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MousePacket
        {
            internal int X, Y;
            internal uint Data, Flags, Time;
            internal UIntPtr Extra;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KeyPacket
        {
            internal ushort VirtualKey, Scan;
            internal uint Flags, Time;
            internal UIntPtr Extra;
        }

        private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            internal int Left, Top, Right, Bottom;
        }

        [DllImport("user32.dll")] private static extern bool GetPhysicalCursorPos(out System.Drawing.Point pt);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
        [DllImport("user32.dll")] private static extern uint SendInput(uint count, Input[] inputs, int size);
        [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint uCode, uint uMapType);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
        [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPhysicalPoint(System.Drawing.Point pt);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmdShow);
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder sb, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder sb, int max);
    }
}
