using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace ScreenAssistant
{
    internal enum SafetyLevel
    {
        RequestReview = 0,
        Auto = 1,
        Turbo = 2
    }

    internal sealed class AppConfig
    {
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("ScreenAssistant-DPAPI-v1");
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        public int ConfigVersion;
        public string BaseUrl;
        public string ModelId;
        public string SmartModelId;
        public string EncryptedApiKey;
        public int SafetyLevelValue;
        public bool AllowDesktopControl;
        public bool AllowWebSearch;
        public bool ZeroStealCursor;
        public int MouseIdleMs;
        public string SttProvider;    // "local_turbo", "cloud", "local_small", "local_base"
        public string WhisperModel;   // "turbo", "small", "base"
        public string MemoryMode;     // "ram" (default), "disk"
        public string VoiceMode;      // "live" (default), "wake", "ptt"
        public string WorkMode;       // "flash" (default), "work"
        public int MicDeviceIndex;    // -1 = system default
        public string UiLanguage;
        public string SpeechLanguage; // "auto", "ru", "en"
        public int MaxCaptureWidth;
        public int JpegQuality;
        public double VadThreshold;
        public int MaxMacroSteps;

        public AppConfig()
        {
            ConfigVersion = 4;
            BaseUrl = "https://openrouter.ai/api/v1";
            ModelId = "google/gemini-2.5-flash";
            SmartModelId = "";
            EncryptedApiKey = "";
            SafetyLevelValue = (int)SafetyLevel.Auto;
            AllowDesktopControl = true;
            AllowWebSearch = true;
            ZeroStealCursor = true;
            MouseIdleMs = 200;
            SttProvider = "local_turbo";
            WhisperModel = "turbo";
            MemoryMode = "ram";
            VoiceMode = "live";
            WorkMode = "flash";
            MicDeviceIndex = -1;
            UiLanguage = "en";
            SpeechLanguage = "en";
            MaxCaptureWidth = 1024;
            JpegQuality = 70;
            VadThreshold = 0.004;
            MaxMacroSteps = 12;
        }

        internal SafetyLevel Safety
        {
            get
            {
                if (SafetyLevelValue < 0 || SafetyLevelValue > 2)
                    return SafetyLevel.Auto;
                return (SafetyLevel)SafetyLevelValue;
            }
            set { SafetyLevelValue = (int)value; }
        }

        internal static string NormalizeSttProvider(string raw)
        {
            string s = (raw ?? "").Trim().ToLowerInvariant();
            if (s == "local_turbo" || s == "turbo" || s == "large-v3-turbo") return "local_turbo";
            if (s == "local_small" || s == "small") return "local_small";
            if (s == "local_base" || s == "base") return "local_base";
            return "cloud";
        }

        internal static string NormalizeMemoryMode(string raw)
        {
            string s = (raw ?? "").Trim().ToLowerInvariant();
            return s == "disk" ? "disk" : "ram";
        }

        internal static string NormalizeVoiceMode(string raw)
        {
            string s = (raw ?? "").Trim().ToLowerInvariant();
            if (s == "wake") return "wake";
            if (s == "ptt") return "ptt";
            return "live";
        }

        internal static string NormalizeWorkMode(string raw)
        {
            string s = (raw ?? "").Trim().ToLowerInvariant();
            if (s == "work" || s == "craft" || s == "deep") return "work";
            return "flash";
        }

        internal static string DefaultConfigPath()
        {
            string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(Path.Combine(root, "ScreenAssistant"), "config.json");
        }

        internal string GetApiKey()
        {
            if (string.IsNullOrEmpty(EncryptedApiKey))
                return "";
            try
            {
                byte[] cipher = Convert.FromBase64String(EncryptedApiKey);
                byte[] plain = ProtectedData.Unprotect(cipher, Entropy, DataProtectionScope.CurrentUser);
                string key = Utf8.GetString(plain);
                Array.Clear(plain, 0, plain.Length);
                return key;
            }
            catch
            {
                return "";
            }
        }

        internal void SetApiKey(string plainKey)
        {
            if (string.IsNullOrWhiteSpace(plainKey))
            {
                EncryptedApiKey = "";
                return;
            }
            byte[] plain = Utf8.GetBytes(plainKey.Trim());
            try
            {
                byte[] cipher = ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser);
                EncryptedApiKey = Convert.ToBase64String(cipher);
            }
            finally
            {
                Array.Clear(plain, 0, plain.Length);
            }
        }

        internal static AppConfig Load(string path = null)
        {
            string target = path ?? DefaultConfigPath();
            var cfg = new AppConfig();
            if (!File.Exists(target))
                return cfg;
            try
            {
                string json = File.ReadAllText(target, Utf8);
                var serializer = new JavaScriptSerializer();
                var map = serializer.DeserializeObject(json) as Dictionary<string, object>;
                if (map == null)
                    return cfg;

                int loadedVersion = map.ContainsKey("ConfigVersion")
                    ? ReadInt(map, "ConfigVersion", 1, 1, 100)
                    : 1;

                cfg.BaseUrl = ReadString(map, "BaseUrl", cfg.BaseUrl);
                cfg.ModelId = ReadString(map, "ModelId", cfg.ModelId);
                cfg.SmartModelId = ReadString(map, "SmartModelId", "");
                cfg.EncryptedApiKey = ReadString(map, "EncryptedApiKey", "");

                if (map.ContainsKey("SafetyLevelValue"))
                    cfg.SafetyLevelValue = ReadInt(map, "SafetyLevelValue", cfg.SafetyLevelValue, 0, 2);
                else if (map.ContainsKey("SafetyLevel"))
                    cfg.SafetyLevelValue = ReadInt(map, "SafetyLevel", cfg.SafetyLevelValue, 0, 2);
                else if (map.ContainsKey("Mode"))
                {
                    int oldMode = ReadInt(map, "Mode", 1, 0, 2);
                    cfg.SafetyLevelValue = oldMode == 2 ? (int)SafetyLevel.Turbo : (int)SafetyLevel.Auto;
                }

                cfg.AllowDesktopControl = ReadBool(map, "AllowDesktopControl", cfg.AllowDesktopControl);
                cfg.AllowWebSearch = ReadBool(map, "AllowWebSearch", cfg.AllowWebSearch);
                cfg.ZeroStealCursor = ReadBool(map, "ZeroStealCursor", cfg.ZeroStealCursor);
                cfg.MouseIdleMs = ReadInt(map, "MouseIdleMs", cfg.MouseIdleMs, 100, 2000);

                if (map.ContainsKey("SttProvider"))
                {
                    cfg.SttProvider = NormalizeSttProvider(ReadString(map, "SttProvider", "local_turbo"));
                }
                else
                {
                    cfg.SttProvider = "local_turbo";
                }
                string wm = ReadString(map, "WhisperModel", cfg.WhisperModel);
                if (string.Equals(wm, "base", StringComparison.OrdinalIgnoreCase)) cfg.WhisperModel = "base";
                else if (string.Equals(wm, "small", StringComparison.OrdinalIgnoreCase)) cfg.WhisperModel = "small";
                else cfg.WhisperModel = "turbo";

                cfg.MemoryMode = NormalizeMemoryMode(ReadString(map, "MemoryMode", "ram"));
                cfg.VoiceMode = NormalizeVoiceMode(ReadString(map, "VoiceMode", "live"));
                cfg.WorkMode = NormalizeWorkMode(ReadString(map, "WorkMode", "flash"));
                cfg.MicDeviceIndex = ReadInt(map, "MicDeviceIndex", -1, -1, 32);

                cfg.UiLanguage = ReadString(map, "UiLanguage", cfg.UiLanguage);
                string sl = ReadString(map, "SpeechLanguage", cfg.SpeechLanguage);
                if (sl == "ru" && !map.ContainsKey("SttProvider"))
                    sl = "auto";
                cfg.SpeechLanguage = (sl == "ru" || sl == "en") ? sl : "auto";

                cfg.MaxCaptureWidth = ReadInt(map, "MaxCaptureWidth", cfg.MaxCaptureWidth, 800, 2560);
                cfg.JpegQuality = ReadInt(map, "JpegQuality", cfg.JpegQuality, 50, 95);
                cfg.VadThreshold = ReadDouble(map, "VadThreshold", cfg.VadThreshold, 0.002, 0.10);
                cfg.MaxMacroSteps = ReadInt(map, "MaxMacroSteps", cfg.MaxMacroSteps, 1, 40);

                // Migrate v1 configs to v2 far-field + turbo GPU defaults
                if (loadedVersion < 2)
                {
                    if (cfg.VadThreshold >= 0.012)
                        cfg.VadThreshold = 0.007;
                    if (cfg.SttProvider == "local_small" || cfg.SttProvider == "local_base")
                    {
                        cfg.SttProvider = "local_turbo";
                        cfg.WhisperModel = "turbo";
                    }
                    if (cfg.MouseIdleMs >= 400)
                        cfg.MouseIdleMs = 260;
                }
                // Migrate v2 configs to v3 speed + click rejection defaults (keeps ModelId/BaseUrl/Key intact!)
                if (loadedVersion < 3)
                {
                    if (string.Equals(cfg.UiLanguage, "ru", StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(cfg.SpeechLanguage, "auto", StringComparison.OrdinalIgnoreCase))
                        cfg.SpeechLanguage = "ru";
                    if (cfg.MaxCaptureWidth >= 1440)
                    {
                        cfg.MaxCaptureWidth = 1280;
                        cfg.JpegQuality = 72;
                    }
                    if (cfg.VadThreshold < 0.006)
                        cfg.VadThreshold = 0.007;
                }
                // Migrate v3 configs to v4 Dag (restores smooth VAD=0.004, enables Zero-Steal Ghost Cursor, fast 1024px frames)
                if (loadedVersion < 4)
                {
                    cfg.VadThreshold = 0.004;
                    cfg.ZeroStealCursor = true;
                    cfg.MaxCaptureWidth = 1024;
                    cfg.JpegQuality = 70;
                    cfg.MouseIdleMs = 200;
                }
                cfg.ConfigVersion = 4;
            }
            catch
            {
                // Return defaults on corrupted config
            }
            return cfg;
        }

        internal void Save(string path = null)
        {
            string target = path ?? DefaultConfigPath();
            string dir = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            var data = new Dictionary<string, object>
            {
                { "ConfigVersion", 4 },
                { "BaseUrl", BaseUrl ?? "" },
                { "ModelId", ModelId ?? "" },
                { "SmartModelId", SmartModelId ?? "" },
                { "EncryptedApiKey", EncryptedApiKey ?? "" },
                { "SafetyLevel", SafetyLevelValue },
                { "AllowDesktopControl", AllowDesktopControl },
                { "AllowWebSearch", AllowWebSearch },
                { "ZeroStealCursor", ZeroStealCursor },
                { "MouseIdleMs", MouseIdleMs },
                { "SttProvider", NormalizeSttProvider(SttProvider) },
                { "WhisperModel", WhisperModel ?? "turbo" },
                { "MemoryMode", NormalizeMemoryMode(MemoryMode) },
                { "VoiceMode", NormalizeVoiceMode(VoiceMode) },
                { "WorkMode", NormalizeWorkMode(WorkMode) },
                { "MicDeviceIndex", MicDeviceIndex },
                { "UiLanguage", UiLanguage ?? "en" },
                { "SpeechLanguage", SpeechLanguage ?? "auto" },
                { "MaxCaptureWidth", MaxCaptureWidth },
                { "JpegQuality", JpegQuality },
                { "VadThreshold", VadThreshold },
                { "MaxMacroSteps", MaxMacroSteps }
            };
            var serializer = new JavaScriptSerializer();
            File.WriteAllText(target, serializer.Serialize(data), Utf8);
        }

        private static string ReadString(Dictionary<string, object> map, string key, string fallback)
        {
            object val;
            return map.TryGetValue(key, out val) && val is string ? (string)val : fallback;
        }

        private static int ReadInt(Dictionary<string, object> map, string key, int fallback, int min, int max)
        {
            object val;
            if (!map.TryGetValue(key, out val) || val == null) return fallback;
            try
            {
                int num = Convert.ToInt32(val);
                return Math.Max(min, Math.Min(max, num));
            }
            catch { return fallback; }
        }

        private static bool ReadBool(Dictionary<string, object> map, string key, bool fallback)
        {
            object val;
            return map.TryGetValue(key, out val) && val is bool ? (bool)val : fallback;
        }

        private static double ReadDouble(Dictionary<string, object> map, string key, double fallback, double min, double max)
        {
            object val;
            if (!map.TryGetValue(key, out val) || val == null) return fallback;
            try
            {
                double num = Convert.ToDouble(val);
                return Math.Max(min, Math.Min(max, num));
            }
            catch { return fallback; }
        }
    }
}
