using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;

namespace ScreenAssistant
{
    internal static class LocalTools
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);
        private const long MaxReadBytes = 2L * 1024L * 1024L;
        private const int MaxWriteChars = 256 * 1024;

        private static readonly HashSet<string> BlockedWriteExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".exe", ".bat", ".cmd", ".ps1", ".psm1", ".vbs", ".vbe", ".jse",
            ".wsf", ".msi", ".msp", ".dll", ".scr", ".reg", ".com", ".hta", ".lnk", ".pif"
        };

        private static readonly HashSet<string> AllowedOpenExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".html", ".htm", ".svg", ".txt", ".md", ".json", ".csv", ".xml", ".yaml", ".yml", ".log",
            ".pdf", ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".ico",
            ".mp3", ".wav", ".mp4", ".webm", ".css", ".rtf", ".docx", ".xlsx", ".pptx"
        };

        private static readonly string[] SensitiveNameFragments = new[]
        {
            ".env", "config.json", "id_rsa", "id_ed25519", ".pem", ".key",
            ".pfx", ".p12", "credentials", "secrets", "passwords", "token.json"
        };

        internal static bool ResolveSafeUserPath(string rawPath, bool forWrite, out string fullPath, out string error)
        {
            fullPath = "";
            error = "";
            string raw = (rawPath ?? "").Trim().Trim('"', '\'');
            if (raw.Length == 0)
            {
                error = "Empty path.";
                return false;
            }

            string desktop = GetCanonicalDir(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            string documents = GetCanonicalDir(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            string downloads = GetCanonicalDir(GetDownloadsFolder());
            string temp = GetCanonicalDir(Path.GetTempPath());

            var safeRoots = new List<string>();
            if (desktop.Length > 0) safeRoots.Add(desktop);
            if (documents.Length > 0) safeRoots.Add(documents);
            if (downloads.Length > 0) safeRoots.Add(downloads);
            if (temp.Length > 0) safeRoots.Add(temp);

            string candidate = MapFriendlyPrefix(raw, desktop, documents, downloads, temp);
            if (!Path.IsPathRooted(candidate))
            {
                if (forWrite && desktop.Length > 0 && candidate.IndexOf('\\') < 0 && candidate.IndexOf('/') < 0)
                    candidate = Path.Combine(desktop, candidate);
                else if (desktop.Length > 0)
                    candidate = Path.Combine(desktop, candidate);
                else
                {
                    error = "Relative path cannot be resolved safely.";
                    return false;
                }
            }

            string resolved;
            try
            {
                resolved = Path.GetFullPath(candidate);
            }
            catch
            {
                error = "Invalid path syntax.";
                return false;
            }

            bool insideAllowedRoot = false;
            for (int i = 0; i < safeRoots.Count; i++)
            {
                if (IsPathInsideRoot(resolved, safeRoots[i]))
                {
                    insideAllowedRoot = true;
                    break;
                }
            }
            if (!insideAllowedRoot)
            {
                error = "Access denied: path must be inside Desktop, Documents, Downloads, or Temp.";
                return false;
            }

            string lowerResolved = resolved.ToLowerInvariant();
            string fileName = (Path.GetFileName(resolved) ?? "").ToLowerInvariant();
            for (int i = 0; i < SensitiveNameFragments.Length; i++)
            {
                string frag = SensitiveNameFragments[i];
                if (fileName.IndexOf(frag, StringComparison.Ordinal) >= 0 ||
                    lowerResolved.IndexOf("\\" + frag, StringComparison.Ordinal) >= 0)
                {
                    error = "Access denied: sensitive file pattern blocked.";
                    return false;
                }
            }

            if (forWrite)
            {
                string ext = (Path.GetExtension(resolved) ?? "").Trim();
                if (ext.Length > 0 && BlockedWriteExtensions.Contains(ext))
                {
                    error = "Write denied: executable or script extension blocked (" + ext + ").";
                    return false;
                }
            }

            fullPath = resolved;
            return true;
        }

        internal static string ReadTextFile(string rawPath, int maxChars)
        {
            string fullPath, err;
            if (!ResolveSafeUserPath(rawPath, false, out fullPath, out err))
                return "ERROR: " + err;

            if (!File.Exists(fullPath))
                return "ERROR: File not found: " + fullPath;

            try
            {
                var info = new FileInfo(fullPath);
                if (info.Length > MaxReadBytes)
                    return "ERROR: File exceeds 2 MB limit.";

                int limit = Math.Max(100, Math.Min(16000, maxChars > 0 ? maxChars : 4000));
                string text = File.ReadAllText(fullPath, Encoding.UTF8);
                if (text.Length > limit)
                    return text.Substring(0, limit) + "\n...[truncated, total " + text.Length + " chars]";
                return text;
            }
            catch (Exception ex)
            {
                return "ERROR: " + ex.Message;
            }
        }

        internal static string WriteTextFile(string rawPath, string text, bool append)
        {
            string fullPath, err;
            if (!ResolveSafeUserPath(rawPath, true, out fullPath, out err))
                return "ERROR: " + err;

            try
            {
                string parent = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent))
                    Directory.CreateDirectory(parent);

                string content = text ?? "";
                if (content.Length > MaxWriteChars)
                    return "ERROR: Write exceeds 256 KB limit.";
                if (append)
                    File.AppendAllText(fullPath, content, Utf8NoBom);
                else
                    File.WriteAllText(fullPath, content, Utf8NoBom);

                return "OK: wrote " + content.Length + " chars to " + fullPath;
            }
            catch (Exception ex)
            {
                return "ERROR: " + ex.Message;
            }
        }

        internal static string CreateDirectorySafe(string rawPath)
        {
            string fullPath, err;
            if (!ResolveSafeUserPath(rawPath, false, out fullPath, out err))
                return "ERROR: " + err;

            if (File.Exists(fullPath))
                return "ERROR: A file already exists at " + fullPath;

            try
            {
                Directory.CreateDirectory(fullPath);
                return "OK: directory ready: " + fullPath;
            }
            catch (Exception ex)
            {
                return "ERROR: " + ex.Message;
            }
        }

        internal static string MovePathSafe(string rawSource, string rawDestination)
        {
            string srcFull, srcErr;
            if (!ResolveSafeUserPath(rawSource, false, out srcFull, out srcErr))
                return "ERROR: " + srcErr;

            if (IsSafeRootDir(srcFull))
                return "ERROR: Cannot move a protected root folder.";

            bool srcIsFile = File.Exists(srcFull);
            bool srcIsDir = Directory.Exists(srcFull);
            if (!srcIsFile && !srcIsDir)
                return "ERROR: Source not found: " + srcFull;

            string dstFull, dstErr;
            if (!ResolveSafeUserPath(rawDestination, true, out dstFull, out dstErr))
                return "ERROR: " + dstErr;

            if (Directory.Exists(dstFull))
            {
                string trimmedSrc = srcFull.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string leaf = Path.GetFileName(trimmedSrc);
                if (string.IsNullOrEmpty(leaf))
                    return "ERROR: Invalid source name.";

                if (!ResolveSafeUserPath(Path.Combine(dstFull, leaf), true, out dstFull, out dstErr))
                    return "ERROR: " + dstErr;
            }

            string normSrc = srcFull.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string normDst = dstFull.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(normSrc, normDst, StringComparison.OrdinalIgnoreCase))
                return "OK: already at " + dstFull;

            if (srcIsDir && IsPathInsideRoot(dstFull, srcFull))
                return "ERROR: Cannot move a folder inside itself.";

            if (File.Exists(dstFull) || Directory.Exists(dstFull))
                return "ERROR: Destination already exists: " + dstFull;

            try
            {
                string parent = Path.GetDirectoryName(dstFull);
                if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent))
                    Directory.CreateDirectory(parent);

                if (srcIsFile)
                    File.Move(srcFull, dstFull);
                else
                    Directory.Move(srcFull, dstFull);

                return "OK: moved to " + dstFull;
            }
            catch (Exception ex)
            {
                return "ERROR: " + ex.Message;
            }
        }

        internal static bool ValidateOpenPath(string rawPath, out string fullPath, out bool isDirectory, out string error)
        {
            isDirectory = false;
            if (!ResolveSafeUserPath(rawPath, false, out fullPath, out error))
                return false;

            if (Directory.Exists(fullPath))
            {
                isDirectory = true;
                return true;
            }

            if (!File.Exists(fullPath))
            {
                error = "Path not found: " + fullPath;
                return false;
            }

            string ext = (Path.GetExtension(fullPath) ?? "").Trim();
            if (ext.Length == 0 || !AllowedOpenExtensions.Contains(ext))
            {
                error = "Open denied: file type not in safe viewer allowlist (" + (ext.Length > 0 ? ext : "no extension") + ").";
                return false;
            }

            return true;
        }

        internal static string OpenPathSafe(string rawPath)
        {
            string fullPath, err;
            bool isDir;
            if (!ValidateOpenPath(rawPath, out fullPath, out isDir, out err))
                return "ERROR: " + err;

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = fullPath,
                    UseShellExecute = true
                });
                return "OK: opened " + fullPath;
            }
            catch (Exception ex)
            {
                return "ERROR: " + ex.Message;
            }
        }

        private static bool IsSafeRootDir(string fullPath)
        {
            if (string.IsNullOrEmpty(fullPath))
                return false;

            string norm = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string[] roots = new[]
            {
                GetCanonicalDir(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)),
                GetCanonicalDir(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
                GetCanonicalDir(GetDownloadsFolder()),
                GetCanonicalDir(Path.GetTempPath())
            };
            for (int i = 0; i < roots.Length; i++)
            {
                if (roots[i].Length > 0 && string.Equals(norm, roots[i], StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        internal static string ListDirectory(string rawPath, int maxEntries)
        {
            string target = string.IsNullOrWhiteSpace(rawPath) ? "Desktop" : rawPath;
            string fullPath, err;
            if (!ResolveSafeUserPath(target, false, out fullPath, out err))
                return "ERROR: " + err;

            if (!Directory.Exists(fullPath))
                return "ERROR: Directory not found: " + fullPath;

            try
            {
                int limit = Math.Max(1, Math.Min(100, maxEntries > 0 ? maxEntries : 40));
                var sb = new StringBuilder(1024);
                sb.Append(fullPath).Append(":\n");
                int count = 0;

                string[] dirs = Directory.GetDirectories(fullPath);
                Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < dirs.Length && count < limit; i++)
                {
                    sb.Append("[DIR] ").Append(Path.GetFileName(dirs[i])).Append('\n');
                    count++;
                }

                string[] files = Directory.GetFiles(fullPath);
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < files.Length && count < limit; i++)
                {
                    string f = files[i];
                    long kb = 0;
                    try { kb = Math.Max(1L, (new FileInfo(f).Length + 1023L) / 1024L); } catch { }
                    sb.Append(Path.GetFileName(f)).Append(" (").Append(kb).Append(" KB)\n");
                    count++;
                }

                int total = dirs.Length + files.Length;
                if (total > count)
                    sb.Append("... and ").Append(total - count).Append(" more entries");
                else if (count == 0)
                    sb.Append("(empty directory)");

                return sb.ToString().TrimEnd();
            }
            catch (Exception ex)
            {
                return "ERROR: " + ex.Message;
            }
        }

        internal static string ReadClipboardText(int maxChars)
        {
            string result = "";
            bool hasText = false;
            var t = new Thread(() =>
            {
                try
                {
                    if (Clipboard.ContainsText())
                    {
                        hasText = true;
                        result = Clipboard.GetText() ?? "";
                    }
                }
                catch { }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            if (!t.Join(1200))
                return "(clipboard timeout)";

            if (!hasText || string.IsNullOrEmpty(result))
                return "(clipboard is empty or non-text)";

            int limit = Math.Max(100, Math.Min(16000, maxChars > 0 ? maxChars : 4000));
            if (result.Length > limit)
                return result.Substring(0, limit) + "\n...[truncated, total " + result.Length + " chars]";
            return result;
        }

        internal static string WriteClipboardText(string text)
        {
            string safe = text ?? "";
            if (safe.Length > 8000)
                safe = safe.Substring(0, 8000);

            bool ok = false;
            var t = new Thread(() =>
            {
                try
                {
                    Clipboard.SetText(safe);
                    ok = true;
                }
                catch { }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            if (!t.Join(1200))
                return "ERROR: clipboard timeout";

            return ok ? ("OK: copied " + safe.Length + " chars to clipboard") : "ERROR: clipboard write failed";
        }

        private static string MapFriendlyPrefix(string raw, string desktop, string documents, string downloads, string temp)
        {
            string normalized = raw.Replace('/', '\\');
            string[] prefixes = new[]
            {
                "рабочий стол", desktop,
                "desktop", desktop,
                "документы", documents,
                "documents", documents,
                "загрузки", downloads,
                "downloads", downloads,
                "temp", temp
            };

            for (int i = 0; i < prefixes.Length; i += 2)
            {
                string alias = prefixes[i];
                string root = prefixes[i + 1];
                if (string.IsNullOrEmpty(root)) continue;

                if (string.Equals(normalized, alias, StringComparison.OrdinalIgnoreCase))
                    return root;

                if (normalized.StartsWith(alias + "\\", StringComparison.OrdinalIgnoreCase))
                {
                    string rest = normalized.Substring(alias.Length + 1);
                    return Path.Combine(root, rest);
                }
            }
            return normalized;
        }

        private static bool IsPathInsideRoot(string fullPath, string root)
        {
            if (string.IsNullOrEmpty(fullPath) || string.IsNullOrEmpty(root))
                return false;

            string normRoot = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(fullPath, normRoot, StringComparison.OrdinalIgnoreCase))
                return true;

            string prefix = normRoot + Path.DirectorySeparatorChar;
            return fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        private static string GetDownloadsFolder()
        {
            try
            {
                string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrEmpty(profile))
                    return Path.Combine(profile, "Downloads");
            }
            catch { }
            return "";
        }

        private static string GetCanonicalDir(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return "";
            try { return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
            catch { return ""; }
        }
    }
}
