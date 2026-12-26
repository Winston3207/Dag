using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;

namespace ScreenAssistant
{
    internal sealed class UiElementInfo
    {
        internal readonly string Role;
        internal readonly string Name;
        internal readonly int X;
        internal readonly int Y;

        internal UiElementInfo(string role, string name, int x, int y)
        {
            Role = role ?? "";
            Name = name ?? "";
            X = x;
            Y = y;
        }
    }

    internal static class UiTreeInspector
    {
        private const int MaxVisitedNodes = 220;
        private const int MaxDepth = 7;
        private const int MaxElements = 42;
        private const int DefaultMaxChars = 1400;

        private struct QueueNode
        {
            internal AutomationElement Element;
            internal int Depth;
        }

        internal static bool NormalizePhysicalPoint(
            int physX,
            int physY,
            CaptureGeometry geometry,
            out int normX,
            out int normY)
        {
            normX = 0;
            normY = 0;
            if (geometry == null) return false;
            System.Drawing.Rectangle screen = geometry.ScreenPixels;
            if (physX < screen.Left || physX > screen.Right || physY < screen.Top || physY > screen.Bottom)
                return false;

            double spanW = Math.Max(1.0, screen.Width - 1.0);
            double spanH = Math.Max(1.0, screen.Height - 1.0);
            normX = Clamp((int)Math.Round(((physX - screen.Left) / spanW) * 1000.0), 0, 1000);
            normY = Clamp((int)Math.Round(((physY - screen.Top) / spanH) * 1000.0), 0, 1000);
            return true;
        }

        internal static string FormatCursorPointerContext(int normX, int normY, string elementRole, string elementName)
        {
            string cleanName = CleanElementName(elementName);
            if (!string.IsNullOrEmpty(elementRole) && cleanName.Length > 0)
            {
                return string.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    "Cursor: ({0},{1}) over {2} \"{3}\"",
                    normX, normY, elementRole, cleanName);
            }
            if (!string.IsNullOrEmpty(elementRole))
            {
                return string.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    "Cursor: ({0},{1}) over {2}",
                    normX, normY, elementRole);
            }
            return string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "Cursor: ({0},{1})",
                normX, normY);
        }

        internal static async Task<string> CaptureCursorContextAsync(
            CaptureGeometry geometry,
            int budgetMs,
            CancellationToken cancel)
        {
            if (geometry == null || cancel.IsCancellationRequested)
                return "";

            POINT pt;
            if (!GetPhysicalCursorPos(out pt))
                return "";

            int nx, ny;
            if (!NormalizePhysicalPoint(pt.X, pt.Y, geometry, out nx, out ny))
                return "";

            string fallback = FormatCursorPointerContext(nx, ny, null, null);
            int clampedBudget = Clamp(budgetMs, 30, 100);
            Task<string> worker = Task.Run(() => InspectPointSync(pt.X, pt.Y, nx, ny, fallback), cancel);
            Task timeout = Task.Delay(clampedBudget, cancel);
            Task finished;
            try
            {
                finished = await Task.WhenAny(worker, timeout).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return fallback;
            }

            if (!ReferenceEquals(finished, worker))
                return fallback;

            try
            {
                string res = await worker.ConfigureAwait(false);
                return string.IsNullOrEmpty(res) ? fallback : res;
            }
            catch
            {
                return fallback;
            }
        }

        private static string InspectPointSync(int physX, int physY, int nx, int ny, string fallback)
        {
            try
            {
                AutomationElement el = AutomationElement.FromPoint(new System.Windows.Point(physX, physY));
                if (el == null) return fallback;
                if (el.Current.ProcessId == Process.GetCurrentProcess().Id)
                    return fallback;

                ControlType ct = el.Current.ControlType;
                string role = MapCursorRole(ct);
                string name = el.Current.Name ?? "";
                string clean = CleanElementName(name);

                if (clean.Length == 0 || ct == ControlType.Text || ct == ControlType.Image)
                {
                    try
                    {
                        AutomationElement parent = TreeWalker.ControlViewWalker.GetParent(el);
                        if (parent != null)
                        {
                            ControlType parentCt = parent.Current.ControlType;
                            string parentRole = MapControlRole(parentCt);
                            string parentName = parent.Current.Name ?? "";
                            if (parentRole != null && CleanElementName(parentName).Length > 0)
                            {
                                role = parentRole;
                                name = parentName;
                            }
                        }
                    }
                    catch { }
                }

                return FormatCursorPointerContext(nx, ny, role, name);
            }
            catch
            {
                return fallback;
            }
        }

        internal static bool IsEditableRole(string role)
        {
            return string.Equals(role, "Edit", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(role, "Document", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(role, "Combo", StringComparison.OrdinalIgnoreCase);
        }

        internal static string FormatFocusedElementContext(string role, string name, bool isEditable, int normX, int normY, bool hasPoint)
        {
            string r = string.IsNullOrWhiteSpace(role) ? "Control" : role.Trim();
            string cleanName = CleanElementName(name);
            var sb = new StringBuilder(96);
            sb.Append("Focus: ").Append(r);
            if (cleanName.Length > 0)
                sb.Append(" \"").Append(cleanName).Append('"');
            if (hasPoint)
                sb.Append(" @(").Append(normX).Append(',').Append(normY).Append(')');
            sb.Append(isEditable ? " [TEXT_READY]" : " [NOT_TEXT_INPUT]");
            return sb.ToString();
        }

        internal static async Task<string> CaptureFocusedElementContextAsync(
            CaptureGeometry geometry,
            int budgetMs,
            CancellationToken cancel)
        {
            if (cancel.IsCancellationRequested)
                return "";

            int clampedBudget = Clamp(budgetMs, 25, 90);
            Task<string> worker = Task.Run(() => InspectFocusedSync(geometry), cancel);
            Task timeout = Task.Delay(clampedBudget, cancel);
            Task finished;
            try
            {
                finished = await Task.WhenAny(worker, timeout).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return "";
            }

            if (!ReferenceEquals(finished, worker))
                return "";

            try
            {
                return await worker.ConfigureAwait(false) ?? "";
            }
            catch
            {
                return "";
            }
        }

        private static string InspectFocusedSync(CaptureGeometry geometry)
        {
            try
            {
                AutomationElement el = AutomationElement.FocusedElement;
                if (el == null) return "";
                if (el.Current.ProcessId == Process.GetCurrentProcess().Id)
                    return "";

                ControlType ct = el.Current.ControlType;
                string role = MapCursorRole(ct);
                if (string.IsNullOrEmpty(role))
                    role = "Control";

                bool isEditable = IsEditableRole(role);
                if (!isEditable && role == "Control")
                {
                    try
                    {
                        object p;
                        if (el.TryGetCurrentPattern(ValuePattern.Pattern, out p) && p is ValuePattern)
                        {
                            if (!((ValuePattern)p).Current.IsReadOnly)
                                isEditable = true;
                        }
                    }
                    catch { }
                }

                bool hasPoint = false;
                int nx = 0, ny = 0;
                if (geometry != null)
                {
                    try
                    {
                        Rect rect = el.Current.BoundingRectangle;
                        hasPoint = NormalizeRectCenter(rect.Left, rect.Top, rect.Width, rect.Height, geometry, out nx, out ny);
                    }
                    catch { }
                }

                return FormatFocusedElementContext(role, el.Current.Name ?? "", isEditable, nx, ny, hasPoint);
            }
            catch
            {
                return "";
            }
        }

        private static string MapCursorRole(ControlType ct)
        {
            string interactive = MapControlRole(ct);
            if (interactive != null) return interactive;
            if (ct == ControlType.Text) return "Text";
            if (ct == ControlType.Image) return "Image";
            if (ct == ControlType.Document) return "Document";
            if (ct == ControlType.Window) return "Window";
            return null;
        }

        internal static bool NormalizeRectCenter(
            double left,
            double top,
            double width,
            double height,
            CaptureGeometry geometry,
            out int normX,
            out int normY)
        {
            normX = 0;
            normY = 0;
            if (geometry == null) return false;
            if (double.IsNaN(left) || double.IsInfinity(left) ||
                double.IsNaN(top) || double.IsInfinity(top) ||
                double.IsNaN(width) || double.IsInfinity(width) ||
                double.IsNaN(height) || double.IsInfinity(height))
                return false;
            if (width <= 1.0 || height <= 1.0)
                return false;

            double cx = left + width * 0.5;
            double cy = top + height * 0.5;
            System.Drawing.Rectangle screen = geometry.ScreenPixels;
            if (cx < screen.Left || cx > screen.Right || cy < screen.Top || cy > screen.Bottom)
                return false;

            double spanW = Math.Max(1.0, screen.Width - 1.0);
            double spanH = Math.Max(1.0, screen.Height - 1.0);
            normX = Clamp((int)Math.Round(((cx - screen.Left) / spanW) * 1000.0), 0, 1000);
            normY = Clamp((int)Math.Round(((cy - screen.Top) / spanH) * 1000.0), 0, 1000);
            return true;
        }

        internal static string FormatElementsSummary(IList<UiElementInfo> items, int maxChars)
        {
            if (items == null || items.Count == 0 || maxChars <= 0)
                return "";

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var sb = new StringBuilder(Math.Min(maxChars, 1024));
            for (int i = 0; i < items.Count; i++)
            {
                UiElementInfo item = items[i];
                if (item == null || string.IsNullOrEmpty(item.Role))
                    continue;

                string cleanName = CleanElementName(item.Name);
                if (cleanName.Length == 0)
                {
                    if (string.Equals(item.Role, "Edit", StringComparison.Ordinal))
                        cleanName = "input";
                    else
                        continue;
                }

                string dedupKey = item.Role + "|" + cleanName + "|" + (item.X / 4) + "|" + (item.Y / 4);
                if (!seen.Add(dedupKey))
                    continue;

                string entry = string.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    "{0} \"{1}\" ({2},{3})",
                    item.Role,
                    cleanName,
                    item.X,
                    item.Y);

                int extraLen = (sb.Length > 0 ? 3 : 0) + entry.Length;
                if (sb.Length + extraLen > maxChars)
                    break;

                if (sb.Length > 0)
                    sb.Append(" | ");
                sb.Append(entry);
            }
            return sb.ToString();
        }

        internal static bool TryInvokeElement(
            string targetName,
            CaptureGeometry geometry,
            int budgetMs,
            out int freshX,
            out int freshY)
        {
            freshX = -1;
            freshY = -1;
            string needle = (targetName ?? "").Trim();
            if (needle.Length == 0) return false;

            IntPtr fg = GetForegroundWindow();
            if (!IsInspectableForeground(fg) || DesktopExecutor.IsProtectedWindow(fg))
                return false;

            try
            {
                AutomationElement el = FindMatchingElementSync(fg, needle, false, Clamp(budgetMs, 50, 220));
                if (el == null) return false;

                try
                {
                    Rect rect = el.Current.BoundingRectangle;
                    int nx, ny;
                    if (NormalizeRectCenter(rect.Left, rect.Top, rect.Width, rect.Height, geometry, out nx, out ny))
                    {
                        freshX = nx;
                        freshY = ny;
                    }
                }
                catch { }

                object p;
                try
                {
                    if (el.TryGetCurrentPattern(InvokePattern.Pattern, out p) && p is InvokePattern)
                    {
                        ((InvokePattern)p).Invoke();
                        return true;
                    }
                }
                catch { }

                try
                {
                    if (el.TryGetCurrentPattern(TogglePattern.Pattern, out p) && p is TogglePattern)
                    {
                        ((TogglePattern)p).Toggle();
                        return true;
                    }
                }
                catch { }

                try
                {
                    if (el.TryGetCurrentPattern(SelectionItemPattern.Pattern, out p) && p is SelectionItemPattern)
                    {
                        ((SelectionItemPattern)p).Select();
                        return true;
                    }
                }
                catch { }

                try
                {
                    if (el.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out p) && p is ExpandCollapsePattern)
                    {
                        ((ExpandCollapsePattern)p).Expand();
                        return true;
                    }
                }
                catch { }
            }
            catch { }

            return false;
        }

        internal static bool TrySetElementValue(
            string targetName,
            string text,
            CaptureGeometry geometry,
            int budgetMs,
            out int freshX,
            out int freshY)
        {
            freshX = -1;
            freshY = -1;

            IntPtr fg = GetForegroundWindow();
            if (!IsInspectableForeground(fg) || DesktopExecutor.IsProtectedWindow(fg))
                return false;

            try
            {
                AutomationElement el = FindMatchingElementSync(fg, (targetName ?? "").Trim(), true, Clamp(budgetMs, 50, 220));
                if (el == null) return false;

                try
                {
                    Rect rect = el.Current.BoundingRectangle;
                    int nx, ny;
                    if (NormalizeRectCenter(rect.Left, rect.Top, rect.Width, rect.Height, geometry, out nx, out ny))
                    {
                        freshX = nx;
                        freshY = ny;
                    }
                }
                catch { }

                object p;
                try
                {
                    if (el.TryGetCurrentPattern(ValuePattern.Pattern, out p) && p is ValuePattern)
                    {
                        var vp = (ValuePattern)p;
                        if (!vp.Current.IsReadOnly)
                        {
                            try { el.SetFocus(); } catch { }
                            vp.SetValue(text ?? "");
                            return true;
                        }
                    }
                }
                catch { }

                try { el.SetFocus(); } catch { }
            }
            catch { }

            return false;
        }

        private static bool IsInspectableForeground(IntPtr fg)
        {
            if (fg == IntPtr.Zero) return false;
            uint pid;
            GetWindowThreadProcessId(fg, out pid);
            if (pid == 0 || (int)pid == Process.GetCurrentProcess().Id)
                return false;

            string cls = ReadWindowClass(fg);
            if (string.Equals(cls, "Progman", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(cls, "WorkerW", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(cls, "Shell_TrayWnd", StringComparison.OrdinalIgnoreCase))
                return false;

            return true;
        }

        private static AutomationElement FindMatchingElementSync(
            IntPtr hwnd,
            string targetName,
            bool preferEditable,
            int budgetMs)
        {
            Stopwatch sw = Stopwatch.StartNew();
            string needle = (targetName ?? "").Trim().ToLowerInvariant();
            bool anyEditable = preferEditable && (needle.Length == 0 || needle == "input");

            var cache = new CacheRequest
            {
                TreeScope = TreeScope.Element,
                TreeFilter = Automation.ControlViewCondition
            };
            cache.Add(AutomationElement.NameProperty);
            cache.Add(AutomationElement.ControlTypeProperty);
            cache.Add(AutomationElement.IsOffscreenProperty);
            cache.Add(AutomationElement.IsEnabledProperty);

            AutomationElement root = AutomationElement.FromHandle(hwnd);
            if (root == null) return null;
            root = root.GetUpdatedCache(cache);

            TreeWalker walker = TreeWalker.ControlViewWalker;
            var queue = new Queue<QueueNode>();
            queue.Enqueue(new QueueNode { Element = root, Depth = 0 });

            AutomationElement bestMatch = null;
            int bestScore = 0;
            int visited = 0;

            while (queue.Count > 0 && visited < MaxVisitedNodes && sw.ElapsedMilliseconds < budgetMs)
            {
                QueueNode node = queue.Dequeue();
                visited++;

                if (node.Depth > 0)
                {
                    try
                    {
                        if (node.Element.Cached.IsEnabled && !node.Element.Cached.IsOffscreen)
                        {
                            ControlType ct = node.Element.Cached.ControlType;
                            bool isEditable = (ct == ControlType.Edit || ct == ControlType.ComboBox || ct == ControlType.Document);
                            string name = (node.Element.Cached.Name ?? "").Trim().ToLowerInvariant();

                            if (anyEditable && ct == ControlType.Edit)
                                return node.Element;

                            if (needle.Length > 0 && name.Length > 0)
                            {
                                int score = 0;
                                if (name == needle)
                                    score = isEditable && preferEditable ? 100 : (preferEditable ? 80 : 95);
                                else if (name.IndexOf(needle, StringComparison.Ordinal) >= 0)
                                    score = isEditable && preferEditable ? 70 : (preferEditable ? 45 : 65);
                                else if (needle.IndexOf(name, StringComparison.Ordinal) >= 0 && name.Length >= 3)
                                    score = isEditable && preferEditable ? 55 : 40;

                                if (score > bestScore)
                                {
                                    bestScore = score;
                                    bestMatch = node.Element;
                                    if (bestScore >= 95)
                                        return bestMatch;
                                }
                            }
                        }
                    }
                    catch { }
                }

                if (node.Depth >= MaxDepth || visited >= MaxVisitedNodes || sw.ElapsedMilliseconds >= budgetMs)
                    continue;

                AutomationElement child = null;
                try { child = walker.GetFirstChild(node.Element, cache); }
                catch { child = null; }

                while (child != null && (visited + queue.Count) < MaxVisitedNodes && sw.ElapsedMilliseconds < budgetMs)
                {
                    queue.Enqueue(new QueueNode { Element = child, Depth = node.Depth + 1 });
                    try { child = walker.GetNextSibling(child, cache); }
                    catch { child = null; }
                }
            }

            return bestMatch;
        }

        internal static Task<string> CaptureForegroundUiTreeAsync(
            CaptureGeometry geometry,
            int budgetMs,
            CancellationToken cancel)
        {
            return CaptureForegroundUiTreeAsync(geometry, budgetMs, MaxVisitedNodes, cancel);
        }

        internal static async Task<string> CaptureForegroundUiTreeAsync(
            CaptureGeometry geometry,
            int budgetMs,
            int maxVisitedNodes,
            CancellationToken cancel)
        {
            if (geometry == null || cancel.IsCancellationRequested)
                return "";

            int clampedBudget = Clamp(budgetMs, 40, 300);
            int clampedMaxNodes = Clamp(maxVisitedNodes, 40, 400);
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero)
                return "";

            uint pid;
            GetWindowThreadProcessId(fg, out pid);
            if (pid == 0 || (int)pid == Process.GetCurrentProcess().Id)
                return "";

            string cls = ReadWindowClass(fg);
            if (string.Equals(cls, "Progman", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(cls, "WorkerW", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(cls, "Shell_TrayWnd", StringComparison.OrdinalIgnoreCase))
                return "";

            Task<string> worker = Task.Run(() => InspectHwndSync(fg, geometry, clampedBudget, clampedMaxNodes, cancel), cancel);
            Task timeout = Task.Delay(clampedBudget + 45, cancel);
            Task finished;
            try
            {
                finished = await Task.WhenAny(worker, timeout).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return "";
            }

            if (!ReferenceEquals(finished, worker))
                return "";

            try
            {
                return await worker.ConfigureAwait(false);
            }
            catch
            {
                return "";
            }
        }

        private static string InspectHwndSync(
            IntPtr hwnd,
            CaptureGeometry geometry,
            int budgetMs,
            int maxVisitedNodes,
            CancellationToken cancel)
        {
            try
            {
                Stopwatch sw = Stopwatch.StartNew();
                var cache = new CacheRequest
                {
                    TreeScope = TreeScope.Element,
                    TreeFilter = Automation.ControlViewCondition
                };
                cache.Add(AutomationElement.NameProperty);
                cache.Add(AutomationElement.ControlTypeProperty);
                cache.Add(AutomationElement.BoundingRectangleProperty);
                cache.Add(AutomationElement.IsOffscreenProperty);
                cache.Add(AutomationElement.IsEnabledProperty);

                AutomationElement root = AutomationElement.FromHandle(hwnd);
                if (root == null) return "";
                root = root.GetUpdatedCache(cache);

                TreeWalker walker = TreeWalker.ControlViewWalker;
                var queue = new Queue<QueueNode>();
                queue.Enqueue(new QueueNode { Element = root, Depth = 0 });

                var found = new List<UiElementInfo>(MaxElements);
                string foundUrl = "";
                int visited = 0;

                while (queue.Count > 0 && visited < maxVisitedNodes && found.Count < MaxElements)
                {
                    if (cancel.IsCancellationRequested || sw.ElapsedMilliseconds >= budgetMs)
                        break;

                    QueueNode node = queue.Dequeue();
                    visited++;

                    if (node.Depth > 0)
                    {
                        try
                        {
                            ControlType ct = node.Element.Cached.ControlType;
                            string role = MapControlRole(ct);
                            if (role != null && node.Element.Cached.IsEnabled && !node.Element.Cached.IsOffscreen)
                            {
                                Rect rect = node.Element.Cached.BoundingRectangle;
                                int nx, ny;
                                if (NormalizeRectCenter(rect.Left, rect.Top, rect.Width, rect.Height, geometry, out nx, out ny))
                                {
                                    string rawName = node.Element.Cached.Name ?? "";
                                    string clean = CleanElementName(rawName);
                                    if (clean.Length > 0 || string.Equals(role, "Edit", StringComparison.Ordinal))
                                        found.Add(new UiElementInfo(role, rawName, nx, ny));

                                    if (foundUrl.Length == 0 && ct == ControlType.Edit && rawName.Length > 0)
                                    {
                                        string lowerName = rawName.ToLowerInvariant();
                                        if (lowerName.IndexOf("address", StringComparison.Ordinal) >= 0 ||
                                            lowerName.IndexOf("адрес", StringComparison.Ordinal) >= 0 ||
                                            lowerName.IndexOf("url", StringComparison.Ordinal) >= 0)
                                        {
                                            try
                                            {
                                                object vpObj;
                                                if (node.Element.TryGetCurrentPattern(ValuePattern.Pattern, out vpObj) && vpObj is ValuePattern)
                                                {
                                                    string val = (((ValuePattern)vpObj).Current.Value ?? "").Trim();
                                                    if (val.Length > 0 && val.Length <= 120 && val.IndexOf(' ') < 0 &&
                                                        (val.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                                                         val.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                                                         val.IndexOf('.') >= 0))
                                                    {
                                                        foundUrl = val.Length <= 90 ? val : val.Substring(0, 90);
                                                    }
                                                }
                                            }
                                            catch { }
                                        }
                                    }
                                }
                            }
                        }
                        catch { }
                    }

                    if (node.Depth >= MaxDepth || visited >= maxVisitedNodes || found.Count >= MaxElements ||
                        sw.ElapsedMilliseconds >= budgetMs)
                        continue;

                    AutomationElement child = null;
                    try { child = walker.GetFirstChild(node.Element, cache); }
                    catch { child = null; }

                    while (child != null && (visited + queue.Count) < maxVisitedNodes)
                    {
                        if (cancel.IsCancellationRequested || sw.ElapsedMilliseconds >= budgetMs)
                            break;

                        queue.Enqueue(new QueueNode { Element = child, Depth = node.Depth + 1 });
                        try { child = walker.GetNextSibling(child, cache); }
                        catch { child = null; }
                    }
                }

                string summary = FormatElementsSummary(found, DefaultMaxChars);
                if (foundUrl.Length > 0)
                {
                    string urlTag = "URL \"" + foundUrl.Replace('"', '\'') + "\"";
                    return summary.Length > 0 ? (urlTag + " | " + summary) : urlTag;
                }
                return summary;
            }
            catch
            {
                return "";
            }
        }

        private static string MapControlRole(ControlType ct)
        {
            if (ct == null) return null;
            if (ct == ControlType.Button || ct == ControlType.SplitButton) return "Button";
            if (ct == ControlType.Edit) return "Edit";
            if (ct == ControlType.TabItem) return "Tab";
            if (ct == ControlType.MenuItem) return "Menu";
            if (ct == ControlType.ListItem || ct == ControlType.TreeItem) return "Item";
            if (ct == ControlType.CheckBox) return "Check";
            if (ct == ControlType.RadioButton) return "Radio";
            if (ct == ControlType.ComboBox) return "Combo";
            if (ct == ControlType.Hyperlink) return "Link";
            return null;
        }

        private static string CleanElementName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            var sb = new StringBuilder(Math.Min(name.Length, 48));
            bool prevSpace = false;
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (c == '\r' || c == '\n' || c == '\t' || char.IsWhiteSpace(c))
                {
                    if (!prevSpace && sb.Length > 0)
                    {
                        sb.Append(' ');
                        prevSpace = true;
                    }
                    continue;
                }
                if (c == '"') c = '\'';
                sb.Append(c);
                prevSpace = false;
                if (sb.Length >= 32) break;
            }
            return sb.ToString().Trim();
        }

        private static string ReadWindowClass(IntPtr hwnd)
        {
            try
            {
                var sb = new StringBuilder(128);
                int len = GetClassName(hwnd, sb, sb.Capacity);
                return len > 0 ? sb.ToString() : "";
            }
            catch
            {
                return "";
            }
        }

        private static int Clamp(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            internal int X;
            internal int Y;
        }

        [DllImport("user32.dll")] private static extern bool GetPhysicalCursorPos(out POINT pt);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder sb, int max);
    }
}
