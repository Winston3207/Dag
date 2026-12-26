using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace ScreenAssistant
{
    internal sealed class LatencyTrace
    {
        private readonly Stopwatch totalWatch = Stopwatch.StartNew();

        internal string Source;
        internal string Route;
        internal string WorkMode;
        internal string ModelId;
        internal int Steps;
        internal int ActionsCount;
        internal int DrawsCount;
        internal bool UsedReflex;
        internal bool UsedApi;
        internal bool ScreenCacheHit;
        internal bool UsedZoom;
        internal int SelfVerifyRetries;
        internal long SttMs;
        internal long ReflexMs;
        internal long CaptureMs;
        internal long ContextMs;
        internal long ApiTtftMs;
        internal long ApiTotalMs;
        internal long ToolMs;
        internal long ExecMs;
        internal long TurnMs;
        internal long E2eMs;
        internal bool Finished;

        internal LatencyTrace(string source, string modelId, long sttMs)
        {
            Source = string.IsNullOrEmpty(source) ? "text" : source;
            Route = "api";
            WorkMode = "flash";
            ModelId = modelId ?? "";
            Steps = 0;
            ActionsCount = 0;
            DrawsCount = 0;
            UsedReflex = false;
            UsedApi = false;
            ScreenCacheHit = false;
            UsedZoom = false;
            SelfVerifyRetries = 0;
            SttMs = sttMs > 0 ? sttMs : 0;
            ReflexMs = 0;
            CaptureMs = 0;
            ContextMs = 0;
            ApiTtftMs = -1;
            ApiTotalMs = 0;
            ToolMs = 0;
            ExecMs = 0;
            TurnMs = 0;
            E2eMs = 0;
            Finished = false;
        }

        internal void Finish()
        {
            if (Finished) return;
            totalWatch.Stop();
            TurnMs = totalWatch.ElapsedMilliseconds;
            E2eMs = SttMs + TurnMs;
            Finished = true;
        }

        internal string FormatCompactBadge()
        {
            if (!Finished)
                Finish();

            if (UsedReflex && !UsedApi)
            {
                string reflexPart = "⚡ " + TurnMs.ToString(CultureInfo.InvariantCulture) + "ms";
                if (SttMs > 0)
                    return "STT " + FormatSec(SttMs) + " · " + reflexPart;
                return reflexPart;
            }

            if (UsedApi)
            {
                var sb = new StringBuilder(48);
                if (SttMs > 0)
                    sb.Append("STT ").Append(FormatSec(SttMs)).Append(" · ");
                if (ApiTtftMs >= 0)
                    sb.Append("TTFT ").Append(FormatSec(ApiTtftMs)).Append(" · ");
                sb.Append(FormatSec(TurnMs));
                if (string.Equals(Route, "api_text", StringComparison.Ordinal))
                    sb.Append(" · text");
                else if (ScreenCacheHit && CaptureMs <= 5)
                    sb.Append(" · cache");
                return sb.ToString();
            }

            return TurnMs.ToString(CultureInfo.InvariantCulture) + "ms";
        }

        internal string ToJsonLine()
        {
            if (!Finished)
                Finish();

            var map = new Dictionary<string, object>
            {
                { "ts", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) },
                { "source", Source ?? "" },
                { "route", Route ?? "" },
                { "work_mode", string.IsNullOrEmpty(WorkMode) ? "flash" : WorkMode },
                { "model", ModelId ?? "" },
                { "steps", Steps },
                { "actions_n", ActionsCount },
                { "draws_n", DrawsCount },
                { "cache_hit", ScreenCacheHit },
                { "zoom", UsedZoom },
                { "self_verify_n", SelfVerifyRetries },
                { "stt_ms", SttMs },
                { "reflex_ms", ReflexMs },
                { "capture_ms", CaptureMs },
                { "context_ms", ContextMs },
                { "ttft_ms", ApiTtftMs },
                { "api_ms", ApiTotalMs },
                { "tool_ms", ToolMs },
                { "exec_ms", ExecMs },
                { "turn_ms", TurnMs },
                { "e2e_ms", E2eMs }
            };
            var serializer = new JavaScriptSerializer();
            return serializer.Serialize(map);
        }

        private static string FormatSec(long ms)
        {
            if (ms < 0) ms = 0;
            return (ms / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + "s";
        }
    }

    internal static class PerfLogger
    {
        private static readonly object FileGate = new object();
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
        private const long MaxLogBytes = 512 * 1024;

        internal static string DefaultLogPath()
        {
            string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(Path.Combine(root, "ScreenAssistant"), "perf.jsonl");
        }

        internal static void Record(LatencyTrace trace, string customPath = null)
        {
            if (trace == null) return;
            trace.Finish();

            string path = string.IsNullOrWhiteSpace(customPath) ? DefaultLogPath() : customPath;
            string line = trace.ToJsonLine() + Environment.NewLine;

            lock (FileGate)
            {
                try
                {
                    string dir = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                        Directory.CreateDirectory(dir);

                    if (File.Exists(path))
                    {
                        var info = new FileInfo(path);
                        if (info.Length >= MaxLogBytes)
                        {
                            string oldPath = path + ".old";
                            if (File.Exists(oldPath))
                                File.Delete(oldPath);
                            File.Move(path, oldPath);
                        }
                    }

                    File.AppendAllText(path, line, Utf8);
                }
                catch
                {
                    // Never crash assistant flow due to perf logging IO issues
                }
            }
        }
    }
}
