using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace ScreenAssistant
{
    internal sealed class MemoryEpisode
    {
        public string Id;
        public string CreatedUtc;
        public string ActiveApp;
        public string Digest;
        public string Keywords;
        public string CompressedPayloadBase64;
    }

    internal sealed class MemoryStore
    {
        private const int MaxAgeHours = 24;
        private const int MaxEpisodes = 200;
        private const int MaxPayloadChars = 4000;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
        private static readonly Regex WordSplitRegex = new Regex(@"[^\p{L}\p{Nd}]+", RegexOptions.CultureInvariant);

        private readonly object gate = new object();
        private readonly List<MemoryEpisode> episodes = new List<MemoryEpisode>();
        private string storageMode = "ram";
        private string diskPath;
        private int nextSeq = 1;

        internal string MemoryMode
        {
            get { lock (gate) { return storageMode; } }
        }

        internal int EpisodeCount
        {
            get { lock (gate) { return episodes.Count; } }
        }

        internal static string DefaultDiskPath()
        {
            string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(Path.Combine(Path.Combine(root, "ScreenAssistant"), "memory"), "episodes.json.gz");
        }

        internal void Load(string mode, string customPath = null)
        {
            lock (gate)
            {
                storageMode = AppConfig.NormalizeMemoryMode(mode);
                diskPath = string.IsNullOrWhiteSpace(customPath) ? DefaultDiskPath() : customPath;
                episodes.Clear();
                nextSeq = 1;

                if (storageMode != "disk" || !File.Exists(diskPath))
                    return;

                try
                {
                    byte[] gz = File.ReadAllBytes(diskPath);
                    string json = DecompressText(gz);
                    var serializer = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
                    var arr = serializer.DeserializeObject(json) as object[];
                    if (arr == null) return;

                    DateTime cutoff = DateTime.UtcNow.AddHours(-MaxAgeHours);
                    int maxNum = 0;
                    for (int i = 0; i < arr.Length; i++)
                    {
                        var map = arr[i] as Dictionary<string, object>;
                        if (map == null) continue;
                        var ep = new MemoryEpisode
                        {
                            Id = ReadStr(map, "Id", ""),
                            CreatedUtc = ReadStr(map, "CreatedUtc", ""),
                            ActiveApp = ReadStr(map, "ActiveApp", ""),
                            Digest = ReadStr(map, "Digest", ""),
                            Keywords = ReadStr(map, "Keywords", ""),
                            CompressedPayloadBase64 = ReadStr(map, "CompressedPayloadBase64", "")
                        };
                        if (string.IsNullOrEmpty(ep.Id) || string.IsNullOrEmpty(ep.CompressedPayloadBase64))
                            continue;

                        DateTime dt = ParseUtc(ep.CreatedUtc);
                        if (dt < cutoff)
                            continue;

                        episodes.Add(ep);
                        int num = ParseEpisodeNumber(ep.Id);
                        if (num > maxNum) maxNum = num;
                    }
                    PruneLocked();
                    nextSeq = maxNum + 1;
                }
                catch
                {
                    episodes.Clear();
                    nextSeq = 1;
                }
            }
        }

        internal void SetStorageMode(string mode)
        {
            lock (gate)
            {
                storageMode = AppConfig.NormalizeMemoryMode(mode);
                if (storageMode == "disk")
                    SaveLocked();
            }
        }

        internal MemoryEpisode RecordEpisode(
            string activeApp,
            IList<string> userUtterances,
            string assistantReply,
            IList<string> executedActions,
            string webFacts)
        {
            var userList = new List<string>();
            if (userUtterances != null)
            {
                for (int i = 0; i < userUtterances.Count; i++)
                {
                    string u = (userUtterances[i] ?? "").Trim();
                    if (u.Length > 0) userList.Add(u);
                }
            }
            string reply = (assistantReply ?? "").Trim();
            string app = (activeApp ?? "").Trim();
            string facts = (webFacts ?? "").Trim();

            var actList = new List<string>();
            if (executedActions != null)
            {
                for (int i = 0; i < executedActions.Count; i++)
                {
                    string a = (executedActions[i] ?? "").Trim();
                    if (a.Length > 0) actList.Add(a);
                }
            }

            if (userList.Count == 0 && reply.Length == 0 && actList.Count == 0 && facts.Length == 0)
                return null;

            DateTime now = DateTime.UtcNow;
            string joinedUser = string.Join(" | ", userList.ToArray());
            string digest = BuildDigest(app, joinedUser, reply, actList.Count);

            var payload = new StringBuilder(1024);
            payload.Append("Time (UTC): ").Append(now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)).Append('\n');
            if (app.Length > 0)
                payload.Append("Active app: ").Append(app).Append('\n');
            if (joinedUser.Length > 0)
                payload.Append("User: ").Append(joinedUser).Append('\n');
            if (reply.Length > 0)
                payload.Append("Assistant: ").Append(reply).Append('\n');
            if (actList.Count > 0)
                payload.Append("Actions: ").Append(string.Join("; ", actList.ToArray())).Append('\n');
            if (facts.Length > 0)
                payload.Append("Facts: ").Append(facts).Append('\n');

            string rawPayload = payload.ToString();
            if (rawPayload.Length > MaxPayloadChars)
                rawPayload = rawPayload.Substring(0, MaxPayloadChars) + "\n...[truncated]";

            string keywords = ExtractKeywords(app + " " + joinedUser + " " + reply + " " + facts);
            byte[] gz = CompressText(rawPayload);

            lock (gate)
            {
                var ep = new MemoryEpisode
                {
                    Id = string.Format(CultureInfo.InvariantCulture, "ep_{0:D3}", nextSeq++),
                    CreatedUtc = now.ToString("o", CultureInfo.InvariantCulture),
                    ActiveApp = app,
                    Digest = digest,
                    Keywords = keywords,
                    CompressedPayloadBase64 = Convert.ToBase64String(gz)
                };
                episodes.Add(ep);
                PruneLocked();
                if (storageMode == "disk")
                    SaveLocked();
                return ep;
            }
        }

        internal string BuildCompressedIndexPrompt(int maxItems, string uiLang)
        {
            bool en = string.Equals(uiLang, "en", StringComparison.OrdinalIgnoreCase);
            lock (gate)
            {
                if (episodes.Count == 0)
                    return "";

                int count = Math.Max(1, Math.Min(maxItems, episodes.Count));
                int start = episodes.Count - count;
                DateTime now = DateTime.UtcNow;
                var sb = new StringBuilder(count * 96);
                for (int i = start; i < episodes.Count; i++)
                {
                    MemoryEpisode ep = episodes[i];
                    string age = FormatAge(ParseUtc(ep.CreatedUtc), now, en);
                    sb.Append("- ").Append(ep.Id).Append(" (").Append(age).Append("): ").Append(ep.Digest).Append('\n');
                }
                return sb.ToString().TrimEnd();
            }
        }

        internal string ExpandEpisode(string id)
        {
            string target = (id ?? "").Trim();
            if (target.Length == 0)
                return "Episode not found.";

            lock (gate)
            {
                for (int i = episodes.Count - 1; i >= 0; i--)
                {
                    if (string.Equals(episodes[i].Id, target, StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            byte[] gz = Convert.FromBase64String(episodes[i].CompressedPayloadBase64);
                            return "[" + episodes[i].Id + "]\n" + DecompressText(gz);
                        }
                        catch
                        {
                            return "Episode " + target + " could not be decompressed.";
                        }
                    }
                }
            }
            return "Episode not found: " + target;
        }

        internal string SearchEpisodes(string query, int maxMatches = 4)
        {
            string[] tokens = Tokenize(query);
            if (tokens.Length == 0)
                return "No search query.";

            var matches = new List<KeyValuePair<int, string>>();
            DateTime now = DateTime.UtcNow;

            lock (gate)
            {
                for (int i = episodes.Count - 1; i >= 0; i--)
                {
                    MemoryEpisode ep = episodes[i];
                    int score = 0;
                    string meta = ((ep.ActiveApp ?? "") + " " + (ep.Digest ?? "") + " " + (ep.Keywords ?? "")).ToLowerInvariant();
                    for (int t = 0; t < tokens.Length; t++)
                    {
                        if (meta.IndexOf(tokens[t], StringComparison.OrdinalIgnoreCase) >= 0)
                            score += 3;
                    }

                    string fullText = null;
                    if (score == 0 || tokens.Length >= 1)
                    {
                        try
                        {
                            byte[] gz = Convert.FromBase64String(ep.CompressedPayloadBase64);
                            fullText = DecompressText(gz);
                            string lowerFull = fullText.ToLowerInvariant();
                            for (int t = 0; t < tokens.Length; t++)
                            {
                                if (lowerFull.IndexOf(tokens[t], StringComparison.OrdinalIgnoreCase) >= 0)
                                    score += 1;
                            }
                        }
                        catch { }
                    }

                    if (score > 0)
                    {
                        string age = FormatAge(ParseUtc(ep.CreatedUtc), now, true);
                        string excerpt = fullText != null ? BuildExcerpt(fullText, tokens[0], 320) : ep.Digest;
                        string formatted = "[" + ep.Id + " | " + age + "] " + ep.Digest + "\n" + excerpt;
                        matches.Add(new KeyValuePair<int, string>(score, formatted));
                    }
                }
            }

            if (matches.Count == 0)
                return "No matching episodes found for: " + query;

            matches.Sort((a, b) => b.Key.CompareTo(a.Key));
            int limit = Math.Max(1, Math.Min(maxMatches, matches.Count));
            var sb = new StringBuilder(limit * 360);
            for (int i = 0; i < limit; i++)
            {
                if (i > 0) sb.Append("\n---\n");
                sb.Append(matches[i].Value);
            }
            return sb.ToString();
        }

        internal void Clear()
        {
            lock (gate)
            {
                episodes.Clear();
                nextSeq = 1;
                try
                {
                    if (!string.IsNullOrEmpty(diskPath) && File.Exists(diskPath))
                        File.Delete(diskPath);
                }
                catch { }
            }
        }

        private void PruneLocked()
        {
            DateTime cutoff = DateTime.UtcNow.AddHours(-MaxAgeHours);
            for (int i = episodes.Count - 1; i >= 0; i--)
            {
                if (ParseUtc(episodes[i].CreatedUtc) < cutoff)
                    episodes.RemoveAt(i);
            }
            while (episodes.Count > MaxEpisodes)
                episodes.RemoveAt(0);
        }

        private void SaveLocked()
        {
            try
            {
                string target = string.IsNullOrWhiteSpace(diskPath) ? DefaultDiskPath() : diskPath;
                string dir = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                var serializer = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
                string json = serializer.Serialize(episodes);
                byte[] gz = CompressText(json);
                string tmp = target + ".tmp";
                File.WriteAllBytes(tmp, gz);
                if (File.Exists(target)) File.Delete(target);
                File.Move(tmp, target);
            }
            catch { }
        }

        internal static byte[] CompressText(string text)
        {
            byte[] raw = Utf8.GetBytes(text ?? "");
            using (var ms = new MemoryStream())
            {
                using (var gz = new GZipStream(ms, CompressionMode.Compress, true))
                {
                    gz.Write(raw, 0, raw.Length);
                }
                return ms.ToArray();
            }
        }

        internal static string DecompressText(byte[] gzipBytes)
        {
            if (gzipBytes == null || gzipBytes.Length == 0)
                return "";
            using (var input = new MemoryStream(gzipBytes))
            using (var gz = new GZipStream(input, CompressionMode.Decompress))
            using (var output = new MemoryStream())
            {
                gz.CopyTo(output);
                return Utf8.GetString(output.ToArray());
            }
        }

        private static string BuildDigest(string app, string user, string reply, int actionCount)
        {
            var sb = new StringBuilder(160);
            if (!string.IsNullOrEmpty(app))
                sb.Append('[').Append(TruncateSingleLine(app, 24)).Append("] ");
            if (!string.IsNullOrEmpty(user))
                sb.Append(TruncateSingleLine(user, 76));
            if (actionCount > 0)
                sb.Append(" (").Append(actionCount).Append(" act)");
            else if (!string.IsNullOrEmpty(reply))
                sb.Append(" -> ").Append(TruncateSingleLine(reply, 42));

            string s = sb.ToString().Trim();
            return s.Length <= 140 ? s : s.Substring(0, 137) + "...";
        }

        private static string ExtractKeywords(string text)
        {
            string[] tokens = Tokenize(text);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var kept = new List<string>();
            for (int i = 0; i < tokens.Length && kept.Count < 18; i++)
            {
                if (tokens[i].Length >= 3 && seen.Add(tokens[i]))
                    kept.Add(tokens[i]);
            }
            return string.Join(" ", kept.ToArray());
        }

        private static string[] Tokenize(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return new string[0];
            string[] parts = WordSplitRegex.Split(text.ToLowerInvariant());
            var result = new List<string>();
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i].Length >= 2)
                    result.Add(parts[i]);
            }
            return result.ToArray();
        }

        private static string BuildExcerpt(string fullText, string token, int maxLen)
        {
            string clean = (fullText ?? "").Replace("\r", " ").Replace("\n", " | ").Trim();
            int idx = string.IsNullOrEmpty(token) ? -1 : clean.IndexOf(token, StringComparison.OrdinalIgnoreCase);
            if (idx < 0 || clean.Length <= maxLen)
                return clean.Length <= maxLen ? clean : clean.Substring(0, maxLen) + "...";

            int start = Math.Max(0, idx - 80);
            int len = Math.Min(maxLen, clean.Length - start);
            string slice = clean.Substring(start, len);
            if (start > 0) slice = "..." + slice;
            if (start + len < clean.Length) slice += "...";
            return slice;
        }

        private static string TruncateSingleLine(string s, int max)
        {
            string clean = (s ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
            return clean.Length <= max ? clean : clean.Substring(0, Math.Max(1, max - 3)) + "...";
        }

        private static string FormatAge(DateTime createdUtc, DateTime nowUtc, bool en)
        {
            TimeSpan age = nowUtc - createdUtc;
            if (age.TotalMinutes < 1) return en ? "just now" : "только что";
            if (age.TotalMinutes < 60)
            {
                int m = (int)Math.Floor(age.TotalMinutes);
                return en ? (m + "m ago") : (m + " мин назад");
            }
            int h = (int)Math.Floor(age.TotalHours);
            return en ? (h + "h ago") : (h + " ч назад");
        }

        private static DateTime ParseUtc(string iso)
        {
            DateTime dt;
            if (DateTime.TryParse(iso, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out dt))
                return dt;
            return DateTime.UtcNow;
        }

        private static int ParseEpisodeNumber(string id)
        {
            if (string.IsNullOrEmpty(id)) return 0;
            int idx = id.LastIndexOf('_');
            if (idx < 0 || idx >= id.Length - 1) return 0;
            int num;
            return int.TryParse(id.Substring(idx + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out num) ? num : 0;
        }

        private static string ReadStr(Dictionary<string, object> map, string key, string fallback)
        {
            object val;
            return map.TryGetValue(key, out val) && val is string ? (string)val : fallback;
        }
    }
}
