using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace ScreenAssistant
{
    internal sealed class LearnedSkill
    {
        public string AppProcess;
        public string GoalHint;
        public string CoordsHint;
        public int SuccessCount;
        public string LastUsedUtc;
    }

    internal sealed class LearnedLesson
    {
        public string AppProcess;
        public string RuleText;
        public string CreatedUtc;
    }

    internal sealed class SkillLearner
    {
        private const int MaxSkills = 40;
        private const int MaxLessons = 30;
        private const int MaxTerms = 25;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
        private static readonly Regex WordRegex = new Regex(@"[\p{L}\p{Nd}]{3,}", RegexOptions.CultureInvariant);

        private static readonly KeyValuePair<string, string>[] StarterVoiceFixes = new[]
        {
            new KeyValuePair<string, string>("вождь паинт", "зайди в Paint"),
            new KeyValuePair<string, string>("вождь пейнт", "зайди в Paint"),
            new KeyValuePair<string, string>("вождь пэинт", "зайди в Paint"),
            new KeyValuePair<string, string>("войти паинт", "зайди в Paint"),
            new KeyValuePair<string, string>("вкром", "в Chrome"),
            new KeyValuePair<string, string>("в хром", "в Chrome"),
            new KeyValuePair<string, string>("сеттингс", "Settings"),
            new KeyValuePair<string, string>("сеттинг с", "Settings"),
            new KeyValuePair<string, string>("пэинт", "Paint"),
            new KeyValuePair<string, string>("пейнт", "Paint"),
            new KeyValuePair<string, string>("пеинт", "Paint"),
            new KeyValuePair<string, string>("пайнт", "Paint"),
            new KeyValuePair<string, string>("паинт", "Paint"),
            new KeyValuePair<string, string>("ворк мод", "work mode"),
            new KeyValuePair<string, string>("флеш мод", "flash mode"),
            new KeyValuePair<string, string>("флэш мод", "flash mode"),
            new KeyValuePair<string, string>("даг", "Dag")
        };

        private readonly object gate = new object();
        private readonly List<LearnedSkill> skills = new List<LearnedSkill>();
        private readonly List<LearnedLesson> lessons = new List<LearnedLesson>();
        private readonly Dictionary<string, string> customVoiceFixes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> frequentTerms = new List<string>();
        private string filePath;

        internal int TotalLearnedCount
        {
            get
            {
                lock (gate)
                {
                    return skills.Count + lessons.Count + customVoiceFixes.Count;
                }
            }
        }

        internal static string DefaultPath()
        {
            string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(Path.Combine(root, "ScreenAssistant"), "dag_skills.json");
        }

        internal void Load(string customPath = null)
        {
            lock (gate)
            {
                filePath = string.IsNullOrWhiteSpace(customPath) ? DefaultPath() : customPath;
                skills.Clear();
                lessons.Clear();
                customVoiceFixes.Clear();
                frequentTerms.Clear();

                if (!File.Exists(filePath))
                    return;

                try
                {
                    string json = File.ReadAllText(filePath, Utf8);
                    var serializer = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 };
                    var root = serializer.DeserializeObject(json) as Dictionary<string, object>;
                    if (root == null) return;

                    object skObj;
                    if (root.TryGetValue("skills", out skObj) && skObj is object[])
                    {
                        var arr = (object[])skObj;
                        for (int i = 0; i < arr.Length; i++)
                        {
                            var m = arr[i] as Dictionary<string, object>;
                            if (m == null) continue;
                            var sk = new LearnedSkill
                            {
                                AppProcess = ReadStr(m, "AppProcess", ""),
                                GoalHint = ReadStr(m, "GoalHint", ""),
                                CoordsHint = ReadStr(m, "CoordsHint", ""),
                                SuccessCount = ReadInt(m, "SuccessCount", 1),
                                LastUsedUtc = ReadStr(m, "LastUsedUtc", "")
                            };
                            if (!string.IsNullOrEmpty(sk.GoalHint) && !string.IsNullOrEmpty(sk.CoordsHint))
                                skills.Add(sk);
                        }
                    }

                    object lsObj;
                    if (root.TryGetValue("lessons", out lsObj) && lsObj is object[])
                    {
                        var arr = (object[])lsObj;
                        for (int i = 0; i < arr.Length; i++)
                        {
                            var m = arr[i] as Dictionary<string, object>;
                            if (m == null) continue;
                            var ls = new LearnedLesson
                            {
                                AppProcess = ReadStr(m, "AppProcess", ""),
                                RuleText = ReadStr(m, "RuleText", ""),
                                CreatedUtc = ReadStr(m, "CreatedUtc", "")
                            };
                            if (!string.IsNullOrEmpty(ls.RuleText))
                                lessons.Add(ls);
                        }
                    }

                    object vfObj;
                    if (root.TryGetValue("voiceFixes", out vfObj) && vfObj is Dictionary<string, object>)
                    {
                        var map = (Dictionary<string, object>)vfObj;
                        foreach (KeyValuePair<string, object> kv in map)
                        {
                            string val = kv.Value as string;
                            if (!string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(val))
                                customVoiceFixes[kv.Key.Trim()] = val.Trim();
                        }
                    }

                    object ftObj;
                    if (root.TryGetValue("frequentTerms", out ftObj) && ftObj is object[])
                    {
                        var arr = (object[])ftObj;
                        for (int i = 0; i < arr.Length && frequentTerms.Count < MaxTerms; i++)
                        {
                            string term = arr[i] as string;
                            if (!string.IsNullOrWhiteSpace(term))
                                frequentTerms.Add(term.Trim());
                        }
                    }
                }
                catch { }
            }
        }

        internal string ApplyVoiceFixes(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            string result = raw.Trim();

            var pairs = new List<KeyValuePair<string, string>>();
            lock (gate)
            {
                foreach (KeyValuePair<string, string> kv in customVoiceFixes)
                    pairs.Add(kv);
            }
            for (int i = 0; i < StarterVoiceFixes.Length; i++)
                pairs.Add(StarterVoiceFixes[i]);

            // Longest match first so "вождь паинт" wins over "паинт"
            pairs.Sort((a, b) => b.Key.Length.CompareTo(a.Key.Length));

            for (int i = 0; i < pairs.Count; i++)
            {
                string from = pairs[i].Key;
                string to = pairs[i].Value;
                if (string.IsNullOrEmpty(from)) continue;
                int idx = result.IndexOf(from, StringComparison.OrdinalIgnoreCase);
                while (idx >= 0)
                {
                    bool leftOk = idx == 0 || !char.IsLetterOrDigit(result[idx - 1]);
                    int end = idx + from.Length;
                    bool rightOk = end >= result.Length || !char.IsLetterOrDigit(result[end]);
                    if (leftOk && rightOk)
                    {
                        result = result.Substring(0, idx) + to + result.Substring(end);
                        idx = result.IndexOf(from, idx + to.Length, StringComparison.OrdinalIgnoreCase);
                    }
                    else
                    {
                        idx = result.IndexOf(from, idx + 1, StringComparison.OrdinalIgnoreCase);
                    }
                }
            }
            return result;
        }

        internal void LearnVoiceFix(string heard, string intended)
        {
            string h = (heard ?? "").Trim();
            string t = (intended ?? "").Trim();
            if (h.Length < 2 || t.Length < 1 || string.Equals(h, t, StringComparison.OrdinalIgnoreCase))
                return;
            lock (gate)
            {
                customVoiceFixes[h] = t;
                AddFrequentTermsLocked(t);
                SaveLocked();
            }
        }

        internal void RecordSuccess(string appProcess, string userGoal, IList<AssistantAction> actions)
        {
            string goal = (userGoal ?? "").Trim();
            if (goal.Length == 0 || actions == null || actions.Count == 0)
                return;

            var coords = new List<string>();
            for (int i = 0; i < actions.Count && coords.Count < 4; i++)
            {
                AssistantAction a = actions[i];
                if (a == null) continue;
                if (a.Type == ActionType.Click || a.Type == ActionType.DoubleClick || a.Type == ActionType.RightClick)
                {
                    string lbl = string.IsNullOrWhiteSpace(a.Label) ? a.Type.ToString() : a.Label;
                    coords.Add(string.Format(CultureInfo.InvariantCulture, "{0}@({1},{2})", lbl, a.X, a.Y));
                }
                else if (a.Type == ActionType.UiInvoke)
                {
                    string lbl = string.IsNullOrWhiteSpace(a.Label) ? "ui_invoke" : a.Label;
                    coords.Add(string.Format(CultureInfo.InvariantCulture, "ui_invoke:{0}@({1},{2})", lbl, a.X, a.Y));
                }
                else if (a.Type == ActionType.UiSetValue)
                {
                    string lbl = string.IsNullOrWhiteSpace(a.Label) ? "ui_set_value" : a.Label;
                    coords.Add(string.Format(CultureInfo.InvariantCulture, "ui_set_value:{0}@({1},{2})", lbl, a.X, a.Y));
                }
                else if (a.Type == ActionType.LaunchApp && !string.IsNullOrWhiteSpace(a.Text))
                {
                    coords.Add("launch:" + a.Text);
                }
                else if (a.Type == ActionType.TypeText)
                {
                    coords.Add("type_text");
                }
                else if (a.Type == ActionType.Stroke)
                {
                    coords.Add("stroke");
                }
            }
            if (coords.Count == 0) return;

            string app = (appProcess ?? "").Trim().ToLowerInvariant();
            string hint = goal.Length > 64 ? goal.Substring(0, 61) + "..." : goal;
            string coordsStr = string.Join(" -> ", coords.ToArray());
            string nowIso = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);

            lock (gate)
            {
                LearnedSkill existing = null;
                for (int i = 0; i < skills.Count; i++)
                {
                    if (string.Equals(skills[i].AppProcess, app, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(skills[i].GoalHint, hint, StringComparison.OrdinalIgnoreCase))
                    {
                        existing = skills[i];
                        break;
                    }
                }
                if (existing != null)
                {
                    existing.SuccessCount++;
                    existing.CoordsHint = coordsStr;
                    existing.LastUsedUtc = nowIso;
                }
                else
                {
                    skills.Add(new LearnedSkill
                    {
                        AppProcess = app,
                        GoalHint = hint,
                        CoordsHint = coordsStr,
                        SuccessCount = 1,
                        LastUsedUtc = nowIso
                    });
                    if (skills.Count > MaxSkills)
                    {
                        skills.Sort((a, b) =>
                        {
                            int c = a.SuccessCount.CompareTo(b.SuccessCount);
                            return c != 0 ? c : string.Compare(a.LastUsedUtc, b.LastUsedUtc, StringComparison.Ordinal);
                        });
                        skills.RemoveAt(0);
                    }
                }
                AddFrequentTermsLocked(goal);
                SaveLocked();
            }
        }

        internal void RecordCorrection(string appProcess, string lastActionSummary, string userCorrection)
        {
            string corr = (userCorrection ?? "").Trim();
            if (corr.Length == 0) return;
            string app = (appProcess ?? "").Trim().ToLowerInvariant();
            string last = (lastActionSummary ?? "").Trim();
            if (last.Length > 60) last = last.Substring(0, 57) + "...";
            if (corr.Length > 80) corr = corr.Substring(0, 77) + "...";

            string rule = string.IsNullOrEmpty(app)
                ? ("Avoid " + last + "; user said: " + corr)
                : ("[" + app + "] Avoid " + last + "; user said: " + corr);

            lock (gate)
            {
                lessons.Add(new LearnedLesson
                {
                    AppProcess = app,
                    RuleText = rule,
                    CreatedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture)
                });
                while (lessons.Count > MaxLessons)
                    lessons.RemoveAt(0);
                SaveLocked();
            }
        }

        internal string BuildPromptContext(string activeAppProcess)
        {
            string app = (activeAppProcess ?? "").Trim().ToLowerInvariant();
            var sb = new StringBuilder(420);

            lock (gate)
            {
                var appSkills = new List<LearnedSkill>();
                var otherSkills = new List<LearnedSkill>();
                for (int i = skills.Count - 1; i >= 0; i--)
                {
                    if (!string.IsNullOrEmpty(app) && string.Equals(skills[i].AppProcess, app, StringComparison.OrdinalIgnoreCase))
                        appSkills.Add(skills[i]);
                    else
                        otherSkills.Add(skills[i]);
                }

                int added = 0;
                for (int i = 0; i < appSkills.Count && added < 4 && sb.Length < 340; i++, added++)
                {
                    sb.Append("- ").Append(appSkills[i].GoalHint).Append(" => ").Append(appSkills[i].CoordsHint).Append('\n');
                }
                for (int i = 0; i < otherSkills.Count && added < 4 && sb.Length < 340; i++, added++)
                {
                    sb.Append("- [").Append(otherSkills[i].AppProcess).Append("] ").Append(otherSkills[i].GoalHint)
                      .Append(" => ").Append(otherSkills[i].CoordsHint).Append('\n');
                }

                int lessonAdded = 0;
                for (int i = lessons.Count - 1; i >= 0 && lessonAdded < 2 && sb.Length < 410; i--)
                {
                    if (string.IsNullOrEmpty(app) || string.IsNullOrEmpty(lessons[i].AppProcess) ||
                        string.Equals(lessons[i].AppProcess, app, StringComparison.OrdinalIgnoreCase))
                    {
                        sb.Append("! ").Append(lessons[i].RuleText).Append('\n');
                        lessonAdded++;
                    }
                }
            }
            return sb.ToString().TrimEnd();
        }

        internal string BuildWhisperHintSuffix()
        {
            lock (gate)
            {
                if (frequentTerms.Count == 0) return "";
                var sb = new StringBuilder(90);
                for (int i = 0; i < frequentTerms.Count; i++)
                {
                    if (sb.Length + frequentTerms[i].Length + 2 > 80) break;
                    if (sb.Length > 0) sb.Append(", ");
                    sb.Append(frequentTerms[i]);
                }
                return sb.ToString();
            }
        }

        internal void Clear()
        {
            lock (gate)
            {
                skills.Clear();
                lessons.Clear();
                customVoiceFixes.Clear();
                frequentTerms.Clear();
                try
                {
                    if (!string.IsNullOrEmpty(filePath) && File.Exists(filePath))
                        File.Delete(filePath);
                }
                catch { }
            }
        }

        private void AddFrequentTermsLocked(string text)
        {
            MatchCollection matches = WordRegex.Matches(text ?? "");
            for (int i = 0; i < matches.Count; i++)
            {
                string w = matches[i].Value;
                bool exists = false;
                for (int j = 0; j < frequentTerms.Count; j++)
                {
                    if (string.Equals(frequentTerms[j], w, StringComparison.OrdinalIgnoreCase))
                    {
                        exists = true;
                        break;
                    }
                }
                if (!exists)
                {
                    frequentTerms.Add(w);
                    if (frequentTerms.Count > MaxTerms)
                        frequentTerms.RemoveAt(0);
                }
            }
        }

        private void SaveLocked()
        {
            try
            {
                string target = string.IsNullOrWhiteSpace(filePath) ? DefaultPath() : filePath;
                string dir = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                var data = new Dictionary<string, object>
                {
                    { "skills", skills.ToArray() },
                    { "lessons", lessons.ToArray() },
                    { "voiceFixes", customVoiceFixes },
                    { "frequentTerms", frequentTerms.ToArray() }
                };
                var serializer = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 };
                File.WriteAllText(target, serializer.Serialize(data), Utf8);
            }
            catch { }
        }

        private static string ReadStr(Dictionary<string, object> map, string key, string fallback)
        {
            object val;
            return map.TryGetValue(key, out val) && val is string ? (string)val : fallback;
        }

        private static int ReadInt(Dictionary<string, object> map, string key, int fallback)
        {
            object val;
            if (!map.TryGetValue(key, out val) || val == null) return fallback;
            try { return Convert.ToInt32(val, CultureInfo.InvariantCulture); }
            catch { return fallback; }
        }
    }
}
