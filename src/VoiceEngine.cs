using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ScreenAssistant
{
    internal static class WavEncoder
    {
        internal static byte[] WrapPcm16Mono16k(byte[] pcm)
        {
            int dataLen = pcm != null ? pcm.Length : 0;
            byte[] wav = new byte[44 + dataLen];
            using (var ms = new MemoryStream(wav))
            using (var bw = new BinaryWriter(ms, Encoding.ASCII))
            {
                bw.Write(Encoding.ASCII.GetBytes("RIFF"));
                bw.Write(36 + dataLen);
                bw.Write(Encoding.ASCII.GetBytes("WAVE"));
                bw.Write(Encoding.ASCII.GetBytes("fmt "));
                bw.Write(16);          // Subchunk1Size
                bw.Write((short)1);    // PCM
                bw.Write((short)1);    // Mono
                bw.Write(16000);       // SampleRate
                bw.Write(32000);       // ByteRate (16000 * 1 * 2)
                bw.Write((short)2);    // BlockAlign
                bw.Write((short)16);   // BitsPerSample
                bw.Write(Encoding.ASCII.GetBytes("data"));
                bw.Write(dataLen);
                if (dataLen > 0)
                    bw.Write(pcm, 0, dataLen);
            }
            return wav;
        }

        internal static byte[] TrimTrailingSilencePcm16(byte[] pcm16, int trailingSilenceMs, int keepTailMs)
        {
            if (pcm16 == null || pcm16.Length == 0 || trailingSilenceMs <= keepTailMs)
                return pcm16;

            int trimMs = trailingSilenceMs - keepTailMs;
            int trimBytes = (trimMs * 32) & ~1;
            if (trimBytes <= 0)
                return pcm16;

            const int minKeepBytes = 10240; // 320 ms @ 16 kHz mono PCM16
            int newLen = pcm16.Length - trimBytes;
            if (newLen < minKeepBytes)
                newLen = Math.Min(pcm16.Length, minKeepBytes);
            newLen = newLen & ~1;
            if (newLen >= pcm16.Length)
                return pcm16;

            byte[] trimmed = new byte[newLen];
            Buffer.BlockCopy(pcm16, 0, trimmed, 0, newLen);
            return trimmed;
        }

        internal static byte[] NormalizeAndWrapPcm16Mono16k(byte[] pcm)
        {
            if (pcm == null || pcm.Length < 4)
                return WrapPcm16Mono16k(pcm);

            int sampleCount = pcm.Length / 2;
            float[] samples = new float[sampleCount];

            // 1. Decode & compute DC offset
            double sum = 0.0;
            for (int i = 0; i < sampleCount; i++)
            {
                short s = (short)(pcm[2 * i] | (pcm[2 * i + 1] << 8));
                float v = s;
                samples[i] = v;
                sum += v;
            }
            float mean = (float)(sum / sampleCount);

            // 2. Remove DC offset + 1st-order HPF (~85 Hz at 16 kHz, alpha = 0.967)
            const float alpha = 0.967f;
            float prevX = 0.0f;
            float prevY = 0.0f;
            for (int i = 0; i < sampleCount; i++)
            {
                float x = samples[i] - mean;
                float y = alpha * (prevY + x - prevX);
                prevX = x;
                prevY = y;
                samples[i] = y;
            }

            // 3. Active speech RMS over top 40% loudest 20 ms frames (320 samples)
            const int frameLen = 320;
            int frameCount = Math.Max(1, sampleCount / frameLen);
            float[] frameRms = new float[frameCount];
            for (int f = 0; f < frameCount; f++)
            {
                int start = f * frameLen;
                int end = Math.Min(sampleCount, start + frameLen);
                double fSum = 0.0;
                for (int i = start; i < end; i++)
                {
                    float n = samples[i] / 32768.0f;
                    fSum += n * n;
                }
                int len = Math.Max(1, end - start);
                frameRms[f] = (float)Math.Sqrt(fSum / len);
            }
            Array.Sort(frameRms);
            int topStart = (int)Math.Floor(frameCount * 0.6);
            if (topStart >= frameCount) topStart = frameCount - 1;
            double activeSum = 0.0;
            int activeCount = 0;
            for (int f = topStart; f < frameCount; f++)
            {
                activeSum += frameRms[f];
                activeCount++;
            }
            double speechRms = activeCount > 0 ? (activeSum / activeCount) : 0.0;

            // 4. RMS-AGC up to 9x targeting RMS 0.11 + soft tanh limiter written straight into final WAV buffer
            double gain = 1.0;
            if (speechRms > 0.0008 && speechRms < 0.11)
            {
                gain = 0.11 / speechRms;
                if (gain > 9.0) gain = 9.0;
            }

            int dataLen = sampleCount * 2;
            byte[] wav = new byte[44 + dataLen];
            WriteWavHeader(wav, dataLen);

            int outOff = 44;
            for (int i = 0; i < sampleCount; i++)
            {
                double scaled = samples[i] * gain;
                double limited = Math.Tanh(scaled / 29000.0) * 30500.0;
                int outVal = (int)Math.Round(limited);
                if (outVal > 32767) outVal = 32767;
                else if (outVal < -32768) outVal = -32768;
                wav[outOff++] = (byte)(outVal & 0xFF);
                wav[outOff++] = (byte)((outVal >> 8) & 0xFF);
            }
            return wav;
        }

        private static void WriteWavHeader(byte[] wav, int dataLen)
        {
            wav[0] = (byte)'R'; wav[1] = (byte)'I'; wav[2] = (byte)'F'; wav[3] = (byte)'F';
            WriteInt32Le(wav, 4, 36 + dataLen);
            wav[8] = (byte)'W'; wav[9] = (byte)'A'; wav[10] = (byte)'V'; wav[11] = (byte)'E';
            wav[12] = (byte)'f'; wav[13] = (byte)'m'; wav[14] = (byte)'t'; wav[15] = (byte)' ';
            WriteInt32Le(wav, 16, 16);
            wav[20] = 1; wav[21] = 0;      // PCM
            wav[22] = 1; wav[23] = 0;      // Mono
            WriteInt32Le(wav, 24, 16000);  // SampleRate
            WriteInt32Le(wav, 28, 32000);  // ByteRate
            wav[32] = 2; wav[33] = 0;      // BlockAlign
            wav[34] = 16; wav[35] = 0;     // BitsPerSample
            wav[36] = (byte)'d'; wav[37] = (byte)'a'; wav[38] = (byte)'t'; wav[39] = (byte)'a';
            WriteInt32Le(wav, 40, dataLen);
        }

        private static void WriteInt32Le(byte[] dst, int offset, int value)
        {
            dst[offset] = (byte)(value & 0xFF);
            dst[offset + 1] = (byte)((value >> 8) & 0xFF);
            dst[offset + 2] = (byte)((value >> 16) & 0xFF);
            dst[offset + 3] = (byte)((value >> 24) & 0xFF);
        }
    }

    internal static class CloudTranscriber
    {
        private static readonly Lazy<HttpClient> Client = new Lazy<HttpClient>(() =>
        {
            ApiClient.EnsureTlsSupport();
            var handler = new HttpClientHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                UseDefaultCredentials = false
            };
            return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(18) };
        });

        internal static async Task<string> TranscribeAsync(
            string baseUrl, string apiKey, byte[] wavBytes, string language, CancellationToken cancel)
        {
            if (string.IsNullOrWhiteSpace(apiKey) || wavBytes == null || wavBytes.Length < 44)
                return null;

            Uri endpoint;
            try
            {
                endpoint = ApiClient.BuildEndpoint(baseUrl, "/audio/transcriptions");
            }
            catch
            {
                return null;
            }

            if (endpoint.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                endpoint.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase))
                return null;

            try
            {
                using (var form = new MultipartFormDataContent())
                {
                    var fileContent = new ByteArrayContent(wavBytes);
                    fileContent.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
                    form.Add(fileContent, "file", "speech.wav");
                    form.Add(new StringContent("gpt-4o-transcribe"), "model");
                    // NOTE: Do NOT send "prompt" (unsupported on some OpenAI-compatible transcription gateways).
                    // Omit "language" when "auto" so mixed Russian + English transcribes naturally.
                    if (string.Equals(language, "ru", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(language, "en", StringComparison.OrdinalIgnoreCase))
                    {
                        form.Add(new StringContent(language.Trim().ToLowerInvariant()), "language");
                    }

                    using (var req = new HttpRequestMessage(HttpMethod.Post, endpoint))
                    {
                        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
                        req.Content = form;
                        using (HttpResponseMessage res = await Client.Value.SendAsync(req, cancel).ConfigureAwait(false))
                        {
                            if (!res.IsSuccessStatusCode)
                                return null;
                            string body = await res.Content.ReadAsStringAsync().ConfigureAwait(false);
                            return WhisperServerHost.CleanTranscript(WhisperServerHost.ExtractText(body));
                        }
                    }
                }
            }
            catch (OperationCanceledException) { throw; }
            catch
            {
                return null;
            }
        }
    }

    internal sealed class WhisperServerHost : IDisposable
    {
        private const string BilingualPrompt =
            "Dag, Даг, Flash, Work, Флеш, Ворк, Стой, Продолжай: открой, закрой, нажми, напиши, нарисуй, найди, загугли, Paint, Chrome, YouTube, Google, Telegram, Discord, Блокнот, Settings.";

        private readonly string whisperDir;
        private readonly string vulkanDir;
        private readonly string cpuExePath;
        private readonly string vulkanExePath;
        private readonly HttpClient http;
        private readonly object gate = new object();
        private Process proc;
        private IntPtr jobHandle = IntPtr.Zero;
        private int port;
        private string activeLang = "";
        private string activeModelPath = "";
        private string activeExePath = "";
        private bool vulkanFailed;
        private bool disposed;

        internal bool IsAvailable
        {
            get
            {
                return (File.Exists(vulkanExePath) || File.Exists(cpuExePath)) &&
                       !string.IsNullOrEmpty(ResolveModelPath("turbo"));
            }
        }

        internal bool IsReady
        {
            get { return proc != null && !proc.HasExited && port > 0; }
        }

        internal string ActiveModelName
        {
            get { return string.IsNullOrEmpty(activeModelPath) ? "" : Path.GetFileName(activeModelPath); }
        }

        internal bool UsingVulkan
        {
            get { return !string.IsNullOrEmpty(activeExePath) && activeExePath == vulkanExePath; }
        }

        internal WhisperServerHost(string appDir)
        {
            whisperDir = Path.Combine(appDir, "whisper");
            vulkanDir = Path.Combine(appDir, "whisper-vulkan");
            cpuExePath = Path.Combine(whisperDir, "whisper-server.exe");
            vulkanExePath = Path.Combine(vulkanDir, "whisper-server.exe");
            var handler = new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false };
            http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        }

        internal string ResolveModelPath(string preference)
        {
            if (!Directory.Exists(whisperDir))
                return null;

            string pref = (preference ?? "turbo").Trim().ToLowerInvariant();
            string[] candidates;
            if (pref == "base" || pref == "local_base")
            {
                candidates = new[] { "ggml-base-q5_1.bin", "ggml-small-q5_1.bin", "ggml-large-v3-turbo-q5_0.bin" };
            }
            else if (pref == "small" || pref == "local_small")
            {
                candidates = new[] { "ggml-small-q5_1.bin", "ggml-large-v3-turbo-q5_0.bin", "ggml-base-q5_1.bin" };
            }
            else
            {
                candidates = new[] { "ggml-large-v3-turbo-q5_0.bin", "ggml-small-q5_1.bin", "ggml-base-q5_1.bin" };
            }

            for (int i = 0; i < candidates.Length; i++)
            {
                string path = Path.Combine(whisperDir, candidates[i]);
                if (IsUsableModel(path)) return path;
            }

            string[] bins = Directory.GetFiles(whisperDir, "ggml-*.bin");
            for (int i = 0; i < bins.Length; i++)
            {
                string name = Path.GetFileName(bins[i]);
                if (name != null && name.IndexOf("silero", StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;
                if (IsUsableModel(bins[i]))
                    return bins[i];
            }
            return null;
        }

        internal string ResolveSileroVadPath()
        {
            if (!Directory.Exists(whisperDir))
                return null;
            string path = Path.Combine(whisperDir, "ggml-silero-v5.1.2.bin");
            try
            {
                if (File.Exists(path) && new FileInfo(path).Length > 500L * 1024L)
                    return path;
            }
            catch { }
            return null;
        }

        private string PickExePath()
        {
            if (!vulkanFailed && File.Exists(vulkanExePath))
                return vulkanExePath;
            if (File.Exists(cpuExePath))
                return cpuExePath;
            return null;
        }

        private static bool IsUsableModel(string path)
        {
            try
            {
                return File.Exists(path) && new FileInfo(path).Length > 20L * 1024L * 1024L;
            }
            catch { return false; }
        }

        internal async Task<bool> EnsureStartedAsync(string language, string modelPreference, CancellationToken cancel)
        {
            string exe = PickExePath();
            string modelPath = ResolveModelPath(modelPreference);
            if (string.IsNullOrEmpty(exe) || string.IsNullOrEmpty(modelPath))
                return false;

            string lang = NormalizeLang(language);
            bool ok = await TryStartExeAsync(exe, modelPath, lang, cancel).ConfigureAwait(false);
            if (!ok && exe == vulkanExePath)
            {
                // Fall back to CPU whisper-server.exe automatically if Vulkan driver fails,
                // picking a lighter model on low-core / low-RAM machines so CPU STT stays responsive.
                vulkanFailed = true;
                if (File.Exists(cpuExePath))
                {
                    string cpuPref = DeviceProfile.ResolveCpuFallbackModelPref(
                        modelPreference, Environment.ProcessorCount, DeviceProfile.Current.TotalRamMb);
                    string cpuModelPath = ResolveModelPath(cpuPref) ?? modelPath;
                    ok = await TryStartExeAsync(cpuExePath, cpuModelPath, lang, cancel).ConfigureAwait(false);
                }
            }
            return ok;
        }

        internal static string BuildServerArgs(string modelPath, int port, string lang, int threads)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "--model \"{0}\" --host 127.0.0.1 --port {1} --language {2} --threads {3} --beam-size 2 --best-of 2 --audio-ctx 768 --no-timestamps --suppress-nst --no-fallback --carry-initial-prompt --prompt \"{4}\"",
                modelPath, port, lang, threads, BilingualPrompt);
        }

        private async Task WarmupInferenceAsync(int targetPort)
        {
            try
            {
                byte[] silentWav = WavEncoder.WrapPcm16Mono16k(new byte[8000]); // 250 ms silent PCM16
                string url = "http://127.0.0.1:" + targetPort + "/inference";
                using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(6)))
                using (var form = new MultipartFormDataContent())
                {
                    var fileContent = new ByteArrayContent(silentWav);
                    fileContent.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
                    form.Add(fileContent, "file", "warmup.wav");
                    form.Add(new StringContent("json"), "response_format");
                    form.Add(new StringContent("0.0"), "temperature");
                    using (HttpResponseMessage res = await http.PostAsync(url, form, cts.Token).ConfigureAwait(false))
                    {
                        if (res != null)
                        {
                            await res.Content.ReadAsStringAsync().ConfigureAwait(false);
                        }
                    }
                }
            }
            catch { }
        }

        private async Task<bool> TryStartExeAsync(string exePath, string modelPath, string lang, CancellationToken cancel)
        {
            lock (gate)
            {
                if (IsReady &&
                    string.Equals(activeExePath, exePath, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(activeLang, lang, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(activeModelPath, modelPath, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
                if (disposed)
                    return false;

                StopProcessLocked();
                port = PickFreePort();
                activeLang = lang;
                activeModelPath = modelPath;
                activeExePath = exePath;
                bool usingVulkanExe = string.Equals(exePath, vulkanExePath, StringComparison.OrdinalIgnoreCase);
                int threads = DeviceProfile.ComputeOptimalWhisperThreads(Environment.ProcessorCount, usingVulkanExe);

                string args = BuildServerArgs(modelPath, port, lang, threads);

                var psi = new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = args,
                    WorkingDirectory = Path.GetDirectoryName(exePath),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };

                try
                {
                    proc = Process.Start(psi);
                }
                catch
                {
                    return false;
                }
                if (proc == null)
                    return false;
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();
                AttachToKillJob(proc);
            }

            string baseUrl = "http://127.0.0.1:" + port + "/";
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 15000)
            {
                cancel.ThrowIfCancellationRequested();
                if (proc == null || proc.HasExited)
                    return false;
                try
                {
                    using (var cts = CancellationTokenSource.CreateLinkedTokenSource(cancel))
                    {
                        cts.CancelAfter(TimeSpan.FromSeconds(2));
                        using (HttpResponseMessage res = await http.GetAsync(baseUrl, cts.Token).ConfigureAwait(false))
                        {
                            if ((int)res.StatusCode >= 200 && (int)res.StatusCode < 500)
                            {
                                Task warmupTask = WarmupInferenceAsync(port);
                                GC.KeepAlive(warmupTask);
                                return true;
                            }
                        }
                    }
                }
                catch { }
                await Task.Delay(120, cancel).ConfigureAwait(false);
            }
            return IsReady;
        }

        internal async Task<string> TranscribeWavAsync(
            byte[] wavBytes, string language, string modelPreference, CancellationToken cancel)
        {
            return await TranscribeWavAsync(wavBytes, language, modelPreference, null, cancel).ConfigureAwait(false);
        }

        internal async Task<string> TranscribeWavAsync(
            byte[] wavBytes, string language, string modelPreference, string dynamicContextPrompt, CancellationToken cancel)
        {
            if (!await EnsureStartedAsync(language, modelPreference, cancel).ConfigureAwait(false))
                return "";

            int currentPort;
            lock (gate) { currentPort = port; }
            if (currentPort <= 0) return "";

            string combinedPrompt = BilingualPrompt;
            if (!string.IsNullOrWhiteSpace(dynamicContextPrompt))
            {
                string extra = dynamicContextPrompt.Replace('\r', ' ').Replace('\n', ' ').Trim();
                if (extra.Length > 110) extra = extra.Substring(extra.Length - 110);
                combinedPrompt = BilingualPrompt + " " + extra;
                if (combinedPrompt.Length > 220)
                    combinedPrompt = combinedPrompt.Substring(0, 220);
            }

            string url = "http://127.0.0.1:" + currentPort + "/inference";
            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                cts.CancelAfter(TimeSpan.FromSeconds(25));
                using (var form = new MultipartFormDataContent())
                {
                    var fileContent = new ByteArrayContent(wavBytes);
                    fileContent.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
                    form.Add(fileContent, "file", "speech.wav");
                    form.Add(new StringContent("verbose_json"), "response_format");
                    form.Add(new StringContent("0.0"), "temperature");
                    form.Add(new StringContent(combinedPrompt, Encoding.UTF8), "prompt");

                    using (HttpResponseMessage res = await http.PostAsync(url, form, cts.Token).ConfigureAwait(false))
                    {
                        if (!res.IsSuccessStatusCode)
                            return "";
                        string body = await res.Content.ReadAsStringAsync().ConfigureAwait(false);
                        return CleanTranscript(ExtractTextFiltered(body, 0.65));
                    }
                }
            }
        }

        private static string NormalizeLang(string language)
        {
            string s = (language ?? "").Trim().ToLowerInvariant();
            if (s == "ru" || s == "en") return s;
            return "auto";
        }

        internal static string ExtractText(string json)
        {
            try
            {
                var serializer = new JavaScriptSerializer();
                var map = serializer.DeserializeObject(json) as Dictionary<string, object>;
                object textObj;
                if (map != null && map.TryGetValue("text", out textObj) && textObj is string)
                    return (string)textObj;
            }
            catch { }
            return "";
        }

        internal static string ExtractTextFiltered(string json, double maxNoSpeechProb)
        {
            try
            {
                var serializer = new JavaScriptSerializer();
                var map = serializer.DeserializeObject(json) as Dictionary<string, object>;
                if (map == null) return "";

                object segsObj;
                if (map.TryGetValue("segments", out segsObj) && segsObj is object[])
                {
                    var segs = (object[])segsObj;
                    var sb = new StringBuilder(128);
                    for (int i = 0; i < segs.Length; i++)
                    {
                        var seg = segs[i] as Dictionary<string, object>;
                        if (seg == null) continue;
                        double noSpeech = ReadJsonDouble(seg, "no_speech_prob", 0.0);
                        double avgLogProb = ReadJsonDouble(seg, "avg_logprob", 0.0);
                        if (noSpeech > maxNoSpeechProb || (noSpeech > 0.45 && avgLogProb < -1.15))
                            continue;
                        object tObj;
                        if (seg.TryGetValue("text", out tObj) && tObj is string)
                        {
                            string part = ((string)tObj).Trim();
                            if (part.Length > 0)
                            {
                                if (sb.Length > 0) sb.Append(' ');
                                sb.Append(part);
                            }
                        }
                    }
                    return sb.ToString().Trim();
                }

                object textObj;
                if (map.TryGetValue("text", out textObj) && textObj is string)
                    return (string)textObj;
            }
            catch { }
            return "";
        }

        private static double ReadJsonDouble(Dictionary<string, object> map, string key, double fallback)
        {
            object val;
            if (!map.TryGetValue(key, out val) || val == null) return fallback;
            try { return Convert.ToDouble(val, CultureInfo.InvariantCulture); }
            catch { return fallback; }
        }

        private static readonly System.Text.RegularExpressions.Regex BracketNoiseRegex =
            new System.Text.RegularExpressions.Regex(@"\[[^\]]*\]|\([^\)]*\)|\*[^\*]*\*",
                System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

        private static readonly System.Text.RegularExpressions.Regex MultiSpaceRegex =
            new System.Text.RegularExpressions.Regex(@"\s{2,}",
                System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

        internal static string CleanTranscript(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            string s = BracketNoiseRegex.Replace(raw, " ").Trim();
            s = MultiSpaceRegex.Replace(s, " ").Trim();
            if (s.Length == 0) return "";

            // Must contain at least one Cyrillic or Latin letter (filters CJK/Arabic/punctuation noise)
            bool hasRuOrEn = false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if ((c >= 'А' && c <= 'я') || c == 'Ё' || c == 'ё' || (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z'))
                {
                    hasRuOrEn = true;
                    break;
                }
            }
            if (!hasRuOrEn) return "";

            string lower = s.ToLowerInvariant().TrimEnd('.', '!', '?', ',', '…', ';', ':').Trim();
            if (lower.Length <= 1 ||
                lower == "ага" || lower == "угу" || lower == "хм" || lower == "мм" || lower == "эм" ||
                lower == "эй" || lower == "ой" || lower == "ну" || lower == "вот" || lower == "так" ||
                lower == "субтитры" || lower == "редактор субтитров" ||
                lower.StartsWith("субтитры ") || lower.StartsWith("редактор субтитров") ||
                lower == "продолжение следует" || lower == "благодарю за внимание" ||
                lower == "спасибо за просмотр" || lower == "спасибо" || lower == "пока" ||
                lower == "you" || lower == "thank you" || lower == "thanks" || lower == "thanks for watching" ||
                lower == "bye" || lower == "hmm" || lower == "uh" || lower == "um")
                return "";
            return s;
        }

        internal static bool IsFillerOnly(string text)
        {
            string lower = (text ?? "").Trim().ToLowerInvariant().TrimEnd('.', '!', '?', ',', '…');
            return lower.Length <= 1 ||
                   lower == "да" || lower == "ок" || lower == "окей" || lower == "ага" || lower == "угу" ||
                   lower == "хм" || lower == "ну" || lower == "ладно" || lower == "понял" ||
                   lower == "yes" || lower == "ok" || lower == "okay" || lower == "yeah";
        }

        private static int PickFreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int p = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return p;
        }

        private void AttachToKillJob(Process child)
        {
            try
            {
                if (jobHandle == IntPtr.Zero)
                {
                    jobHandle = CreateJobObject(IntPtr.Zero, null);
                    var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
                    info.BasicLimitInformation.LimitFlags = 0x2000; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                    int len = Marshal.SizeOf(typeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION));
                    IntPtr ptr = Marshal.AllocHGlobal(len);
                    try
                    {
                        Marshal.StructureToPtr(info, ptr, false);
                        SetInformationJobObject(jobHandle, 9, ptr, (uint)len);
                    }
                    finally { Marshal.FreeHGlobal(ptr); }
                }
                if (jobHandle != IntPtr.Zero)
                    AssignProcessToJobObject(jobHandle, child.Handle);
            }
            catch { }
        }

        private void StopProcessLocked()
        {
            if (proc != null)
            {
                try { if (!proc.HasExited) proc.Kill(); } catch { }
                try { proc.Dispose(); } catch { }
                proc = null;
            }
            port = 0;
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (disposed) return;
                disposed = true;
                StopProcessLocked();
                if (jobHandle != IntPtr.Zero)
                {
                    try { CloseHandle(jobHandle); } catch { }
                    jobHandle = IntPtr.Zero;
                }
            }
            http.Dispose();
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
        {
            internal long PerProcessUserTimeLimit, PerJobUserTimeLimit;
            internal uint LimitFlags;
            internal UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
            internal uint ActiveProcessLimit;
            internal UIntPtr Affinity;
            internal uint PriorityClass, SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IO_COUNTERS
        {
            internal ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
            internal ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            internal JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
            internal IO_COUNTERS IoInfo;
            internal UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateJobObject(IntPtr attr, string name);
        [DllImport("kernel32.dll")] private static extern bool SetInformationJobObject(IntPtr job, int infoClass, IntPtr info, uint len);
        [DllImport("kernel32.dll")] private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr proc);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    }

    internal sealed class MicDeviceInfo
    {
        internal readonly int Index;
        internal readonly string Name;

        internal MicDeviceInfo(int index, string name)
        {
            Index = index;
            Name = name;
        }

        public override string ToString()
        {
            return Name;
        }
    }

    internal sealed class MicrophoneVad : IDisposable
    {
        private const int SampleRate = 16000;
        private const int ChunkMs = 100;
        private const int ChunkBytes = (SampleRate * 2 * ChunkMs) / 1000; // 3200 bytes
        private const int BufferCount = 8;
        private const int WIM_DATA = 0x3C0;

        private readonly object gate = new object();
        private readonly WaveInProc callbackDelegate;
        private readonly ConcurrentQueue<byte[]> chunkQueue = new ConcurrentQueue<byte[]>();
        private readonly AutoResetEvent chunkSignal = new AutoResetEvent(false);
        private Thread consumerThread;

        private IntPtr waveIn = IntPtr.Zero;
        private GCHandle[] dataPins;
        private GCHandle[] headerPins;
        private byte[][] buffers;
        private WAVEHDR[] headers;
        private volatile bool active;

        private readonly Queue<byte[]> preRoll = new Queue<byte[]>();
        private readonly MemoryStream utterance = new MemoryStream();
        private bool inSpeech;
        private int speechMs;
        private int silenceMs;
        private double noiseFloor = 0.002;
        private double hpfPrevX;
        private double hpfPrevY;
        private double bpHpPrevX;
        private double bpHpPrevY;
        private double bpLpPrevY;
        private int flatNoiseChunks;
        private volatile bool pttMode;
        private volatile bool muted;
        private bool pttHeld;

        internal int DeviceIndex = -1;
        internal double VadThreshold = 0.004;
        internal bool PushToTalkMode { get { return pttMode; } set { pttMode = value; } }
        internal bool Muted { get { return muted; } set { SetMuted(value); } }
        internal event Action<double> LevelChanged;
        internal event Action<bool> SpeechStateChanged;
        internal event Action<byte[]> UtteranceCaptured;

        private void SetMuted(bool value)
        {
            muted = value;
            if (value)
            {
                lock (gate)
                {
                    inSpeech = false;
                    pttHeld = false;
                    speechMs = 0;
                    silenceMs = 0;
                    flatNoiseChunks = 0;
                    utterance.SetLength(0);
                    preRoll.Clear();
                }
                Action<double> lvl = LevelChanged;
                if (lvl != null) lvl(0.0);
                Action<bool> st = SpeechStateChanged;
                if (st != null) st(false);
            }
        }

        internal bool IsListening { get { return active; } }
        internal bool IsCurrentlySpeaking { get { lock (gate) { return inSpeech; } } }

        internal static List<MicDeviceInfo> ListDevices()
        {
            var list = new List<MicDeviceInfo>();
            try
            {
                uint count = waveInGetNumDevs();
                for (uint i = 0; i < count; i++)
                {
                    WAVEINCAPS caps;
                    int size = Marshal.SizeOf(typeof(WAVEINCAPS));
                    if (waveInGetDevCaps(new IntPtr((int)i), out caps, (uint)size) == 0)
                    {
                        string name = string.IsNullOrWhiteSpace(caps.szPname) ? ("Mic " + i) : caps.szPname.Trim();
                        list.Add(new MicDeviceInfo((int)i, name));
                    }
                }
            }
            catch { }
            return list;
        }

        internal MicrophoneVad()
        {
            callbackDelegate = OnWaveInCallback;
        }

        internal bool StartContinuous()
        {
            lock (gate)
            {
                StopLocked();
                var fmt = new WAVEFORMATEX
                {
                    wFormatTag = 1,
                    nChannels = 1,
                    nSamplesPerSec = SampleRate,
                    nAvgBytesPerSec = SampleRate * 2,
                    nBlockAlign = 2,
                    wBitsPerSample = 16,
                    cbSize = 0
                };

                IntPtr handle;
                int devId = DeviceIndex >= 0 ? DeviceIndex : -1;
                int rc = waveInOpen(out handle, devId, ref fmt, callbackDelegate, IntPtr.Zero, 0x00030000);
                if (rc != 0 && devId != -1)
                    rc = waveInOpen(out handle, -1, ref fmt, callbackDelegate, IntPtr.Zero, 0x00030000);
                if (rc != 0)
                    return false;

                waveIn = handle;
                active = true;
                preRoll.Clear();
                utterance.SetLength(0);
                inSpeech = false;
                speechMs = 0;
                silenceMs = 0;
                noiseFloor = 0.002;
                hpfPrevX = 0.0;
                hpfPrevY = 0.0;
                bpHpPrevX = 0.0;
                bpHpPrevY = 0.0;
                bpLpPrevY = 0.0;
                flatNoiseChunks = 0;
                pttHeld = false;

                // Drain stale queued chunks
                byte[] stale;
                while (chunkQueue.TryDequeue(out stale)) { }

                // Single dedicated FIFO consumer thread (guarantees strict chunk order!)
                consumerThread = new Thread(ConsumerLoop)
                {
                    IsBackground = true,
                    Name = "MicVadFifoConsumer"
                };
                consumerThread.Start();

                buffers = new byte[BufferCount][];
                headers = new WAVEHDR[BufferCount];
                dataPins = new GCHandle[BufferCount];
                headerPins = new GCHandle[BufferCount];

                for (int i = 0; i < BufferCount; i++)
                {
                    buffers[i] = new byte[ChunkBytes];
                    dataPins[i] = GCHandle.Alloc(buffers[i], GCHandleType.Pinned);
                    headers[i] = new WAVEHDR
                    {
                        lpData = dataPins[i].AddrOfPinnedObject(),
                        dwBufferLength = (uint)ChunkBytes,
                        dwUser = new IntPtr(i)
                    };
                    headerPins[i] = GCHandle.Alloc(headers[i], GCHandleType.Pinned);
                    waveInPrepareHeader(waveIn, headerPins[i].AddrOfPinnedObject(), Marshal.SizeOf(typeof(WAVEHDR)));
                    waveInAddBuffer(waveIn, headerPins[i].AddrOfPinnedObject(), Marshal.SizeOf(typeof(WAVEHDR)));
                }

                if (waveInStart(waveIn) != 0)
                {
                    StopLocked();
                    return false;
                }
                return true;
            }
        }

        internal void Stop()
        {
            lock (gate)
            {
                StopLocked();
            }
        }

        private void StopLocked()
        {
            active = false;
            chunkSignal.Set();

            inSpeech = false;
            pttHeld = false;
            flatNoiseChunks = 0;
            utterance.SetLength(0);
            preRoll.Clear();

            if (waveIn != IntPtr.Zero)
            {
                IntPtr h = waveIn;
                waveIn = IntPtr.Zero;
                try { waveInStop(h); } catch { }
                try { waveInReset(h); } catch { }
                if (headerPins != null)
                {
                    for (int i = 0; i < headerPins.Length; i++)
                    {
                        if (headerPins[i].IsAllocated)
                        {
                            try { waveInUnprepareHeader(h, headerPins[i].AddrOfPinnedObject(), Marshal.SizeOf(typeof(WAVEHDR))); } catch { }
                            headerPins[i].Free();
                        }
                        if (dataPins != null && dataPins[i].IsAllocated)
                            dataPins[i].Free();
                    }
                }
                try { waveInClose(h); } catch { }
            }
            headerPins = null;
            dataPins = null;
            buffers = null;
            headers = null;
            consumerThread = null;
        }

        private void OnWaveInCallback(IntPtr hwi, int uMsg, IntPtr dwInstance, IntPtr dwParam1, IntPtr dwParam2)
        {
            if (uMsg != WIM_DATA || !active) return;

            byte[] chunk = null;
            lock (gate)
            {
                if (!active || waveIn == IntPtr.Zero || buffers == null) return;
                WAVEHDR hdr = (WAVEHDR)Marshal.PtrToStructure(dwParam1, typeof(WAVEHDR));
                int bufIndex = hdr.dwUser.ToInt32();
                int recorded = (int)hdr.dwBytesRecorded;
                if (recorded > 0 && bufIndex >= 0 && bufIndex < buffers.Length)
                {
                    chunk = new byte[recorded];
                    Buffer.BlockCopy(buffers[bufIndex], 0, chunk, 0, recorded);
                }
                if (active && waveIn != IntPtr.Zero)
                {
                    waveInAddBuffer(waveIn, dwParam1, Marshal.SizeOf(typeof(WAVEHDR)));
                }
            }

            if (chunk != null)
            {
                chunkQueue.Enqueue(chunk);
                chunkSignal.Set();
            }
        }

        private void ConsumerLoop()
        {
            while (active)
            {
                byte[] chunk;
                while (active && chunkQueue.TryDequeue(out chunk))
                {
                    ProcessChunk(chunk);
                }
                if (active)
                    chunkSignal.WaitOne(120);
            }
        }

        internal void SetPttPressed(bool pressed)
        {
            byte[] readyUtterance = null;
            int endedSilenceMs = 0;
            bool? speechToggle = null;

            lock (gate)
            {
                if (!active || !pttMode) return;
                if (pressed && !pttHeld)
                {
                    pttHeld = true;
                    inSpeech = true;
                    speechMs = 0;
                    silenceMs = 0;
                    flatNoiseChunks = 0;
                    utterance.SetLength(0);
                    while (preRoll.Count > 4) preRoll.Dequeue();
                    while (preRoll.Count > 0)
                    {
                        byte[] p = preRoll.Dequeue();
                        utterance.Write(p, 0, p.Length);
                    }
                    speechToggle = true;
                }
                else if (!pressed && pttHeld)
                {
                    pttHeld = false;
                    inSpeech = false;
                    speechToggle = false;
                    if (utterance.Length >= SampleRate * 2 / 5)
                        readyUtterance = utterance.ToArray();
                    utterance.SetLength(0);
                    speechMs = 0;
                    silenceMs = 0;
                }
            }

            if (speechToggle.HasValue)
            {
                Action<bool> st = SpeechStateChanged;
                if (st != null) st(speechToggle.Value);
            }
            if (readyUtterance != null)
            {
                readyUtterance = WavEncoder.TrimTrailingSilencePcm16(readyUtterance, endedSilenceMs, 150);
                byte[] wav = WavEncoder.NormalizeAndWrapPcm16Mono16k(readyUtterance);
                Action<byte[]> handler = UtteranceCaptured;
                if (handler != null) handler(wav);
            }
        }

        private void ProcessChunk(byte[] chunk)
        {
            if (muted)
            {
                Action<double> zeroLvl = LevelChanged;
                if (zeroLvl != null) zeroLvl(0.0);
                return;
            }

            double broadbandRms, voiceRms, voiceBandRatio, zcr;
            AnalyzeChunkSpectrum(
                chunk,
                ref hpfPrevX, ref hpfPrevY,
                ref bpHpPrevX, ref bpHpPrevY, ref bpLpPrevY,
                out broadbandRms, out voiceRms, out voiceBandRatio, out zcr);

            Action<double> lvl = LevelChanged;
            if (lvl != null) lvl(voiceRms);

            byte[] readyUtterance = null;
            int endedSilenceMs = 0;
            bool? speechToggle = null;

            lock (gate)
            {
                if (!active) return;

                if (pttMode)
                {
                    if (pttHeld)
                    {
                        if (utterance.Length < SampleRate * 2 * 15)
                        {
                            utterance.Write(chunk, 0, chunk.Length);
                            speechMs += ChunkMs;
                        }
                    }
                    else
                    {
                        preRoll.Enqueue(chunk);
                        while (preRoll.Count > 4) preRoll.Dequeue();
                    }
                    return;
                }

                double onsetThreshold = Math.Max(VadThreshold, noiseFloor * 2.2);
                double holdThreshold = Math.Max(VadThreshold * 0.55, noiseFloor * 1.45);

                if (!inSpeech)
                {
                    // Adaptive rolling noise floor when silent (speech-band prevents hum/hiss inflation)
                    if (voiceRms < onsetThreshold)
                    {
                        noiseFloor = noiseFloor * 0.90 + voiceRms * 0.10;
                        if (noiseFloor < 0.001) noiseFloor = 0.001;
                        else if (noiseFloor > 0.025) noiseFloor = 0.025;
                    }

                    preRoll.Enqueue(chunk);
                    while (preRoll.Count > 7) preRoll.Dequeue(); // 700ms pre-roll preserves word starts

                    // Spectral speech-band gate (280-3400 Hz) filters hiss/hum without crest-factor consonant dropping!
                    if (IsVoicedSpeechChunk(voiceRms, onsetThreshold, voiceBandRatio, zcr))
                    {
                        inSpeech = true;
                        speechMs = ChunkMs;
                        silenceMs = 0;
                        flatNoiseChunks = 0;
                        utterance.SetLength(0);
                        while (preRoll.Count > 0)
                        {
                            byte[] p = preRoll.Dequeue();
                            utterance.Write(p, 0, p.Length);
                        }
                        speechToggle = true;
                    }
                }
                else
                {
                    utterance.Write(chunk, 0, chunk.Length);
                    if (voiceRms >= holdThreshold && voiceBandRatio >= 0.30)
                    {
                        silenceMs = 0;
                        speechMs += ChunkMs;
                    }
                    else
                    {
                        silenceMs += ChunkMs;
                    }

                    // Steady fan/AC anti-stick protection
                    if (speechMs >= 3000 && voiceRms < onsetThreshold * 1.25)
                    {
                        flatNoiseChunks++;
                        noiseFloor = Math.Min(0.025, noiseFloor * 1.03);
                    }
                    else
                    {
                        flatNoiseChunks = 0;
                    }

                    // Adaptive Skydive-like turn-end pause (snappy on short commands, patient on dictation)
                    int requiredSilenceMs = ComputeRequiredSilenceMs(speechMs);

                    bool maxLen = utterance.Length >= SampleRate * 2 * 15;
                    if (silenceMs >= requiredSilenceMs || maxLen || flatNoiseChunks >= 25)
                    {
                        inSpeech = false;
                        speechToggle = false;
                        // 200ms min voiced speech naturally filters isolated clicks without hurting real words
                        if (speechMs >= 200)
                        {
                            endedSilenceMs = silenceMs;
                            readyUtterance = utterance.ToArray();
                        }
                        utterance.SetLength(0);
                        speechMs = 0;
                        silenceMs = 0;
                        flatNoiseChunks = 0;
                    }
                }
            }

            if (speechToggle.HasValue)
            {
                Action<bool> st = SpeechStateChanged;
                if (st != null) st(speechToggle.Value);
            }
            if (readyUtterance != null)
            {
                readyUtterance = WavEncoder.TrimTrailingSilencePcm16(readyUtterance, endedSilenceMs, 150);
                byte[] wav = WavEncoder.NormalizeAndWrapPcm16Mono16k(readyUtterance);
                Action<byte[]> handler = UtteranceCaptured;
                if (handler != null) handler(wav);
            }
        }

        internal static int ComputeRequiredSilenceMs(int speechMs)
        {
            if (speechMs <= 500) return 450;
            if (speechMs < 2000) return 650;
            return 950;
        }

        internal static bool IsVoicedSpeechChunk(double voiceRms, double onsetThreshold, double voiceBandRatio, double zcr)
        {
            return voiceRms >= onsetThreshold && voiceBandRatio >= 0.36 && zcr <= 0.42;
        }

        internal static void AnalyzeChunkSpectrum(
            byte[] pcm16,
            ref double hpfX, ref double hpfY,
            ref double bpHpX, ref double bpHpY, ref double bpLpY,
            out double broadbandRms,
            out double voiceRms,
            out double voiceBandRatio,
            out double zcr)
        {
            int samples = pcm16 != null ? (pcm16.Length / 2) : 0;
            broadbandRms = 0.0;
            voiceRms = 0.0;
            voiceBandRatio = 0.0;
            zcr = 0.0;
            if (samples == 0) return;

            const double alpha85 = 0.967;   // ~85 Hz HPF @ 16 kHz
            const double alpha280 = 0.901;  // ~280 Hz HPF @ 16 kHz
            const double alpha3400 = 0.572; // ~3400 Hz LPF @ 16 kHz

            double broadSum = 0.0;
            double voiceSum = 0.0;
            int crossings = 0;
            double prevBroad = hpfY;

            double px = hpfX, py = hpfY;
            double bpx = bpHpX, bpy = bpHpY, lpy = bpLpY;

            for (int i = 0; i < pcm16.Length - 1; i += 2)
            {
                short s = (short)(pcm16[i] | (pcm16[i + 1] << 8));
                double x = s / 32768.0;

                // 85 Hz HPF broadband signal
                double yBroad = alpha85 * (py + x - px);
                px = x;
                py = yBroad;
                broadSum += yBroad * yBroad;
                if ((yBroad >= 0.0 && prevBroad < 0.0) || (yBroad < 0.0 && prevBroad >= 0.0))
                    crossings++;
                prevBroad = yBroad;

                // 280-3400 Hz speech bandpass (for VAD energy gate only)
                double yHp280 = alpha280 * (bpy + x - bpx);
                bpx = x;
                bpy = yHp280;
                double yVoice = lpy + alpha3400 * (yHp280 - lpy);
                lpy = yVoice;
                voiceSum += yVoice * yVoice;
            }

            hpfX = px; hpfY = py;
            bpHpX = bpx; bpHpY = bpy; bpLpY = lpy;

            broadbandRms = Math.Sqrt(broadSum / samples);
            voiceRms = Math.Sqrt(voiceSum / samples);
            voiceBandRatio = broadbandRms > 1e-6 ? (voiceRms / broadbandRms) : 0.0;
            zcr = (double)crossings / samples;
        }

        public void Dispose()
        {
            Stop();
            chunkSignal.Dispose();
        }

        private delegate void WaveInProc(IntPtr hwi, int uMsg, IntPtr dwInstance, IntPtr dwParam1, IntPtr dwParam2);

        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEFORMATEX
        {
            internal ushort wFormatTag, nChannels;
            internal uint nSamplesPerSec, nAvgBytesPerSec;
            internal ushort nBlockAlign, wBitsPerSample, cbSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEHDR
        {
            internal IntPtr lpData;
            internal uint dwBufferLength, dwBytesRecorded;
            internal IntPtr dwUser;
            internal uint dwFlags, dwLoops;
            internal IntPtr lpNext, reserved;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WAVEINCAPS
        {
            internal ushort wMid, wPid;
            internal uint vDriverVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            internal string szPname;
            internal uint dwFormats;
            internal ushort wChannels, wReserved1;
        }

        [DllImport("winmm.dll")] private static extern uint waveInGetNumDevs();
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)] private static extern uint waveInGetDevCaps(IntPtr deviceId, out WAVEINCAPS caps, uint size);
        [DllImport("winmm.dll")] private static extern int waveInOpen(out IntPtr hwi, int deviceId, ref WAVEFORMATEX fmt, WaveInProc cb, IntPtr inst, uint flags);
        [DllImport("winmm.dll")] private static extern int waveInPrepareHeader(IntPtr hwi, IntPtr hdr, int size);
        [DllImport("winmm.dll")] private static extern int waveInUnprepareHeader(IntPtr hwi, IntPtr hdr, int size);
        [DllImport("winmm.dll")] private static extern int waveInAddBuffer(IntPtr hwi, IntPtr hdr, int size);
        [DllImport("winmm.dll")] private static extern int waveInStart(IntPtr hwi);
        [DllImport("winmm.dll")] private static extern int waveInStop(IntPtr hwi);
        [DllImport("winmm.dll")] private static extern int waveInReset(IntPtr hwi);
        [DllImport("winmm.dll")] private static extern int waveInClose(IntPtr hwi);
    }
}
