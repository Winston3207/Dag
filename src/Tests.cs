using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Http;

namespace ScreenAssistant
{
    internal static class OfflineTests
    {
        private static int passed;

        internal static int Run()
        {
            try
            {
                TestGeometry();
                TestScreenDiff();
                TestReplyParserMultiTags();
                TestStreamingDraws();
                TestWebHtmlParsers();
                TestEndpointsAndModels();
                TestSafetyAndApps();
                TestDpapiConfigRoundTrip();
                TestConfigMigrationV1ToV2();
                TestConfigMigrationV2ToV3();
                TestConfigMigrationV3ToV4();
                TestSkillLearnerRoundTrip();
                TestFastReflexRouter();
                TestWavAndTranscriptCleaning();
                TestPuzzleStitchingHeuristics();
                TestMemoryStoreRamAndDisk();
                TestRulerOverlaySmoke();
                TestLatencyTraceAndPerfLogger();
                TestPromptCachingStructure();
                TestScreenBufferSmartCacheLogic();
                TestPrimaryGeometryNoCopy();
                TestExpandedLocalReflexes();
                TestTextOnlyFastPath();
                TestWindowActionsParseAndSafety();
                TestSmartModelRoutingAndConfig();
                TestPreSearchExtractionAndVisualCue();
                TestBrandV5AndAssetsPresent();
                TestSpeechBandVadAndNoiseRejection();
                TestWhisperVerboseJsonNoSpeechFilter();
                TestWakeWordAndVoiceModeConfig();
                TestUiTreeInspectorHelpers();
                TestStreamingActionExtraction();
                TestPromptIncludesUiElementsAndStaticRule();
                TestStopAndTaskSwitchHeuristics();
                TestAdaptiveVoiceSilenceAndCursorPointer();
                TestOmniBatchParserAndResumeCommand();
                TestStage2LocalToolsAndUiaActions();
                TestStage3FlashWorkModesAndZeroDeadAir();
                TestVoiceSpeedUpgrade();
                TestStage3BZoomAndSelfVerify();
                TestStage4LiquidGlassAndMicMute();
                TestPerformanceOptimizations();
                TestAutonomousProcessController();
                TestStage2WindowsAndSmartPaste();
                TestStage3CreatorLocalTools();
                TestStage4ToolLoopFixesAndV06();
                TestStage5GamesTimersAndUniversalApps();
                Console.WriteLine("ALL_TESTS_PASSED: {0} checks", passed);
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("TEST_FAILED: " + ex.Message);
                return 1;
            }
        }

        private static void TestGeometry()
        {
            CaptureGeometry g = CaptureGeometry.ForScreen(new Rectangle(0, 0, 2560, 1440), 1440, 96, 96);
            Eq(1440, g.ImagePixels.Width, "scaled width");
            Eq(810, g.ImagePixels.Height, "scaled height");
            Point center = g.ImageToPhysicalScreen(720, 405);
            Assert(Math.Abs(center.X - 1280) <= 2 && Math.Abs(center.Y - 720) <= 2, "center maps cleanly");

            Point normCenter = g.NormalizedToPhysicalScreen(500, 500);
            Assert(Math.Abs(normCenter.X - 1280) <= 2 && Math.Abs(normCenter.Y - 720) <= 2, "normalized 500,500 maps to center");
            Point normTopLeft = g.NormalizedToPhysicalScreen(-50, -10);
            Eq(0, normTopLeft.X, "norm X clamps low");
            Eq(0, normTopLeft.Y, "norm Y clamps low");
            Point normBotRight = g.NormalizedToPhysicalScreen(1500, 1200);
            Eq(2559, normBotRight.X, "norm X clamps high");
            Eq(1439, normBotRight.Y, "norm Y clamps high");
        }

        private static void TestScreenDiff()
        {
            byte[] a = new byte[144];
            byte[] b = new byte[144];
            Eq(0.0, ScreenStreamBuffer.ComputeDiffRatio(a, b, 14), "identical thumbs 0 diff");
            for (int i = 0; i < 18; i++) b[i] = 40;
            double ratio = ScreenStreamBuffer.ComputeDiffRatio(a, b, 14);
            Assert(ratio >= 0.12 && ratio <= 0.13, "18/144 diff ratio");
        }

        private static void TestReplyParserMultiTags()
        {
            CaptureGeometry g = CaptureGeometry.ForScreen(new Rectangle(0, 0, 1920, 1080), 1440, 96, 96);

            string sample =
                "Ищу информацию и отмечаю кнопку.\n" +
                "<draw>{\"kind\":\"arrow\",\"x1\":100,\"y1\":120,\"x2\":400,\"y2\":300,\"color\":\"yellow\",\"label\":\"Сюда\"}</draw>\n" +
                "<draw>{\"kind\":\"text\",\"x\":420,\"y\":280,\"text\":\"Готово\"}</draw>\n" +
                "<tool>{\"type\":\"web_search\",\"query\":\"курс биткоина\"}</tool>\n" +
                "<batch>[{\"type\":\"click\",\"x\":400,\"y\":300,\"label\":\"Поиск\"},{\"type\":\"type_text\",\"text\":\"Привет\"},{\"type\":\"key\",\"key\":\"ENTER\"}]</batch>";

            ParsedReply reply = ReplyParser.ParseFullReply(sample, g);
            Eq("Ищу информацию и отмечаю кнопку.", reply.DisplayText, "visible prefix clean");
            Eq(2, reply.Draws.Count, "two draws parsed");
            Eq("arrow", reply.Draws[0].Kind, "arrow kind");
            Eq("text", reply.Draws[1].Kind, "text kind");
            Eq("Готово", reply.Draws[1].Text, "text content");
            Eq(1, reply.Tools.Count, "one tool parsed");
            Eq("web_search", reply.Tools[0].Type, "web_search tool");
            Eq("курс биткоина", reply.Tools[0].Query, "web_search query");
            Eq(3, reply.Actions.Count, "three batch actions parsed");
            Eq(ActionType.Click, reply.Actions[0].Type, "batch[0] click");
            Eq(ActionType.TypeText, reply.Actions[1].Type, "batch[1] type_text");
            Eq(ActionType.Key, reply.Actions[2].Type, "batch[2] key");

            ParsedReply ignored = ReplyParser.ParseFullReply("<action>{\"type\":\"ignore\"}</action>", g);
            Eq(true, ignored.IsIgnored, "ignore action parsed");
            Eq(0, ignored.Actions.Count, "ignore has no actions");
            Eq(false, reply.WantsContinue, "batch defaults to single-turn");

            ParsedReply cont = ReplyParser.ParseFullReply(
                "<batch>[{\"type\":\"click\",\"x\":10,\"y\":10}]</batch><action>{\"type\":\"continue\"}</action>", g);
            Eq(true, cont.WantsContinue, "explicit continue parsed");
            Eq(1, cont.Actions.Count, "continue keeps batch action");

            ParsedReply waitMore = ReplyParser.ParseFullReply("<action>{\"type\":\"wait_more\"}</action>", g);
            Eq(true, waitMore.WantsMoreInput, "wait_more parsed");
            Eq(false, waitMore.IsDone, "wait_more is not done");

            ParsedReply stroke = ReplyParser.ParseFullReply(
                "<batch>[{\"type\":\"stroke\",\"points\":[[100,200],[200,200],[200,300]]}]</batch>", g);
            Eq(1, stroke.Actions.Count, "stroke action parsed");
            Eq(ActionType.Stroke, stroke.Actions[0].Type, "stroke type");
            Eq(3, stroke.Actions[0].Points.Count, "stroke 3 points");
            Eq(100, stroke.Actions[0].X, "stroke start X");
            Eq(200, stroke.Actions[0].Y, "stroke start Y");

            var manyParts = new System.Text.StringBuilder("<batch>[");
            for (int i = 0; i < 20; i++)
            {
                if (i > 0) manyParts.Append(',');
                manyParts.Append("{\"type\":\"stroke\",\"points\":[[100,100],[200,200]]}");
            }
            manyParts.Append("]</batch>");
            ParsedReply bigBatch = ReplyParser.ParseFullReply(manyParts.ToString(), g);
            Eq(20, bigBatch.Actions.Count, "batch supports up to 24 strokes");

            ParsedReply memTools = ReplyParser.ParseFullReply(
                "<tool>{\"type\":\"memory_expand\",\"id\":\"ep_003\"}</tool>" +
                "<tool>{\"type\":\"memory_search\",\"query\":\"bitcoin\"}</tool>", g);
            Eq(2, memTools.Tools.Count, "two memory tools parsed");
            Eq("memory_expand", memTools.Tools[0].Type, "memory_expand type");
            Eq("ep_003", memTools.Tools[0].Id, "memory_expand id");
            Eq("memory_search", memTools.Tools[1].Type, "memory_search type");
            Eq("bitcoin", memTools.Tools[1].Query, "memory_search query");
        }

        private static void TestStreamingDraws()
        {
            CaptureGeometry g = CaptureGeometry.ForScreen(new Rectangle(0, 0, 1920, 1080), 1440, 96, 96);
            string partial = "Смотри сюда <draw>{\"kind\":\"box\",\"x\":200,\"y\":100,\"w\":80,\"h\":40}</draw> а ещё <draw>{\"kind\":\"cir";
            List<DrawCommand> first = ReplyParser.ExtractCompletedDraws(partial, g, 0);
            Eq(1, first.Count, "only completed draw emitted during stream");
            Eq("box", first[0].Kind, "first draw kind");
            Eq("Смотри сюда а ещё", ReplyParser.ExtractVisiblePrefix(partial), "partial draw tag hidden");

            string complete = partial + "cle\",\"x\":300,\"y\":200,\"r\":30}</draw>";
            List<DrawCommand> second = ReplyParser.ExtractCompletedDraws(complete, g, 1);
            Eq(1, second.Count, "second draw emitted once completed");
            Eq("circle", second[0].Kind, "second draw kind");
        }

        private static void TestWebHtmlParsers()
        {
            string unwrapped = WebResearchTool.UnwrapDdgUrl("//duckduckgo.com/l/?uddg=https%3A%2F%2Fexample.com%2Fpage%3Fa%3D1&amp;rut=123");
            Eq("https://example.com/page?a=1", unwrapped, "ddg redirect unwrap");

            string sampleHtml =
                "<div class=\"result\"><a class=\"result__a\" href=\"//duckduckgo.com/l/?uddg=https%3A%2F%2Fru.wikipedia.org%2Fwiki%2FTest\">Test &amp; Title</a>" +
                "<a class=\"result__snippet\">Some <b>bold</b> snippet.</a></div>";
            List<WebSearchResult> res = WebResearchTool.ParseDuckDuckGoHtml(sampleHtml, 5);
            Eq(1, res.Count, "parsed 1 ddg result");
            Eq("Test & Title", res[0].Title, "decoded title");
            Eq("https://ru.wikipedia.org/wiki/Test", res[0].Url, "decoded url");
            Eq("Some bold snippet.", res[0].Snippet, "stripped snippet");

            Eq("Hello world", WebResearchTool.StripHtml("<script>var x=1;</script><style>a{}</style><p>Hello <b>world</b></p>"), "strip scripts and tags");
        }

        private static void TestEndpointsAndModels()
        {
            Eq("https://api.openai.com/v1/chat/completions",
                ApiClient.BuildEndpoint("https://api.openai.com/v1", "/chat/completions").AbsoluteUri, "openai chat url");
            Eq("https://openrouter.ai/api/v1/models",
                ApiClient.BuildEndpoint("https://openrouter.ai/api/v1/chat/completions", "/models").AbsoluteUri, "models url from completions");
            Eq("https://api.openai.com/v1/audio/transcriptions",
                ApiClient.BuildEndpoint("https://api.openai.com/v1", "/audio/transcriptions").AbsoluteUri, "audio url from base");
            Eq("https://api.openai.com/v1/audio/transcriptions",
                ApiClient.BuildEndpoint("https://api.openai.com/v1/chat/completions", "/audio/transcriptions").AbsoluteUri, "audio url from completions");
            Eq("https://generativelanguage.googleapis.com/v1beta/openai/chat/completions",
                ApiClient.BuildEndpoint("https://generativelanguage.googleapis.com/v1beta/openai", "/chat/completions").AbsoluteUri, "gemini openai-compat url");
            Eq("https://api.groq.com/openai/v1/chat/completions",
                ApiClient.BuildEndpoint("https://api.groq.com/openai/v1", "/chat/completions").AbsoluteUri, "groq openai-compat url");
            Eq("http://127.0.0.1:11434/v1/chat/completions",
                ApiClient.BuildEndpoint("http://127.0.0.1:11434/v1", "/chat/completions").AbsoluteUri, "local ollama allowed");

            List<ModelInfoItem> models = ApiClient.ParseModelsJson(
                "{\"data\":[{\"id\":\"text-only\",\"supports_vision\":false},{\"id\":\"deepseek-v4.1-flash-1214\",\"supports_vision\":true}]}");
            Eq(2, models.Count, "parsed 2 models");
            Eq("deepseek-v4.1-flash-1214", models[0].Id, "vision models sorted first");

            ApiException dns = ApiClient.MapNetworkError(new HttpRequestException("x", new WebException("secret", WebExceptionStatus.NameResolutionFailure)));
            Assert(dns.Message.Contains("DNS") && !dns.Message.Contains("secret"), "DNS error mapped safely");
        }

        private static void TestSafetyAndApps()
        {
            CaptureGeometry g = CaptureGeometry.ForScreen(new Rectangle(0, 0, 1920, 1080), 1440, 96, 96);
            var danger = new AssistantAction { Type = ActionType.Hotkey, Key = "alt + f4" };
            Eq(true, DesktopExecutor.IsDangerousAction(danger, g), "Alt+F4 flagged dangerous");
            Eq("CTRL+C", DesktopExecutor.NormalizeHotkey("ctrl + c"), "normalized hotkey");
            Eq(true, DesktopExecutor.IsSafeAppAllowed("chrome"), "chrome allowed");
            Eq(false, DesktopExecutor.IsSafeAppAllowed("powershell"), "powershell blocked");
        }

        private static void TestDpapiConfigRoundTrip()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "assistant-test-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                var cfg = new AppConfig
                {
                    BaseUrl = "https://openrouter.ai/api/v1",
                    ModelId = "google/gemini-2.5-flash",
                    Safety = SafetyLevel.Turbo,
                    SttProvider = "cloud",
                    SpeechLanguage = "auto",
                    WhisperModel = "small",
                    MouseIdleMs = 280,
                    AllowDesktopControl = true,
                    AllowWebSearch = true
                };
                cfg.SetApiKey("fixture-key-value-456");
                cfg.Save(tmp);
                string rawFile = File.ReadAllText(tmp);
                Assert(!rawFile.Contains("fixture-key-value-456"), "API key is not stored in plaintext");

                AppConfig loaded = AppConfig.Load(tmp);
                Eq("fixture-key-value-456", loaded.GetApiKey(), "DPAPI key round-trip");
                Eq(SafetyLevel.Turbo, loaded.Safety, "SafetyLevel Turbo round-trip");
                Eq("cloud", loaded.SttProvider, "SttProvider round-trip");
                Eq("auto", loaded.SpeechLanguage, "SpeechLanguage auto round-trip");
                Eq(280, loaded.MouseIdleMs, "MouseIdleMs round-trip");
                Eq("ram", loaded.MemoryMode, "MemoryMode default ram round-trip");
            }
            finally
            {
                if (File.Exists(tmp)) File.Delete(tmp);
            }
        }

        private static void TestConfigMigrationV1ToV2()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "assistant-mig-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                string oldJson = "{\"BaseUrl\":\"https://api.openai.com/v1\",\"ModelId\":\"gpt-4o-mini\",\"SttProvider\":\"local_small\",\"VadThreshold\":0.018,\"MouseIdleMs\":450,\"SafetyLevel\":1}";
                File.WriteAllText(tmp, oldJson);
                AppConfig migrated = AppConfig.Load(tmp);
                Eq(4, migrated.ConfigVersion, "migrated config version 4");
                Eq("local_turbo", migrated.SttProvider, "migrated STT to local_turbo");
                Eq("turbo", migrated.WhisperModel, "migrated WhisperModel to turbo");
                Eq(0.004, migrated.VadThreshold, "migrated VadThreshold to 0.004");
                Eq(200, migrated.MouseIdleMs, "migrated MouseIdleMs to 200");
                Eq(true, migrated.ZeroStealCursor, "migrated ZeroStealCursor true");
                Eq("ram", migrated.MemoryMode, "migrated MemoryMode to ram");
                Eq("gpt-4o-mini", migrated.ModelId, "preserved user ModelId");
            }
            finally
            {
                if (File.Exists(tmp)) File.Delete(tmp);
            }
        }

        private static void TestConfigMigrationV2ToV3()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "assistant-mig3-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                string v2Json = "{\"ConfigVersion\":2,\"BaseUrl\":\"https://openrouter.ai/api/v1\",\"ModelId\":\"anthropic/claude-sonnet-4\",\"UiLanguage\":\"ru\",\"SpeechLanguage\":\"auto\",\"MaxCaptureWidth\":1440,\"JpegQuality\":82,\"VadThreshold\":0.005,\"SttProvider\":\"local_turbo\"}";
                File.WriteAllText(tmp, v2Json);
                AppConfig migrated = AppConfig.Load(tmp);
                Eq(4, migrated.ConfigVersion, "v2->v4 ConfigVersion");
                Eq("ru", migrated.SpeechLanguage, "v2->v4 SpeechLanguage ru");
                Eq(1024, migrated.MaxCaptureWidth, "v2->v4 MaxCaptureWidth 1024");
                Eq(70, migrated.JpegQuality, "v2->v4 JpegQuality 70");
                Eq(0.004, migrated.VadThreshold, "v2->v4 VadThreshold 0.004");
                Eq("anthropic/claude-sonnet-4", migrated.ModelId, "v2->v4 preserves ModelId");
            }
            finally
            {
                if (File.Exists(tmp)) File.Delete(tmp);
            }
        }

        private static void TestConfigMigrationV3ToV4()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "dag-mig4-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                string v3Json = "{\"ConfigVersion\":3,\"BaseUrl\":\"https://api.openai.com/v1\",\"ModelId\":\"gpt-4o\",\"UiLanguage\":\"ru\",\"SpeechLanguage\":\"ru\",\"MaxCaptureWidth\":1280,\"JpegQuality\":72,\"VadThreshold\":0.002,\"SttProvider\":\"local_turbo\"}";
                File.WriteAllText(tmp, v3Json);
                AppConfig migrated = AppConfig.Load(tmp);
                Eq(4, migrated.ConfigVersion, "v3->v4 ConfigVersion");
                Eq(0.004, migrated.VadThreshold, "v3->v4 VadThreshold 0.004");
                Eq(true, migrated.ZeroStealCursor, "v3->v4 ZeroStealCursor true");
                Eq(1024, migrated.MaxCaptureWidth, "v3->v4 MaxCaptureWidth 1024");
                Eq(200, migrated.MouseIdleMs, "v3->v4 MouseIdleMs 200");
                Eq("gpt-4o", migrated.ModelId, "v3->v4 preserves ModelId");
            }
            finally
            {
                if (File.Exists(tmp)) File.Delete(tmp);
            }
        }

        private static void TestSkillLearnerRoundTrip()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "dag-skills-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                var learner = new SkillLearner();
                learner.Load(tmp);
                Eq("зайди в Paint и напиши привет", learner.ApplyVoiceFixes("вождь паинт и напиши привет"), "starter voice fix");
                learner.LearnVoiceFix("телег рам", "Telegram");
                Eq("открой Telegram", learner.ApplyVoiceFixes("открой телег рам"), "learned voice fix");

                var acts = new List<AssistantAction>
                {
                    new AssistantAction { Type = ActionType.Click, X = 320, Y = 90, Label = "Text tool" },
                    new AssistantAction { Type = ActionType.TypeText, Text = "Привет" }
                };
                learner.RecordSuccess("mspaint", "напиши привет", acts);
                learner.RecordCorrection("mspaint", "Click(900,10)", "нет не туда");
                Assert(learner.TotalLearnedCount >= 3, "learned count tracked");

                var reloaded = new SkillLearner();
                reloaded.Load(tmp);
                Eq("открой Telegram", reloaded.ApplyVoiceFixes("открой телег рам"), "reloaded voice fix");
                string ctx = reloaded.BuildPromptContext("mspaint");
                Assert(ctx.Contains("320,90") && ctx.Contains("нет не туда"), "prompt context contains skill & lesson");
                Assert(reloaded.BuildWhisperHintSuffix().Length > 0, "whisper hint suffix non-empty");

                reloaded.Clear();
                Eq(0, reloaded.TotalLearnedCount, "clear resets learned count");
                Eq(false, File.Exists(tmp), "clear deletes skill file");
            }
            finally
            {
                if (File.Exists(tmp)) File.Delete(tmp);
            }
        }

        private static void TestFastReflexRouter()
        {
            ReflexMatch r1 = FastReflexRouter.TryMatchInstantReflex("открой Paint");
            Assert(r1 != null && r1.Action.Type == ActionType.LaunchApp && r1.Action.Text == "mspaint", "instant open paint");

            ReflexMatch r2 = FastReflexRouter.TryMatchInstantReflex("открой Paint и напиши Привет");
            Assert(r2 == null, "compound paint not instant-only");

            Eq("mspaint", FastReflexRouter.TryExtractPreLaunchApp("зайди в Paint и напиши Привет"), "pre-launch extracts mspaint");
            Eq("chrome", FastReflexRouter.TryExtractPreLaunchApp("открой хром и найди погоду"), "pre-launch extracts chrome");

            ReflexMatch undo = FastReflexRouter.TryMatchInstantReflex("отмени");
            Assert(undo != null && undo.Action.Type == ActionType.Hotkey && undo.Action.Key == "CTRL+Z", "instant undo reflex");
        }

        private static void TestWavAndTranscriptCleaning()
        {
            byte[] wav = WavEncoder.WrapPcm16Mono16k(new byte[3200]);
            Eq(3244, wav.Length, "WAV header + PCM size");
            Eq((byte)'R', wav[0], "RIFF magic");

            // Very quiet far-field 440Hz sine (~800 peak) sitting on a large +1500 DC offset
            int count = 3200; // 200 ms @ 16 kHz
            byte[] quietPcm = new byte[count * 2];
            for (int i = 0; i < count; i++)
            {
                short s = (short)Math.Round(1500 + 800 * Math.Sin(2.0 * Math.PI * 440.0 * i / 16000.0));
                quietPcm[2 * i] = (byte)(s & 0xFF);
                quietPcm[2 * i + 1] = (byte)((s >> 8) & 0xFF);
            }
            byte[] normWav = WavEncoder.NormalizeAndWrapPcm16Mono16k(quietPcm);
            int maxAbs = 0;
            double sum = 0;
            for (int i = 0; i < count; i++)
            {
                short s = (short)(normWav[44 + 2 * i] | (normWav[44 + 2 * i + 1] << 8));
                sum += s;
                int abs = s == short.MinValue ? 32768 : Math.Abs(s);
                if (abs > maxAbs) maxAbs = abs;
            }
            double outMean = sum / count;
            Assert(Math.Abs(outMean) < 400, "DC offset removed by HPF");
            Assert(maxAbs > 5000 && maxAbs <= 32767, "far-field RMS AGC boosts quiet speech cleanly without clipping");

            Eq("", WhisperServerHost.CleanTranscript("[BLANK_AUDIO]"), "silence filtered");
            Eq("", WhisperServerHost.CleanTranscript("[музыка]"), "bracket tag filtered");
            Eq("", WhisperServerHost.CleanTranscript("ага."), "short noise filler filtered");
            Eq("", WhisperServerHost.CleanTranscript("..."), "dots filtered");
            Eq("", WhisperServerHost.CleanTranscript("ありがとうございました"), "non-RU/EN hallucination filtered");
            Eq("", WhisperServerHost.CleanTranscript("."), "single dot filtered");
            Eq("", WhisperServerHost.CleanTranscript("Редактор субтитров А.Семкин"), "subtitle hallucination filtered");
            Eq("Привет", WhisperServerHost.CleanTranscript("  Привет  "), "speech preserved");
            Eq("вождь паинт и напиши привет", WhisperServerHost.CleanTranscript("вождь паинт и напиши привет"), "noisy RU command preserved for semantic repair");
            Eq(true, WhisperServerHost.IsFillerOnly("да."), "filler detected");
            Eq(false, WhisperServerHost.IsFillerOnly("открой хром"), "command not filler");
        }

        private static void TestPuzzleStitchingHeuristics()
        {
            Eq(true, AgentOrchestrator.LooksIncompleteFragment("открой мне"), "dangling pronoun incomplete");
            Eq(true, AgentOrchestrator.LooksIncompleteFragment("найди видео про"), "dangling preposition incomplete");
            Eq(true, AgentOrchestrator.LooksIncompleteFragment("слушай помощник"), "intro only incomplete");
            Eq(true, AgentOrchestrator.LooksIncompleteFragment("открой хром..."), "ellipsis incomplete");
            Eq(false, AgentOrchestrator.LooksIncompleteFragment("Открой Paint и нарисуй слово Привет"), "complete request");
            Eq(true, AgentOrchestrator.IsStopCommand("Стоп!"), "stop command detected");
            Eq(true, AgentOrchestrator.IsStopCommand("отмена"), "cancel command detected");
            Eq(false, AgentOrchestrator.IsStopCommand("нарисуй круг"), "normal command not stop");
            Eq(true, AgentOrchestrator.GoalHasMoreWorkAfterLaunch("зайди в паинт и напиши привет"), "compound paint goal continues");
            Eq(true, AgentOrchestrator.GoalHasMoreWorkAfterLaunch("вождь паинт и напиши привет"), "misheard compound paint goal continues");
            Eq(false, AgentOrchestrator.GoalHasMoreWorkAfterLaunch("открой Paint"), "simple open paint stops");
            Eq(false, AgentOrchestrator.GoalHasMoreWorkAfterLaunch("запусти хром"), "simple open chrome stops");
            Eq(true, AgentOrchestrator.IsCorrectionFragment("нет не туда"), "correction detected");
            Eq(false, AgentOrchestrator.IsCorrectionFragment("и сделай шрифт побольше"), "addition is not correction");
        }

        private static void TestMemoryStoreRamAndDisk()
        {
            byte[] gz = MemoryStore.CompressText("Привет из памяти 30 минут назад! URL: https://example.com");
            Eq("Привет из памяти 30 минут назад! URL: https://example.com", MemoryStore.DecompressText(gz), "gzip text round-trip");

            string tmpMem = Path.Combine(Path.GetTempPath(), "assistant-mem-" + Guid.NewGuid().ToString("N") + ".json.gz");
            try
            {
                // RAM mode must NOT create disk file
                var ramStore = new MemoryStore();
                ramStore.Load("ram", tmpMem);
                ramStore.RecordEpisode("chrome", new[] { "найди курс биткоина" }, "95000 USD", new[] { "web_search" }, "BTC = 95000 USD");
                Eq(1, ramStore.EpisodeCount, "ram episode count");
                Eq(false, File.Exists(tmpMem), "ram mode writes no file");
                string idx = ramStore.BuildCompressedIndexPrompt(10, "ru");
                Assert(idx.Contains("ep_001") && idx.Contains("биткоина"), "index contains compact digest");
                string expanded = ramStore.ExpandEpisode("ep_001");
                Assert(expanded.Contains("BTC = 95000 USD"), "expand decompresses verbatim facts");
                string found = ramStore.SearchEpisodes("95000");
                Assert(found.Contains("ep_001"), "search locates match inside compressed payload");

                // Disk mode writes GZip file and reloads across instances
                var diskStore = new MemoryStore();
                diskStore.Load("disk", tmpMem);
                diskStore.RecordEpisode("mspaint", new[] { "нарисуй слово Привет" }, "Готово", new[] { "Launch Paint", "Stroke" }, "");
                Eq(true, File.Exists(tmpMem), "disk mode writes gzip file");

                var reloaded = new MemoryStore();
                reloaded.Load("disk", tmpMem);
                Eq(1, reloaded.EpisodeCount, "reloaded disk store has episode");
                Assert(reloaded.ExpandEpisode("ep_001").Contains("Привет"), "reloaded episode decompresses intact");

                reloaded.Clear();
                Eq(0, reloaded.EpisodeCount, "clear empties memory");
                Eq(false, File.Exists(tmpMem), "clear deletes disk file");
            }
            finally
            {
                if (File.Exists(tmpMem)) File.Delete(tmpMem);
            }
        }

        private static void TestRulerOverlaySmoke()
        {
            using (var bmp = new Bitmap(1280, 720))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                    g.Clear(Color.White);
                ScreenCapture.DrawCoordinateRuler(bmp);
                Color gridSample = bmp.GetPixel((int)Math.Round(0.5 * 1279), 360);
                Assert(gridSample.R < 255 || gridSample.G < 255 || gridSample.B < 255, "ruler grid line rendered on bitmap");
            }
        }

        private static void TestLatencyTraceAndPerfLogger()
        {
            var reflexTrace = new LatencyTrace("voice", "deepseek-v4.1-flash-1214", 320);
            reflexTrace.UsedReflex = true;
            reflexTrace.Route = "reflex";
            reflexTrace.ReflexMs = 1;
            reflexTrace.ExecMs = 8;
            reflexTrace.Finish();
            string reflexBadge = reflexTrace.FormatCompactBadge();
            Assert(reflexBadge.Contains("STT 0.3s") && reflexBadge.Contains("⚡"), "reflex badge shows STT and bolt");

            var apiTrace = new LatencyTrace("voice", "kimi-k3.2-flash", 400);
            apiTrace.UsedApi = true;
            apiTrace.Steps = 1;
            apiTrace.ScreenCacheHit = true;
            apiTrace.CaptureMs = 1;
            apiTrace.ApiTtftMs = 1100;
            apiTrace.ApiTotalMs = 2400;
            apiTrace.Finish();
            string apiBadge = apiTrace.FormatCompactBadge();
            Assert(apiBadge.Contains("STT 0.4s") && apiBadge.Contains("TTFT 1.1s") && apiBadge.Contains("cache"), "api badge shows STT, TTFT, and cache");

            string jsonLine = apiTrace.ToJsonLine();
            Assert(jsonLine.Contains("\"route\":\"api\"") &&
                   jsonLine.Contains("\"ttft_ms\":1100") &&
                   jsonLine.Contains("\"cache_hit\":true") &&
                   !jsonLine.Contains("sk-"), "perf json line structured safely");

            string tmp = Path.Combine(Path.GetTempPath(), "dag-perf-" + Guid.NewGuid().ToString("N") + ".jsonl");
            try
            {
                PerfLogger.Record(reflexTrace, tmp);
                PerfLogger.Record(apiTrace, tmp);
                Eq(true, File.Exists(tmp), "perf log file created");
                string[] lines = File.ReadAllLines(tmp);
                Eq(2, lines.Length, "perf log wrote 2 jsonl records");
            }
            finally
            {
                if (File.Exists(tmp)) File.Delete(tmp);
            }
        }

        private static void TestPromptCachingStructure()
        {
            string sys1 = ApiClient.BuildStaticSystemPrompt("ru", true, true);
            string sys2 = ApiClient.BuildStaticSystemPrompt("ru", true, true);
            Eq(sys1, sys2, "static system prompt deterministic");
            Assert(sys1.Contains("СНАЧАЛА СТАТУС"), "RU caption-first rule present");
            Assert(!sys1.Contains("ep_001") && !sys1.Contains("skill_paint"), "system prompt excludes dynamic context");

            string sysEn = ApiClient.BuildStaticSystemPrompt("en", true, false);
            Assert(sysEn.Contains("CAPTION FIRST"), "EN caption-first rule present");

            string userCtx = ApiClient.BuildUserContextPrefix("ep_001 btc", "skill_paint", "Win: Chrome");
            Assert(userCtx.Contains("ep_001 btc") &&
                   userCtx.Contains("skill_paint") &&
                   userCtx.Contains("Win: Chrome"), "user context prefix holds all dynamic blocks");
        }

        private static void TestScreenBufferSmartCacheLogic()
        {
            byte[] prev = new byte[144];
            byte[] same = new byte[144];
            double diff;

            Eq(true, ScreenStreamBuffer.ShouldSkipJpegEncode(prev, same, true, true, 14, 0.015, out diff), "unchanged frame skips jpeg encode");
            Eq(0.0, diff, "unchanged frame diff is 0");

            Eq(false, ScreenStreamBuffer.ShouldSkipJpegEncode(prev, same, false, true, 14, 0.015, out diff), "no cached frame forces encode");
            Eq(false, ScreenStreamBuffer.ShouldSkipJpegEncode(prev, same, true, false, 14, 0.015, out diff), "width change forces encode");
            Eq(false, ScreenStreamBuffer.ShouldSkipJpegEncode(null, same, true, true, 14, 0.015, out diff), "null prevThumb forces encode");

            byte[] changed = new byte[144];
            for (int i = 0; i < 10; i++) changed[i] = 50;
            Eq(false, ScreenStreamBuffer.ShouldSkipJpegEncode(prev, changed, true, true, 14, 0.015, out diff), "changed frame triggers encode");
            Assert(diff >= 0.015, "changed frame diff ratio above threshold");
        }

        private static void TestPrimaryGeometryNoCopy()
        {
            CaptureGeometry g = ScreenCapture.GetPrimaryGeometry(1024);
            Assert(g != null && g.ImagePixels.Width > 0 && g.ImagePixels.Width <= 1024 && g.ImagePixels.Height > 0, "primary geometry valid without screen copy");
        }

        private static void TestExpandedLocalReflexes()
        {
            ReflexMatch closeApp = FastReflexRouter.TryMatchInstantReflex("закрой блокнот");
            Assert(closeApp != null && closeApp.Action.Type == ActionType.CloseWindow && closeApp.Action.Text == "notepad", "close notepad reflex");

            ReflexMatch closeActive = FastReflexRouter.TryMatchInstantReflex("закрой окно");
            Assert(closeActive != null && closeActive.Action.Type == ActionType.CloseWindow && closeActive.Action.Text == "", "close active window reflex");

            ReflexMatch closeTab = FastReflexRouter.TryMatchInstantReflex("закрой вкладку");
            Assert(closeTab != null && closeTab.Action.Type == ActionType.Hotkey && closeTab.Action.Key == "CTRL+W", "close tab reflex");

            ReflexMatch minWin = FastReflexRouter.TryMatchInstantReflex("сверни блокнот");
            Assert(minWin != null && minWin.Action.Type == ActionType.MinimizeWindow && minWin.Action.Text == "notepad", "minimize notepad reflex");

            ReflexMatch maxWin = FastReflexRouter.TryMatchInstantReflex("разверни окно");
            Assert(maxWin != null && maxWin.Action.Type == ActionType.MaximizeWindow && maxWin.Action.Text == "", "maximize window reflex");

            ReflexMatch swApp = FastReflexRouter.TryMatchInstantReflex("переключись на хром");
            Assert(swApp != null && swApp.Action.Type == ActionType.LaunchApp && swApp.Action.Text == "chrome", "switch to chrome reflex");

            ReflexMatch nextWin = FastReflexRouter.TryMatchInstantReflex("следующее окно");
            Assert(nextWin != null && nextWin.Action.Type == ActionType.Hotkey && nextWin.Action.Key == "ALT+TAB", "next window reflex");

            ReflexMatch volUp = FastReflexRouter.TryMatchInstantReflex("сделай громче");
            Assert(volUp != null && volUp.Action.Type == ActionType.Key && volUp.Action.Key == "VOLUME_UP" && volUp.Action.Steps == 4, "volume up reflex");

            ReflexMatch volDown = FastReflexRouter.TryMatchInstantReflex("тише");
            Assert(volDown != null && volDown.Action.Type == ActionType.Key && volDown.Action.Key == "VOLUME_DOWN" && volDown.Action.Steps == 4, "volume down reflex");

            ReflexMatch mute = FastReflexRouter.TryMatchInstantReflex("выключи звук");
            Assert(mute != null && mute.Action.Type == ActionType.Key && mute.Action.Key == "VOLUME_MUTE", "mute reflex");

            ReflexMatch playPause = FastReflexRouter.TryMatchInstantReflex("пауза");
            Assert(playPause != null && playPause.Action.Type == ActionType.Key && playPause.Action.Key == "MEDIA_PLAY_PAUSE", "play pause reflex");

            ReflexMatch nextTrack = FastReflexRouter.TryMatchInstantReflex("следующий трек");
            Assert(nextTrack != null && nextTrack.Action.Type == ActionType.Key && nextTrack.Action.Key == "MEDIA_NEXT", "next track reflex");

            ReflexMatch prevTrack = FastReflexRouter.TryMatchInstantReflex("предыдущий трек");
            Assert(prevTrack != null && prevTrack.Action.Type == ActionType.Key && prevTrack.Action.Key == "MEDIA_PREV", "prev track reflex");

            ReflexMatch copy = FastReflexRouter.TryMatchInstantReflex("скопируй");
            Assert(copy != null && copy.Action.Type == ActionType.Hotkey && copy.Action.Key == "CTRL+C", "copy reflex");

            ReflexMatch paste = FastReflexRouter.TryMatchInstantReflex("вставь");
            Assert(paste != null && paste.Action.Type == ActionType.Hotkey && paste.Action.Key == "CTRL+V", "paste reflex");

            ReflexMatch save = FastReflexRouter.TryMatchInstantReflex("сохрани");
            Assert(save != null && save.Action.Type == ActionType.Hotkey && save.Action.Key == "CTRL+S", "save reflex");

            ReflexMatch yt = FastReflexRouter.TryMatchInstantReflex("открой ютуб");
            Assert(yt != null && yt.Action.Type == ActionType.OpenUrl && yt.Action.Text == "https://www.youtube.com", "open youtube reflex");

            Assert(FastReflexRouter.TryMatchInstantReflex("закрой блокнот и открой хром") == null, "compound close+open rejected from instant reflex");
            Assert(FastReflexRouter.TryMatchInstantReflex("открой ютуб и найди котиков") == null, "compound youtube+search rejected from instant reflex");
        }

        private static void TestTextOnlyFastPath()
        {
            Eq(true, FastReflexRouter.CanUseTextOnlyPath("Сколько будет 17 умножить на 24?"), "math query uses text-only path");
            Eq(true, FastReflexRouter.CanUseTextOnlyPath("Что такое квантовая запутанность"), "knowledge query uses text-only path");
            Eq(true, FastReflexRouter.CanUseTextOnlyPath("Translate hello world to Spanish"), "translate query uses text-only path");

            Eq(false, FastReflexRouter.CanUseTextOnlyPath("Что сейчас открыто на экране?"), "screen query needs image");
            Eq(false, FastReflexRouter.CanUseTextOnlyPath("Какой цвет фона у окна?"), "window color query needs image");
            Eq(false, FastReflexRouter.CanUseTextOnlyPath("Нажми на кнопку Войти"), "click command needs image");
            Eq(false, FastReflexRouter.CanUseTextOnlyPath("Зайди в Paint и нарисуй круг"), "paint command needs image");

            string textPrefix = ApiClient.BuildUserContextPrefix("", "", "Foreground: none", false);
            Assert(textPrefix.StartsWith("[Text-Only Fast Mode"), "text-only context prefix header");

            string sysPrompt = ApiClient.BuildStaticSystemPrompt("ru", true, true);
            Assert(sysPrompt.Contains("PAINT DRAWING RULE"), "static system prompt includes 1-shot Paint rule");

            var textTrace = new LatencyTrace("voice", "kimi-k3.2-flash", 350);
            textTrace.UsedApi = true;
            textTrace.Route = "api_text";
            textTrace.ApiTtftMs = 700;
            textTrace.Finish();
            string badge = textTrace.FormatCompactBadge();
            Assert(badge.Contains("text") && badge.Contains("TTFT 0.7s"), "api_text badge shows text tag");
        }

        private static void TestWindowActionsParseAndSafety()
        {
            string batch = "<batch>[" +
                "{\"type\":\"close_window\",\"app\":\"notepad\"}," +
                "{\"type\":\"minimize_window\",\"app\":\"chrome\"}," +
                "{\"type\":\"maximize_window\"}," +
                "{\"type\":\"key\",\"key\":\"VOLUME_UP\",\"steps\":4}" +
                "]</batch>";
            ParsedReply reply = ReplyParser.ParseFullReply(batch, null);
            Eq(4, reply.Actions.Count, "parsed 4 window/key actions with null geometry");
            Eq(ActionType.CloseWindow, reply.Actions[0].Type, "close_window parsed");
            Eq("notepad", reply.Actions[0].Text, "close_window app target");
            Eq(ActionType.MinimizeWindow, reply.Actions[1].Type, "minimize_window parsed");
            Eq("chrome", reply.Actions[1].Text, "minimize_window app target");
            Eq(ActionType.MaximizeWindow, reply.Actions[2].Type, "maximize_window parsed");
            Eq(ActionType.Key, reply.Actions[3].Type, "volume key parsed");
            Eq("VOLUME_UP", reply.Actions[3].Key, "volume key name");
            Eq(4, reply.Actions[3].Steps, "volume key steps parsed");
            Eq(true, reply.Actions[0].IsDesktopMutation, "close_window flagged as mutation");
        }

        private static void TestSmartModelRoutingAndConfig()
        {
            Eq(false, FastReflexRouter.ShouldUseSmartModel("открой хром", 1), "simple command uses fast model");
            Eq(false, FastReflexRouter.ShouldUseSmartModel("какая погода сегодня", 1), "short query uses fast model");
            Eq(true, FastReflexRouter.ShouldUseSmartModel("проанализируй эту ошибку подробно", 1), "complex cue routes to smart model");
            Eq(true, FastReflexRouter.ShouldUseSmartModel("debug this code and fix error", 1), "EN debug cue routes to smart model");
            Eq(true, FastReflexRouter.ShouldUseSmartModel("сделай действие", 3), "step 3 escalates to smart model");
            Eq(true, FastReflexRouter.ShouldUseSmartModel(new string('a', 150), 1), "long prompt routes to smart model");

            string tmp = Path.Combine(Path.GetTempPath(), "dag-smart-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                var cfg = new AppConfig
                {
                    BaseUrl = "https://openrouter.ai/api/v1",
                    ModelId = "google/gemini-2.5-flash",
                    SmartModelId = "anthropic/claude-sonnet-4"
                };
                cfg.SetApiKey("fixture-key-smart-789");
                cfg.Save(tmp);

                AppConfig loaded = AppConfig.Load(tmp);
                Eq("google/gemini-2.5-flash", loaded.ModelId, "fast ModelId preserved");
                Eq("anthropic/claude-sonnet-4", loaded.SmartModelId, "SmartModelId round-trip");
                Eq("fixture-key-smart-789", loaded.GetApiKey(), "DPAPI key preserved with SmartModelId");
            }
            finally
            {
                if (File.Exists(tmp)) File.Delete(tmp);
            }
        }

        private static void TestPreSearchExtractionAndVisualCue()
        {
            Eq("курс доллара", FastReflexRouter.TryExtractPreSearchQuery("погугли курс доллара"), "strip google prefix RU");
            Eq("погоду в Москве", FastReflexRouter.TryExtractPreSearchQuery("найди в интернете погоду в Москве?"), "strip web search prefix RU");
            Eq("latest python version", FastReflexRouter.TryExtractPreSearchQuery("google latest python version"), "strip google prefix EN");
            Assert(FastReflexRouter.TryExtractPreSearchQuery("какой курс биткоина") != null, "keep exchange rate query");
            Eq((string)null, FastReflexRouter.TryExtractPreSearchQuery("открой хром"), "app launch not pre-searched");
            Eq((string)null, FastReflexRouter.TryExtractPreSearchQuery("нарисуй круг в Paint"), "paint draw not pre-searched");

            Eq(true, FastReflexRouter.HasVisualCue("погугли ошибку на экране"), "screen cue detected");
            Eq(false, FastReflexRouter.HasVisualCue("погугли курс доллара"), "pure web query has no visual cue");
        }

        private static void TestBrandV5AndAssetsPresent()
        {
            string prevLang = L10n.Language;
            try
            {
                L10n.Language = "ru";
                Assert(L10n.T("AppTitle").Contains("Dag v0.6"), "RU AppTitle updated to Dag v0.6");
                L10n.Language = "en";
                Assert(L10n.T("AppTitle").Contains("Dag v0.6"), "EN AppTitle updated to Dag v0.6");
            }
            finally
            {
                L10n.Language = prevLang;
            }
            string sysPrompt = ApiClient.BuildStaticSystemPrompt("ru", true, true);
            Assert(sysPrompt.Contains("Dag v0.6") && sysPrompt.Contains("Shape tool"), "system prompt v0.6 and shape-first Paint rule");
        }

        private static byte[] MakeSineChunk(double freqHz, double amp)
        {
            int samples = 1600; // 100 ms @ 16 kHz
            byte[] pcm = new byte[samples * 2];
            for (int i = 0; i < samples; i++)
            {
                short s = (short)Math.Round(amp * 32767.0 * Math.Sin(2.0 * Math.PI * freqHz * i / 16000.0));
                pcm[2 * i] = (byte)(s & 0xFF);
                pcm[2 * i + 1] = (byte)((s >> 8) & 0xFF);
            }
            return pcm;
        }

        private static void TestSpeechBandVadAndNoiseRejection()
        {
            double hx = 0, hy = 0, bx = 0, by = 0, ly = 0;
            double broad, voice, ratio, zcr;

            // 1. 440 Hz vocal tone should trigger voiced speech gate
            byte[] speech = MakeSineChunk(440.0, 0.08);
            MicrophoneVad.AnalyzeChunkSpectrum(speech, ref hx, ref hy, ref bx, ref by, ref ly, out broad, out voice, out ratio, out zcr);
            Assert(MicrophoneVad.IsVoicedSpeechChunk(voice, 0.004, ratio, zcr), "440Hz speech accepted by spectral VAD");

            // 2. 6500 Hz high-frequency hiss should be rejected (low voice ratio / high ZCR)
            hx = 0; hy = 0; bx = 0; by = 0; ly = 0;
            byte[] hiss = MakeSineChunk(6500.0, 0.08);
            MicrophoneVad.AnalyzeChunkSpectrum(hiss, ref hx, ref hy, ref bx, ref by, ref ly, out broad, out voice, out ratio, out zcr);
            Assert(!MicrophoneVad.IsVoicedSpeechChunk(voice, 0.004, ratio, zcr), "6500Hz hiss rejected by spectral VAD");

            // 3. 50 Hz low-frequency hum should be rejected (attenuated by 280 Hz HPF)
            hx = 0; hy = 0; bx = 0; by = 0; ly = 0;
            byte[] hum = MakeSineChunk(50.0, 0.02);
            MicrophoneVad.AnalyzeChunkSpectrum(hum, ref hx, ref hy, ref bx, ref by, ref ly, out broad, out voice, out ratio, out zcr);
            Assert(!MicrophoneVad.IsVoicedSpeechChunk(voice, 0.004, ratio, zcr), "50Hz low hum rejected by spectral VAD");
        }

        private static void TestWhisperVerboseJsonNoSpeechFilter()
        {
            string mixedJson = "{\"text\":\"шум открой блокнот\",\"segments\":[" +
                "{\"text\":\"шум\",\"no_speech_prob\":0.85,\"avg_logprob\":-1.4}," +
                "{\"text\":\"открой блокнот\",\"no_speech_prob\":0.08,\"avg_logprob\":-0.2}" +
                "]}";
            Eq("открой блокнот", WhisperServerHost.ExtractTextFiltered(mixedJson, 0.65), "verbose_json drops high no_speech_prob segment");

            string allNoise = "{\"text\":\"тишина\",\"segments\":[{\"text\":\"тишина\",\"no_speech_prob\":0.92,\"avg_logprob\":-0.9}]}";
            Eq("", WhisperServerHost.ExtractTextFiltered(allNoise, 0.65), "verbose_json drops pure noise");

            string legacyJson = "{\"text\":\"Привет мир\"}";
            Eq("Привет мир", WhisperServerHost.ExtractTextFiltered(legacyJson, 0.65), "legacy json fallback still works");
        }

        private static void TestWakeWordAndVoiceModeConfig()
        {
            string cleaned;
            bool woke;

            Eq(true, FastReflexRouter.TryStripWakeWord("Даг, открой блокнот", false, out cleaned, out woke), "RU wake word accepted");
            Eq(true, woke, "wokeByName true for RU wake");
            Eq("открой блокнот", cleaned, "RU wake word stripped cleanly");

            Eq(true, FastReflexRouter.TryStripWakeWord("Hey Dag open chrome", false, out cleaned, out woke), "EN wake word accepted");
            Eq("open chrome", cleaned, "EN wake word stripped cleanly");

            Eq(true, FastReflexRouter.TryStripWakeWord("Даг!", false, out cleaned, out woke), "standalone wake word accepted");
            Eq("", cleaned, "standalone wake word has empty remainder");

            Eq(false, FastReflexRouter.TryStripWakeWord("привет как дела", false, out cleaned, out woke), "background chatter rejected outside follow-up window");
            Eq(true, FastReflexRouter.TryStripWakeWord("а теперь закрой", true, out cleaned, out woke), "follow-up accepted inside 12s window");
            Eq(true, FastReflexRouter.TryStripWakeWord("стоп", false, out cleaned, out woke), "stop command always bypasses wake gate");

            string tmp = Path.Combine(Path.GetTempPath(), "dag-vm-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                var cfg = new AppConfig { VoiceMode = "ptt" };
                cfg.Save(tmp);
                Eq("ptt", AppConfig.Load(tmp).VoiceMode, "VoiceMode ptt round-trip");

                cfg.VoiceMode = "wake";
                cfg.Save(tmp);
                Eq("wake", AppConfig.Load(tmp).VoiceMode, "VoiceMode wake round-trip");
            }
            finally
            {
                if (File.Exists(tmp)) File.Delete(tmp);
            }
        }

        private static void TestUiTreeInspectorHelpers()
        {
            CaptureGeometry geom = CaptureGeometry.ForScreen(new Rectangle(0, 0, 2560, 1440), 1024, 96, 96);
            int nx, ny;

            Assert(UiTreeInspector.NormalizeRectCenter(1180, 670, 200, 100, geom, out nx, out ny), "center rect normalizes");
            Assert(Math.Abs(nx - 500) <= 1 && Math.Abs(ny - 500) <= 1, "center rect maps to ~500,500");

            Assert(UiTreeInspector.NormalizeRectCenter(0, 0, 2, 2, geom, out nx, out ny), "top-left small rect normalizes");
            Assert(nx <= 2 && ny <= 2, "top-left rect maps near 0,0");

            Assert(!UiTreeInspector.NormalizeRectCenter(-500, 100, 80, 40, geom, out nx, out ny), "off-screen rect rejected");
            Assert(!UiTreeInspector.NormalizeRectCenter(100, 100, 0, 40, geom, out nx, out ny), "zero width rect rejected");
            Assert(!UiTreeInspector.NormalizeRectCenter(double.NaN, 100, 50, 40, geom, out nx, out ny), "NaN rect rejected");

            var items = new List<UiElementInfo>
            {
                new UiElementInfo("Button", "Овал", 422, 86),
                new UiElementInfo("Button", "Овал", 423, 87),
                new UiElementInfo("Button", "", 100, 100),
                new UiElementInfo("Edit", "", 510, 54),
                new UiElementInfo("Menu", "Файл\n\"Сохранить\"", 40, 20)
            };
            string summary = UiTreeInspector.FormatElementsSummary(items, 1400);
            Assert(summary.Contains("Button \"Овал\" (422,86)"), "formats named button");
            Assert(!summary.Contains("(423,87)"), "deduplicates near-identical button");
            Assert(summary.Contains("Edit \"input\" (510,54)"), "keeps unnamed edit as input");
            Assert(!summary.Contains("(100,100)"), "skips unnamed button");
            Assert(summary.Contains("Menu \"Файл 'Сохранить'\" (40,20)"), "sanitizes newlines and quotes");

            string capped = UiTreeInspector.FormatElementsSummary(items, 28);
            Assert(capped.Length <= 28, "respects maxChars limit");

            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            string live = UiTreeInspector.CaptureForegroundUiTreeAsync(geom, 100, System.Threading.CancellationToken.None).GetAwaiter().GetResult();
            sw.Stop();
            Assert(live != null, "live UI tree capture returns non-null");
            Assert(sw.ElapsedMilliseconds < 500, "live UI tree capture respects budget (<500ms)");
        }

        private static void TestStreamingActionExtraction()
        {
            CaptureGeometry geom = CaptureGeometry.ForScreen(new Rectangle(0, 0, 1920, 1080), 1024, 96, 96);

            string partial = "Opening tool <batch>[{\"type\":\"click\",\"x\":422,\"y\":86,\"label\":\"Oval\"},{\"type\":\"wait\",\"ms\":200},{\"type\":\"drag\",\"x\":100";
            List<AssistantAction> first = ReplyParser.ExtractStreamingActions(partial, geom, 0);
            Eq(2, first.Count, "partial batch extracts 2 completed actions");
            Eq(ActionType.Click, first[0].Type, "first streaming action is Click");
            Eq(ActionType.Wait, first[1].Type, "second streaming action is Wait");

            string completed = partial + ",\"y\":200,\"x2\":400,\"y2\":500}]</batch><action>{\"type\":\"continue\"}</action>";
            List<AssistantAction> rest = ReplyParser.ExtractStreamingActions(completed, geom, 2);
            Eq(1, rest.Count, "completed batch extracts remaining Drag and skips continue");
            Eq(ActionType.Drag, rest[0].Type, "remaining streaming action is Drag");

            string escaped = "<batch>[{\"type\":\"type_text\",\"text\":\"say \\\"hi {1}\\\"\"}]</batch>";
            List<AssistantAction> typed = ReplyParser.ExtractStreamingActions(escaped, geom, 0);
            Eq(1, typed.Count, "escaped quotes and braces parsed as 1 action");
            Eq("say \"hi {1}\"", typed[0].Text, "escaped string preserved verbatim");
        }

        private static void TestPromptIncludesUiElementsAndStaticRule()
        {
            string sysPrompt = ApiClient.BuildStaticSystemPrompt("ru", true, true);
            Assert(sysPrompt.Contains("UI TREE PRECISION") && sysPrompt.Contains("[UI ELEMENTS]"),
                "static system prompt includes UI tree precision rule");

            string withTree = ApiClient.BuildUserContextPrefix("", "", "Foreground: Paint", true, "Button \"Овал\" (422,86)");
            Assert(withTree.Contains("[UI ELEMENTS]") && withTree.Contains("Button \"Овал\" (422,86)"),
                "user context includes [UI ELEMENTS] when provided");

            string withoutTree = ApiClient.BuildUserContextPrefix("", "", "Foreground: Paint", true, "");
            Assert(!withoutTree.Contains("[UI ELEMENTS]"),
                "user context omits [UI ELEMENTS] when empty");
        }

        private static void TestStopAndTaskSwitchHeuristics()
        {
            Eq(true, AgentOrchestrator.IsStopCommand("стой"), "simple RU stop");
            Eq(true, AgentOrchestrator.IsStopCommand("Даг, стой!"), "wake+stop accepted");
            Eq(true, AgentOrchestrator.IsStopCommand("стой стой"), "repeated stop accepted");
            Eq(true, AgentOrchestrator.IsStopCommand("стоп отмена"), "double stop synonym accepted");
            Eq(true, AgentOrchestrator.IsStopCommand("подожди стоп"), "wait+stop accepted");
            Eq(true, AgentOrchestrator.IsStopCommand("hey dag stop"), "EN wake+stop accepted");
            Eq(true, AgentOrchestrator.IsStopCommand("не надо"), "two-word 'не надо' accepted");
            Eq(false, AgentOrchestrator.IsStopCommand("открой блокнот"), "launch command not stop");
            Eq(false, AgentOrchestrator.IsStopCommand("напиши стоп в чат"), "stop inside sentence rejected");
            Eq(false, AgentOrchestrator.IsStopCommand("стоп это не тот файл который нужен"), "long sentence rejected");

            Eq(true, AgentOrchestrator.IsNewTaskSwitchCommand("открой хром"), "open chrome switches task");
            Eq(true, AgentOrchestrator.IsNewTaskSwitchCommand("закрой окно"), "close window switches task");
            Eq(true, AgentOrchestrator.IsNewTaskSwitchCommand("громче"), "volume reflex switches task");
            Eq(true, AgentOrchestrator.IsNewTaskSwitchCommand("посмотри сюда"), "look here switches task");
            Eq(true, AgentOrchestrator.IsNewTaskSwitchCommand("нарисуй круг"), "draw circle switches task");
            Eq(true, AgentOrchestrator.IsNewTaskSwitchCommand("open notepad"), "EN open notepad switches task");
            Eq(false, AgentOrchestrator.IsNewTaskSwitchCommand("и напиши привет"), "conjunction continuation does not switch");
            Eq(false, AgentOrchestrator.IsNewTaskSwitchCommand("нет, красным"), "correction does not switch");
            Eq(false, AgentOrchestrator.IsNewTaskSwitchCommand("вот эту"), "short reference does not switch");
            Eq(false, AgentOrchestrator.IsNewTaskSwitchCommand("побольше"), "modifier does not switch");
        }

        private static void TestAdaptiveVoiceSilenceAndCursorPointer()
        {
            Eq(450, MicrophoneVad.ComputeRequiredSilenceMs(300), "short command silence 450ms");
            Eq(650, MicrophoneVad.ComputeRequiredSilenceMs(1000), "normal command silence 650ms");
            Eq(950, MicrophoneVad.ComputeRequiredSilenceMs(2500), "long dictation silence 950ms");

            CaptureGeometry geom = CaptureGeometry.ForScreen(new Rectangle(0, 0, 2560, 1440), 1024, 96, 96);
            int nx, ny;
            Assert(UiTreeInspector.NormalizePhysicalPoint(1280, 720, geom, out nx, out ny), "center cursor point normalizes");
            Assert(Math.Abs(nx - 500) <= 1 && Math.Abs(ny - 500) <= 1, "center cursor maps to ~500,500");
            Assert(!UiTreeInspector.NormalizePhysicalPoint(-10, 50, geom, out nx, out ny), "out-of-bounds cursor rejected");

            Eq("Cursor: (612,340) over Button \"Сохранить\"",
                UiTreeInspector.FormatCursorPointerContext(612, 340, "Button", "Сохранить"),
                "cursor context with element");
            Eq("Cursor: (612,340)",
                UiTreeInspector.FormatCursorPointerContext(612, 340, null, null),
                "cursor context coords only");

            Eq(true, FastReflexRouter.HasVisualCue("посмотри сюда"), "'посмотри сюда' is visual cue");
            Eq(false, FastReflexRouter.CanUseTextOnlyPath("посмотри сюда"), "'посмотри сюда' never text-only");

            string sysPrompt = ApiClient.BuildStaticSystemPrompt("ru", true, true);
            Assert(sysPrompt.Contains("CURSOR POINTER"), "system prompt includes CURSOR POINTER rule");

            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            string cur = UiTreeInspector.CaptureCursorContextAsync(geom, 60, System.Threading.CancellationToken.None).GetAwaiter().GetResult();
            sw.Stop();
            Assert(cur != null, "live cursor capture returns non-null");
            Assert(sw.ElapsedMilliseconds < 300, "live cursor capture respects budget (<300ms)");
        }

        private static void TestOmniBatchParserAndResumeCommand()
        {
            CaptureGeometry geom = CaptureGeometry.ForScreen(new Rectangle(0, 0, 1920, 1080), 1024, 96, 96);

            // 1. Single-object <batch>{...}</batch>
            string singleObj = "Кликаю <batch>{\"type\":\"click\",\"x\":120,\"y\":240}</batch>";
            ParsedReply r1 = ReplyParser.ParseFullReply(singleObj, geom);
            Eq(1, r1.Actions.Count, "single-object batch parsed in ParseFullReply");
            Eq(ActionType.Click, r1.Actions[0].Type, "single-object batch is Click");
            Eq(120, r1.Actions[0].X, "single-object batch X");
            Eq(240, r1.Actions[0].Y, "single-object batch Y");
            List<AssistantAction> s1 = ReplyParser.ExtractStreamingActions(singleObj, geom, 0);
            Eq(1, s1.Count, "single-object batch parsed in ExtractStreamingActions");

            // 2. Fenced JSON array with x1/y1/end_x/end_y aliases
            string fencedArr = "```json\n[{\"type\":\"drag\",\"x1\":100,\"y1\":200,\"end_x\":400,\"end_y\":500}]\n```";
            ParsedReply r2 = ReplyParser.ParseFullReply(fencedArr, geom);
            Eq(1, r2.Actions.Count, "fenced JSON array fallback parsed");
            Eq(ActionType.Drag, r2.Actions[0].Type, "fenced JSON array action is Drag");
            Eq(100, r2.Actions[0].X, "drag x1 alias");
            Eq(200, r2.Actions[0].Y, "drag y1 alias");
            Eq(400, r2.Actions[0].X2, "drag end_x alias");
            Eq(500, r2.Actions[0].Y2, "drag end_y alias");

            // 3. Drag with from/to arrays
            string fromTo = "<batch>[{\"type\":\"drag\",\"from\":[150,250],\"to\":[450,550]}]</batch>";
            ParsedReply r3 = ReplyParser.ParseFullReply(fromTo, geom);
            Eq(1, r3.Actions.Count, "drag from/to parsed");
            Eq(150, r3.Actions[0].X, "drag from X");
            Eq(250, r3.Actions[0].Y, "drag from Y");
            Eq(450, r3.Actions[0].X2, "drag to X");
            Eq(550, r3.Actions[0].Y2, "drag to Y");

            // 4. Stroke with object points
            string objStroke = "<batch>[{\"type\":\"stroke\",\"points\":[{\"x\":100,\"y\":200},{\"x\":300,\"y\":400}]}]</batch>";
            ParsedReply r4 = ReplyParser.ParseFullReply(objStroke, geom);
            Eq(1, r4.Actions.Count, "stroke object points parsed");
            Eq(2, r4.Actions[0].Points.Count, "stroke has 2 points");
            Eq(100, r4.Actions[0].Points[0].X, "stroke p0 X");
            Eq(400, r4.Actions[0].Points[1].Y, "stroke p1 Y");

            // 5. System prompt includes explicit JSON schemas & Paint example
            string sysPrompt = ApiClient.BuildStaticSystemPrompt("ru", true, true);
            Assert(sysPrompt.Contains("Action JSON schemas") && sysPrompt.Contains("Paint example"),
                "system prompt contains explicit JSON schemas and Paint example");

            // 6. Resume command heuristic
            Eq(true, AgentOrchestrator.IsResumeCommand("продолжай"), "resume 'продолжай'");
            Eq(true, AgentOrchestrator.IsResumeCommand("дальше"), "resume 'дальше'");
            Eq(true, AgentOrchestrator.IsResumeCommand("доделай"), "resume 'доделай'");
            Eq(true, AgentOrchestrator.IsResumeCommand("resume"), "resume 'resume'");
            Eq(false, AgentOrchestrator.IsResumeCommand("продолжай смотреть ютуб"), "long phrase not resume");
            Eq(false, AgentOrchestrator.IsResumeCommand("открой блокнот"), "launch not resume");

            // 7. Telemetry actions_n and draws_n fields
            var trace = new LatencyTrace("voice", "m", 100) { ActionsCount = 3, DrawsCount = 1 };
            string jsonLine = trace.ToJsonLine();
            Assert(jsonLine.Contains("\"actions_n\":3") && jsonLine.Contains("\"draws_n\":1"),
                "perf.jsonl includes actions_n and draws_n");
        }

        private static void TestStage2LocalToolsAndUiaActions()
        {
            string full, err;
            Assert(LocalTools.ResolveSafeUserPath("Desktop/dag_note.txt", true, out full, out err), "Desktop/dag_note.txt allowed");
            Assert(LocalTools.ResolveSafeUserPath("Documents/readme.md", true, out full, out err), "Documents/readme.md allowed");
            Assert(LocalTools.ResolveSafeUserPath("temp/dag_smoke.txt", true, out full, out err), "temp/dag_smoke.txt allowed");

            Assert(!LocalTools.ResolveSafeUserPath(@"C:\Windows\System32\cmd.exe", false, out full, out err), "System32 blocked");
            Assert(!LocalTools.ResolveSafeUserPath(@"Desktop\evil.exe", true, out full, out err), ".exe write blocked");
            Assert(!LocalTools.ResolveSafeUserPath(@"Desktop\script.ps1", true, out full, out err), ".ps1 write blocked");
            Assert(!LocalTools.ResolveSafeUserPath(@"Documents\.env", false, out full, out err), ".env blocked");
            Assert(!LocalTools.ResolveSafeUserPath(@"Documents\config.json", false, out full, out err), "config.json blocked");
            Assert(!LocalTools.ResolveSafeUserPath(@"Desktop\..\..\Windows\win.ini", false, out full, out err), "path traversal blocked");

            string dirName = "dag-s2-" + Guid.NewGuid().ToString("N");
            string dirFull = Path.Combine(Path.GetTempPath(), dirName);
            string relFile = "temp/" + dirName + "/note.txt";
            try
            {
                string wr1 = LocalTools.WriteTextFile(relFile, "hello", false);
                Assert(wr1.StartsWith("OK:"), "WriteTextFile succeeded");
                Eq("hello", LocalTools.ReadTextFile(relFile, 1000), "ReadTextFile matches written text");
                string wr2 = LocalTools.WriteTextFile(relFile, " world", true);
                Assert(wr2.StartsWith("OK:"), "WriteTextFile append succeeded");
                Eq("hello world", LocalTools.ReadTextFile(relFile, 1000), "ReadTextFile matches appended text");
                string listing = LocalTools.ListDirectory("temp/" + dirName, 20);
                Assert(listing.Contains("note.txt"), "ListDirectory shows created file");
            }
            finally
            {
                try { if (Directory.Exists(dirFull)) Directory.Delete(dirFull, true); } catch { }
            }

            CaptureGeometry geom = CaptureGeometry.ForScreen(new Rectangle(0, 0, 1920, 1080), 1024, 96, 96);
            string uiaBatch = "<batch>[{\"type\":\"ui_invoke\",\"name\":\"Овал\",\"x\":422,\"y\":86},{\"type\":\"ui_set_value\",\"name\":\"Поиск\",\"text\":\"котики\",\"x\":510,\"y\":54}]</batch>";
            ParsedReply rAct = ReplyParser.ParseFullReply(uiaBatch, geom);
            Eq(2, rAct.Actions.Count, "parsed 2 UIA actions");
            Eq(ActionType.UiInvoke, rAct.Actions[0].Type, "first UIA action is UiInvoke");
            Eq("Овал", rAct.Actions[0].Label, "UiInvoke label");
            Eq(ActionType.UiSetValue, rAct.Actions[1].Type, "second UIA action is UiSetValue");
            Eq("котики", rAct.Actions[1].Text, "UiSetValue text");

            string toolReply = "<tool>{\"type\":\"clipboard_read\"}</tool><tool>{\"type\":\"file_write\",\"path\":\"Desktop/test.txt\",\"text\":\"hello\",\"append\":true}</tool><tool>{\"type\":\"list_dir\",\"path\":\"Desktop\"}</tool>";
            ParsedReply rTool = ReplyParser.ParseFullReply(toolReply, geom);
            Eq(3, rTool.Tools.Count, "parsed 3 local tools");
            Eq("clipboard_read", rTool.Tools[0].Type, "tool 0 clipboard_read");
            Eq("file_write", rTool.Tools[1].Type, "tool 1 file_write");
            Eq(true, rTool.Tools[1].Append, "tool 1 append flag");
            Eq("list_dir", rTool.Tools[2].Type, "tool 2 list_dir");

            string sysPrompt = ApiClient.BuildStaticSystemPrompt("ru", true, true);
            Assert(sysPrompt.Contains("ui_invoke") && sysPrompt.Contains("ui_set_value") && sysPrompt.Contains("file_write"),
                "system prompt includes ui_invoke, ui_set_value, and file_write");
        }

        private static void TestStage3FlashWorkModesAndZeroDeadAir()
        {
            // 1. WorkMode normalization & persistence round-trip
            Eq("work", AppConfig.NormalizeWorkMode("work"), "NormalizeWorkMode work");
            Eq("work", AppConfig.NormalizeWorkMode("CRAFT"), "NormalizeWorkMode CRAFT");
            Eq("work", AppConfig.NormalizeWorkMode("deep"), "NormalizeWorkMode deep");
            Eq("flash", AppConfig.NormalizeWorkMode("flash"), "NormalizeWorkMode flash");
            Eq("flash", AppConfig.NormalizeWorkMode(""), "NormalizeWorkMode empty -> flash");
            Eq("flash", AppConfig.NormalizeWorkMode(null), "NormalizeWorkMode null -> flash");

            string tmp = Path.Combine(Path.GetTempPath(), "dag-wm-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                var cfg = new AppConfig
                {
                    BaseUrl = "https://openrouter.ai/api/v1",
                    ModelId = "google/gemini-2.5-flash",
                    SmartModelId = "anthropic/claude-sonnet-4",
                    WorkMode = "work",
                    MaxMacroSteps = 32
                };
                cfg.SetApiKey("fixture-key-wm-123");
                cfg.Save(tmp);

                AppConfig loaded = AppConfig.Load(tmp);
                Eq("work", loaded.WorkMode, "WorkMode round-trip");
                Eq(32, loaded.MaxMacroSteps, "MaxMacroSteps 32 preserved");
                Eq("google/gemini-2.5-flash", loaded.ModelId, "ModelId preserved with WorkMode");
                Eq("anthropic/claude-sonnet-4", loaded.SmartModelId, "SmartModelId preserved with WorkMode");
                Eq("fixture-key-wm-123", loaded.GetApiKey(), "DPAPI key preserved with WorkMode");
            }
            finally
            {
                if (File.Exists(tmp)) File.Delete(tmp);
            }

            // 2. Voice mode switch phrases
            Eq("work", FastReflexRouter.TryParseWorkModeSwitch("режим work"), "RU work mode switch");
            Eq("work", FastReflexRouter.TryParseWorkModeSwitch("Включи режим ворк!"), "RU voice work mode switch");
            Eq("work", FastReflexRouter.TryParseWorkModeSwitch("craft mode"), "EN craft mode switch");
            Eq("flash", FastReflexRouter.TryParseWorkModeSwitch("режим flash"), "RU flash mode switch");
            Eq("flash", FastReflexRouter.TryParseWorkModeSwitch("быстрый режим"), "RU fast mode switch");
            Eq("flash", FastReflexRouter.TryParseWorkModeSwitch("flash mode"), "EN flash mode switch");
            Eq((string)null, FastReflexRouter.TryParseWorkModeSwitch("открой блокнот"), "launch not mode switch");

            // 3. Craft task detection & smart model routing
            Eq(true, FastReflexRouter.IsCraftTask("нарисуй детализированный домик"), "detailed house is craft task");
            Eq(true, FastReflexRouter.IsCraftTask("draw a realistic castle"), "EN realistic castle is craft task");
            Eq(true, FastReflexRouter.IsCraftTask("сделай по шагам и не спеши"), "step-by-step RU is craft task");
            Eq(false, FastReflexRouter.IsCraftTask("открой хром"), "open chrome not craft task");
            Eq(false, FastReflexRouter.IsCraftTask("какая погода сегодня"), "weather not craft task");

            Eq(true, FastReflexRouter.ShouldUseSmartModel("открой хром", 1, "work"), "work mode always selects smart model");
            Eq(false, FastReflexRouter.ShouldUseSmartModel("открой хром", 1, "flash"), "flash mode keeps fast model on simple goal");
            Eq(false, FastReflexRouter.ShouldUseSmartModel("нарисуй домик", 1, "flash"), "flash mode stays fast on 'нарисуй домик'");
            Eq(false, FastReflexRouter.ShouldUseSmartModel("нарисуй детализированный домик", 1, "flash"), "flash mode never silently escalates to work model");
            Eq(true, FastReflexRouter.ShouldUseSmartModel("нарисуй домик", 1, "work"), "work mode uses smart model on drawing goal");

            // 4. Zero-dead-air instant browser searches (while preserving factual HUD pre-search)
            ReflexMatch gSearch = FastReflexRouter.TryMatchInstantReflex("загугли рецепт шарлотки");
            Assert(gSearch != null && gSearch.Action.Type == ActionType.OpenUrl &&
                   gSearch.Action.Text.StartsWith("https://www.google.com/search?q=", StringComparison.Ordinal),
                   "загугли opens Google search instantly");

            ReflexMatch gExplicit = FastReflexRouter.TryMatchInstantReflex("найди в гугле котиков");
            Assert(gExplicit != null && gExplicit.Action.Type == ActionType.OpenUrl &&
                   gExplicit.Action.Text.Contains("google.com/search?q="),
                   "найди в гугле opens Google search instantly");

            ReflexMatch ytSearch = FastReflexRouter.TryMatchInstantReflex("найди в ютубе lo-fi");
            Assert(ytSearch != null && ytSearch.Action.Type == ActionType.OpenUrl &&
                   ytSearch.Action.Text == "https://www.youtube.com/results?search_query=lo-fi",
                   "найди в ютубе opens YouTube search instantly");

            ReflexMatch ytEn = FastReflexRouter.TryMatchInstantReflex("search youtube for jazz");
            Assert(ytEn != null && ytEn.Action.Type == ActionType.OpenUrl &&
                   ytEn.Action.Text == "https://www.youtube.com/results?search_query=jazz",
                   "EN search youtube opens YouTube search instantly");

            Assert(FastReflexRouter.TryMatchInstantReflex("погугли курс доллара") == null,
                "factual HUD query stays out of instant browser redirect");

            // 5. Implicit Paint pre-launch
            Eq("mspaint", FastReflexRouter.TryExtractPreLaunchApp("нарисуй детализированный домик"), "implicit RU Paint pre-launch");
            Eq("mspaint", FastReflexRouter.TryExtractPreLaunchApp("draw a detailed house"), "implicit EN Paint pre-launch");
            Eq((string)null, FastReflexRouter.TryExtractPreLaunchApp("нарисуй стрелку на кнопку"), "HUD arrow annotation does not pre-launch Paint");

            // 6. Dual-mode system prompt invariants
            string sysPrompt = ApiClient.BuildStaticSystemPrompt("ru", true, true);
            Assert(sysPrompt.Contains("WORK / CRAFT MODE") &&
                   sysPrompt.Contains("Dag v0.6") &&
                   sysPrompt.Contains("Shape tool") &&
                   sysPrompt.Contains("PAINT DRAWING RULE"),
                   "system prompt includes WORK / CRAFT MODE and preserves required invariants");

            // 7. Telemetry work_mode field
            var trace = new LatencyTrace("voice", "gpt-6.1-terra", 500) { WorkMode = "work" };
            string jsonLine = trace.ToJsonLine();
            Assert(jsonLine.Contains("\"work_mode\":\"work\""), "perf.jsonl includes work_mode");
        }

        private static void TestVoiceSpeedUpgrade()
        {
            // 1. Trailing silence trimming (16 kHz mono PCM16 = 32 bytes/ms)
            byte[] twoSec = new byte[64000];
            byte[] trimmed = WavEncoder.TrimTrailingSilencePcm16(twoSec, 650, 150);
            Eq(48000, trimmed.Length, "TrimTrailingSilence removes 500 ms (16000 bytes)");
            Eq(0, trimmed.Length % 2, "trimmed PCM16 length stays even");

            byte[] untouched = WavEncoder.TrimTrailingSilencePcm16(twoSec, 150, 150);
            Eq(64000, untouched.Length, "TrimTrailingSilence leaves buffer untouched when <= keepTailMs");

            byte[] shortBuf = new byte[12000];
            byte[] clamped = WavEncoder.TrimTrailingSilencePcm16(shortBuf, 950, 150);
            Eq(10240, clamped.Length, "TrimTrailingSilence enforces minimum 320 ms (10240 bytes)");

            // 2. Whisper server args include --no-fallback and preserve all guardrails (no --vad)
            string args = WhisperServerHost.BuildServerArgs(@"C:\models\ggml-small-q5_1.bin", 18080, "ru", 6);
            Assert(args.Contains("--no-fallback"), "Whisper args include --no-fallback");
            Assert(args.Contains("--audio-ctx 768"), "Whisper args keep --audio-ctx 768");
            Assert(args.Contains("--beam-size 2") && args.Contains("--best-of 2"), "Whisper args keep beam=2 best-of=2");
            Assert(args.Contains("--language ru"), "Whisper args keep --language ru");
            Assert(args.Contains("--suppress-nst"), "Whisper args keep --suppress-nst");
            Assert(args.Contains("Flash") && args.Contains("Work"), "Whisper prompt includes Flash & Work");
            Assert(!args.Contains("--vad"), "Whisper args never re-introduce server-side --vad");

            // 3. Small-model phonetic safety fixes
            var learner = new SkillLearner();
            Eq("включи work mode", learner.ApplyVoiceFixes("включи ворк мод"), "starter fix 'ворк мод'");
            Eq("включи flash mode", learner.ApplyVoiceFixes("включи флеш мод"), "starter fix 'флеш мод'");
            Eq("зайди в Paint", learner.ApplyVoiceFixes("зайди в пеинт"), "starter fix 'пеинт'");
        }

        private static void TestStage3BZoomAndSelfVerify()
        {
            // 1. Normalized crop rect math & edge clamping
            int x1, y1, x2, y2;
            ScreenCapture.ComputeNormalizedCropRect(500, 300, 240, 240, out x1, out y1, out x2, out y2);
            Eq(380, x1, "center crop x1");
            Eq(180, y1, "center crop y1");
            Eq(620, x2, "center crop x2");
            Eq(420, y2, "center crop y2");

            ScreenCapture.ComputeNormalizedCropRect(10, 10, 200, 200, out x1, out y1, out x2, out y2);
            Eq(0, x1, "top-left clamp x1");
            Eq(0, y1, "top-left clamp y1");
            Eq(200, x2, "top-left clamp x2");
            Eq(200, y2, "top-left clamp y2");

            ScreenCapture.ComputeNormalizedCropRect(990, 980, 200, 200, out x1, out y1, out x2, out y2);
            Eq(800, x1, "bottom-right clamp x1");
            Eq(800, y1, "bottom-right clamp y1");
            Eq(1000, x2, "bottom-right clamp x2");
            Eq(1000, y2, "bottom-right clamp y2");

            // 2. Regional coordinate ruler smoke test on synthetic bitmap
            using (var bmp = new Bitmap(320, 320))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(20, 24, 34));
                Color before = bmp.GetPixel(160, 4);
                ScreenCapture.DrawRegionalCoordinateRuler(bmp, 380, 180, 620, 420);
                Color after = bmp.GetPixel(160, 4);
                Assert(before != after || bmp.GetPixel(4, 160) != Color.FromArgb(20, 24, 34),
                    "DrawRegionalCoordinateRuler draws labels/lines");
            }

            // 3. Frame luma diff (identical vs visibly changed)
            byte[] imgA, imgB;
            using (var bmpA = new Bitmap(320, 180))
            using (Graphics g = Graphics.FromImage(bmpA))
            using (var ms = new MemoryStream())
            {
                g.Clear(Color.Black);
                bmpA.Save(ms, System.Drawing.Imaging.ImageFormat.Jpeg);
                imgA = ms.ToArray();
            }
            using (var bmpB = new Bitmap(320, 180))
            using (Graphics g = Graphics.FromImage(bmpB))
            using (var ms = new MemoryStream())
            {
                g.Clear(Color.Black);
                g.FillRectangle(Brushes.White, 80, 45, 160, 90);
                bmpB.Save(ms, System.Drawing.Imaging.ImageFormat.Jpeg);
                imgB = ms.ToArray();
            }
            Eq(0.0, ScreenCapture.ComputeFrameLumaDiff(imgA, imgA, 24, 14, 10), "identical frames diff == 0");
            Assert(ScreenCapture.ComputeFrameLumaDiff(imgA, imgB, 24, 14, 10) > 0.01, "changed frame diff > 0.01");

            // 4. zoom_region tool parsing
            CaptureGeometry geom = CaptureGeometry.ForScreen(new Rectangle(0, 0, 2560, 1440), 1024, 96, 96);
            ParsedReply zReply = ReplyParser.ParseFullReply(
                "Приближаю кнопку. <tool>{\"type\":\"zoom_region\",\"x\":420,\"y\":180,\"w\":200,\"h\":160}</tool>", geom);
            Eq(1, zReply.Tools.Count, "parsed 1 zoom_region tool");
            Eq("zoom_region", zReply.Tools[0].Type, "tool type zoom_region");
            Eq(420, zReply.Tools[0].X, "zoom_region X");
            Eq(180, zReply.Tools[0].Y, "zoom_region Y");
            Eq(200, zReply.Tools[0].W, "zoom_region W");
            Eq(160, zReply.Tools[0].H, "zoom_region H");

            // 5. Cursor deictic cue detection
            Eq(true, FastReflexRouter.HasCursorDeicticCue("что тут написано?"), "RU тут triggers cursor zoom");
            Eq(true, FastReflexRouter.HasCursorDeicticCue("нажми сюда"), "RU сюда triggers cursor zoom");
            Eq(true, FastReflexRouter.HasCursorDeicticCue("look here please"), "EN look here triggers cursor zoom");
            Eq(false, FastReflexRouter.HasCursorDeicticCue("открой блокнот"), "launch command no cursor zoom");

            // 6. ShouldSelfVerifyBatch heuristics
            int fx, fy;
            Eq(true, AgentOrchestrator.ShouldSelfVerifyBatch(new[]
            {
                new AssistantAction { Type = ActionType.Click, X = 410, Y = 88 }
            }, out fx, out fy), "Click triggers self-verify");
            Eq(410, fx, "self-verify focus X");
            Eq(88, fy, "self-verify focus Y");

            Eq(true, AgentOrchestrator.ShouldSelfVerifyBatch(new[]
            {
                new AssistantAction { Type = ActionType.UiInvoke, X = 512, Y = 90, Label = "Oval" },
                new AssistantAction { Type = ActionType.TypeText, Text = "hi" }
            }, out fx, out fy), "UiInvoke + TypeText triggers self-verify");
            Eq(512, fx, "self-verify preserves last point X");

            Eq(false, AgentOrchestrator.ShouldSelfVerifyBatch(new[]
            {
                new AssistantAction { Type = ActionType.LaunchApp, Text = "mspaint" }
            }, out fx, out fy), "LaunchApp skips self-verify");

            Eq(false, AgentOrchestrator.ShouldSelfVerifyBatch(new[]
            {
                new AssistantAction { Type = ActionType.CloseWindow, Text = "notepad" }
            }, out fx, out fy), "CloseWindow skips self-verify");

            Eq(false, AgentOrchestrator.ShouldSelfVerifyBatch(new[]
            {
                new AssistantAction { Type = ActionType.Move, X = 200, Y = 200 }
            }, out fx, out fy), "Move-only skips self-verify");

            // 7. SkillLearner records UIA actions
            var learner = new SkillLearner();
            learner.RecordSuccess("mspaint", "select oval", new[]
            {
                new AssistantAction { Type = ActionType.UiInvoke, X = 422, Y = 86, Label = "Oval" }
            });
            Assert(learner.BuildPromptContext("mspaint").Contains("ui_invoke:Oval@(422,86)"),
                "SkillLearner persists ui_invoke skill hint");

            // 8. System prompt & telemetry fields
            string sysPrompt = ApiClient.BuildStaticSystemPrompt("ru", true, true);
            Assert(sysPrompt.Contains("zoom_region") && sysPrompt.Contains("Dag v0.6") && sysPrompt.Contains("PAINT DRAWING RULE"),
                "system prompt includes zoom_region and retains invariants");

            var trace = new LatencyTrace("voice", "openai/gpt-6.1-terra", 186) { UsedZoom = true, SelfVerifyRetries = 1 };
            string jsonLine = trace.ToJsonLine();
            Assert(jsonLine.Contains("\"zoom\":true") && jsonLine.Contains("\"self_verify_n\":1"),
                "perf.jsonl includes zoom and self_verify_n");
        }

        private static void TestStage4LiquidGlassAndMicMute()
        {
            // 1. MicrophoneVad.Muted defaults false and toggles cleanly
            using (var vad = new MicrophoneVad())
            {
                Eq(false, vad.Muted, "MicrophoneVad.Muted default false");
                vad.Muted = true;
                Eq(true, vad.Muted, "MicrophoneVad.Muted toggles true");
                vad.Muted = false;
                Eq(false, vad.Muted, "MicrophoneVad.Muted toggles false");
            }

            // 2. RU + EN localization strings for mute button
            string prevLang = L10n.Language;
            try
            {
                L10n.Language = "ru";
                Assert(L10n.T("MicMuteTip") != "MicMuteTip" && L10n.T("MicMuteTip").Length > 3, "RU MicMuteTip present");
                Assert(L10n.T("MicUnmuteTip") != "MicUnmuteTip" && L10n.T("MicUnmuteTip").Length > 3, "RU MicUnmuteTip present");
                Assert(L10n.T("StatusMicMuted") != "StatusMicMuted" && L10n.T("StatusMicMuted").Length > 3, "RU StatusMicMuted present");
                L10n.Language = "en";
                Assert(L10n.T("MicMuteTip") != "MicMuteTip" && L10n.T("MicMuteTip").Length > 3, "EN MicMuteTip present");
                Assert(L10n.T("MicUnmuteTip") != "MicUnmuteTip" && L10n.T("MicUnmuteTip").Length > 3, "EN MicUnmuteTip present");
                Assert(L10n.T("StatusMicMuted") != "StatusMicMuted" && L10n.T("StatusMicMuted").Length > 3, "EN StatusMicMuted present");
            }
            finally
            {
                L10n.Language = prevLang;
            }

            // 3. All 11 processed liquid-glass PNG assets exist with 32bppArgb & real transparency
            string uiAssetsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ui_assets");
            string[] expectedIcons = new string[]
            {
                "dag-logo-dark.png", "dag-logo-prism.png", "icon-gear.png",
                "icon-close.png", "icon-flash.png", "icon-flash-active.png",
                "icon-work.png", "icon-work-active.png",
                "icon-mic.png", "icon-mic-active.png", "icon-mic-mute.png"
            };
            for (int i = 0; i < expectedIcons.Length; i++)
            {
                string full = Path.Combine(uiAssetsDir, expectedIcons[i]);
                Assert(File.Exists(full), "ui_assets contains " + expectedIcons[i]);
                using (var bmp = new Bitmap(full))
                {
                    Eq(System.Drawing.Imaging.PixelFormat.Format32bppArgb, bmp.PixelFormat, expectedIcons[i] + " is 32bppArgb");
                    Eq(128, bmp.Width, expectedIcons[i] + " width 128");
                    Eq(128, bmp.Height, expectedIcons[i] + " height 128");
                    Assert(bmp.GetPixel(0, 0).A == 0, expectedIcons[i] + " corner pixel transparent");
                }
            }

            // 4. Backdrop luma & quick-hash math (dark vs bright + change detection)
            int bw = 32, bh = 8, bStride = bw * 4;
            byte[] dark = new byte[bStride * bh];
            byte[] bright = new byte[bStride * bh];
            for (int i = 0; i < bright.Length; i++) bright[i] = 240;
            double lDark, lBright;
            ulong hDark, hDark2, hBright;
            ScreenCapture.ComputeBackdropLumaAndHash(dark, bw, bh, bStride, out lDark, out hDark);
            ScreenCapture.ComputeBackdropLumaAndHash(dark, bw, bh, bStride, out lDark, out hDark2);
            ScreenCapture.ComputeBackdropLumaAndHash(bright, bw, bh, bStride, out lBright, out hBright);
            Assert(lDark < 5.0, "dark backdrop luma near 0");
            Assert(lBright > 230.0, "bright backdrop luma near 240");
            Eq(hDark, hDark2, "identical backdrop produces identical hash");
            Assert(hDark != hBright, "dark vs bright backdrop produces distinct hash");

            // 5. Optical magnifying lens target math + 60 FPS spring physics for Flash | Work capsule
            double sc, op;
            BottomBarWindow.ComputeModeLensTargets(false, false, true, out sc, out op);
            Assert(Math.Abs(sc - 1.12) < 0.001 && Math.Abs(op - 1.0) < 0.001, "active Flash magnified to 1.12");
            BottomBarWindow.ComputeModeLensTargets(true, false, false, out sc, out op);
            Assert(Math.Abs(sc - 1.12) < 0.001 && Math.Abs(op - 1.0) < 0.001, "active Work magnified to 1.12");
            BottomBarWindow.ComputeModeLensTargets(false, false, false, out sc, out op);
            Assert(Math.Abs(sc - 0.94) < 0.001 && Math.Abs(op - 0.60) < 0.001, "inactive resting receded to 0.94");
            BottomBarWindow.ComputeModeLensTargets(true, true, true, out sc, out op);
            Assert(Math.Abs(sc - 0.99) < 0.001 && Math.Abs(op - 0.84) < 0.001, "inactive hovered rises to 0.99");

            // Midpoint symmetry of optical proximity magnification
            double mfs, mfo, mws, mwo;
            BottomBarWindow.ComputeLensProximityVisuals(32.0, false, false, false, false, out mfs, out mfo, out mws, out mwo);
            Assert(Math.Abs(mfs - mws) < 0.001 && Math.Abs(mfs - 1.03) < 0.001, "midpoint Flash/Work scale symmetric at 1.03");
            Assert(Math.Abs(mfo - mwo) < 0.001 && Math.Abs(mfo - 0.80) < 0.001, "midpoint Flash/Work opacity symmetric at 0.80");

            // Spring settles cleanly and reverses mid-flight with zero NaN/teleport
            double sx = 0.0, sv = 0.0;
            for (int t = 0; t < 40; t++)
                BottomBarWindow.StepModeLensSpring(ref sx, ref sv, 64.0, 0.016);
            Assert(Math.Abs(sx - 64.0) < 0.15 && Math.Abs(sv) < 0.5, "spring settles cleanly at 64");

            double rx = 0.0, rv = 0.0;
            for (int t = 0; t < 6; t++)
                BottomBarWindow.StepModeLensSpring(ref rx, ref rv, 64.0, 0.016);
            Assert(rx > 5.0 && rx < 64.0 && rv > 0.0, "spring mid-flight moving toward 64");
            for (int t = 0; t < 45; t++)
                BottomBarWindow.StepModeLensSpring(ref rx, ref rv, 0.0, 0.016);
            Assert(!double.IsNaN(rx) && !double.IsNaN(rv) && Math.Abs(rx) < 0.15 && Math.Abs(rv) < 0.5, "spring reverses cleanly to 0");
        }

        private static void TestPerformanceOptimizations()
        {
            // 1. DeviceProfile Whisper thread sizing (Vulkan vs CPU across 2/4/6/12 cores)
            Eq(1, DeviceProfile.ComputeOptimalWhisperThreads(1, true), "whisper threads 1c vulkan");
            Eq(2, DeviceProfile.ComputeOptimalWhisperThreads(2, true), "whisper threads 2c vulkan");
            Eq(2, DeviceProfile.ComputeOptimalWhisperThreads(4, true), "whisper threads 4c vulkan");
            Eq(3, DeviceProfile.ComputeOptimalWhisperThreads(6, true), "whisper threads 6c vulkan");
            Eq(4, DeviceProfile.ComputeOptimalWhisperThreads(12, true), "whisper threads 12c vulkan");
            Eq(1, DeviceProfile.ComputeOptimalWhisperThreads(2, false), "whisper threads 2c cpu");
            Eq(3, DeviceProfile.ComputeOptimalWhisperThreads(4, false), "whisper threads 4c cpu");
            Eq(4, DeviceProfile.ComputeOptimalWhisperThreads(6, false), "whisper threads 6c cpu");
            Eq(8, DeviceProfile.ComputeOptimalWhisperThreads(12, false), "whisper threads 12c cpu");

            // 2. Hardware effect & backdrop policies across Tier 0/1/2 and AC/Battery
            Eq(false, DeviceProfile.ShouldUseHardwareEffects(0), "tier 0 disables hardware effects");
            Eq(true, DeviceProfile.ShouldUseHardwareEffects(1), "tier 1 enables hardware effects");
            Eq(true, DeviceProfile.ShouldUseHardwareEffects(2), "tier 2 enables hardware effects");
            Eq(0.0, DeviceProfile.ComputeBackdropBlurRadius(0, false), "tier 0 blur radius 0");
            Eq(16.0, DeviceProfile.ComputeBackdropBlurRadius(1, false), "tier 1 blur radius 16");
            Eq(16.0, DeviceProfile.ComputeBackdropBlurRadius(2, true), "tier 2 battery blur radius 16");
            Eq(24.0, DeviceProfile.ComputeBackdropBlurRadius(2, false), "tier 2 AC blur radius 24");
            Eq(4, DeviceProfile.ComputeBackdropDownsample(0), "tier 0 downsample 4");
            Eq(2, DeviceProfile.ComputeBackdropDownsample(2), "tier 2 downsample 2");

            int bpAct, bpIdle;
            DeviceProfile.ComputeBackdropPollIntervals(0, false, out bpAct, out bpIdle);
            Assert(bpAct == 600 && bpIdle == 1800, "tier 0 backdrop intervals");
            DeviceProfile.ComputeBackdropPollIntervals(2, true, out bpAct, out bpIdle);
            Assert(bpAct == 480 && bpIdle == 1400, "battery backdrop intervals");
            DeviceProfile.ComputeBackdropPollIntervals(2, false, out bpAct, out bpIdle);
            Assert(bpAct == 320 && bpIdle == 900, "tier 2 AC backdrop intervals");

            int ssAct, ssIdle;
            DeviceProfile.ComputeScreenStreamIntervals(4, false, out ssAct, out ssIdle);
            Assert(ssAct == 500 && ssIdle == 1700, "4c screen stream intervals");
            DeviceProfile.ComputeScreenStreamIntervals(12, true, out ssAct, out ssIdle);
            Assert(ssAct == 500 && ssIdle == 1700, "battery screen stream intervals");
            DeviceProfile.ComputeScreenStreamIntervals(12, false, out ssAct, out ssIdle);
            Assert(ssAct == 350 && ssIdle == 1100, "desktop AC screen stream intervals");

            int uiaMs, uiaNodes;
            DeviceProfile.ComputeUiTreeBudget(4, false, out uiaMs, out uiaNodes);
            Assert(uiaMs == 85 && uiaNodes == 140, "4c uia budget");
            DeviceProfile.ComputeUiTreeBudget(12, false, out uiaMs, out uiaNodes);
            Assert(uiaMs == 120 && uiaNodes == 220, "12c uia budget");

            // 3. CPU fallback model selection on weak hardware
            Eq("base", DeviceProfile.ResolveCpuFallbackModelPref("turbo", 2, 8192), "2c cpu fallback -> base");
            Eq("base", DeviceProfile.ResolveCpuFallbackModelPref("local_turbo", 8, 3072), "low ram cpu fallback -> base");
            Eq("small", DeviceProfile.ResolveCpuFallbackModelPref("turbo", 4, 8192), "4c cpu fallback -> small");
            Eq("small", DeviceProfile.ResolveCpuFallbackModelPref("turbo", 8, 5120), "5GB ram cpu fallback -> small");
            Eq("turbo", DeviceProfile.ResolveCpuFallbackModelPref("turbo", 8, 16384), "strong cpu keeps turbo");
            Eq("small", DeviceProfile.ResolveCpuFallbackModelPref("small", 2, 3072), "explicit small preserved");

            // 4. Fast CPU box blur smooths high-contrast stripe cleanly
            int w = 32, h = 16, stride = w * 4;
            byte[] pixels = new byte[stride * h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int idx = y * stride + x * 4;
                    byte val = (byte)(x < 16 ? 0 : 240);
                    pixels[idx] = val; pixels[idx + 1] = val; pixels[idx + 2] = val; pixels[idx + 3] = 255;
                }
            }
            ScreenCapture.ApplyFastBoxBlurBgra(pixels, w, h, stride, 4, 2);
            byte edgeLeft = pixels[8 * stride + 15 * 4];
            byte edgeRight = pixels[8 * stride + 16 * 4];
            Assert(edgeLeft > 30 && edgeLeft < 210, "box blur softens left edge");
            Assert(edgeRight > 30 && edgeRight < 210, "box blur softens right edge");
            Assert(Math.Abs(edgeRight - edgeLeft) < 100, "box blur smooths sharp transition");

            // 5. Single-pass WavEncoder produces valid RIFF/WAVE header & boosts quiet speech
            int sampleCount = 3200; // 200 ms @ 16 kHz
            byte[] pcm = new byte[sampleCount * 2];
            for (int i = 0; i < sampleCount; i++)
            {
                short s = (short)Math.Round(Math.Sin(2.0 * Math.PI * 440.0 * i / 16000.0) * 600.0);
                pcm[2 * i] = (byte)(s & 0xFF);
                pcm[2 * i + 1] = (byte)((s >> 8) & 0xFF);
            }
            byte[] wav = WavEncoder.NormalizeAndWrapPcm16Mono16k(pcm);
            Eq(44 + pcm.Length, wav.Length, "single-pass wav exact length");
            Eq("RIFF", System.Text.Encoding.ASCII.GetString(wav, 0, 4), "wav RIFF magic");
            Eq("WAVE", System.Text.Encoding.ASCII.GetString(wav, 8, 4), "wav WAVE magic");
            Eq(16000, BitConverter.ToInt32(wav, 24), "wav sample rate 16000");
            Eq(pcm.Length, BitConverter.ToInt32(wav, 40), "wav data chunk length");
            short maxOut = 0;
            for (int i = 44; i < wav.Length - 1; i += 2)
            {
                short sv = BitConverter.ToInt16(wav, i);
                short abs = sv == short.MinValue ? short.MaxValue : Math.Abs(sv);
                if (abs > maxOut) maxOut = abs;
            }
            Assert(maxOut > 1800, "single-pass AGC boosts quiet 440 Hz tone");

            // 6. ServicePointManager tuned & static prompt cached identically
            ApiClient.EnsureTlsSupport();
            Assert(ServicePointManager.DefaultConnectionLimit >= 24, "connection limit >= 24");
            Eq(false, ServicePointManager.Expect100Continue, "Expect100Continue disabled");
            Eq(false, ServicePointManager.UseNagleAlgorithm, "Nagle disabled");
            string p1 = ApiClient.BuildStaticSystemPrompt("ru", true, true);
            string p2 = ApiClient.BuildStaticSystemPrompt("ru", true, true);
            Assert(object.ReferenceEquals(p1, p2), "static system prompt returns cached reference");
            string pEn = ApiClient.BuildStaticSystemPrompt("en", true, true);
            Assert(!object.ReferenceEquals(p1, pEn), "different lang uses separate cache entry");

            // 7. Hotbar topmost re-assertion policy above taskbar / Start menu
            Eq(true, BottomBarWindow.ShouldReassertTopmost(true, false, false, false, true), "reassert when visible and foreign window above");
            Eq(false, BottomBarWindow.ShouldReassertTopmost(true, false, false, false, false), "skip when already on top");
            Eq(false, BottomBarWindow.ShouldReassertTopmost(true, false, false, true, true), "skip when settings dropdown open");
            Eq(false, BottomBarWindow.ShouldReassertTopmost(true, true, false, false, true), "skip when minimized");
            Eq(false, BottomBarWindow.ShouldReassertTopmost(false, false, false, false, true), "skip when hidden");
            Eq(false, BottomBarWindow.ShouldReassertTopmost(true, false, true, false, true), "skip in preview mode");
        }

        private static void TestAutonomousProcessController()
        {
            var geom = new CaptureGeometry(new Rectangle(0, 0, 1920, 1080), new Size(1024, 576), 96, 96);

            // 1. <plan> JSON parsing + hidden from visible prefix (complete & streaming unclosed)
            string rawJsonPlan = "Составляю план. <plan>{\"steps\":[\"Открыть сайт\",\"Ввести промпт\",\"Дождаться результата\"],\"done\":[0],\"current\":1}</plan><action>{\"type\":\"continue\"}</action>";
            ParsedReply rpPlan = ReplyParser.ParseFullReply(rawJsonPlan, geom);
            Eq("Составляю план.", rpPlan.DisplayText, "plan tag stripped from visible prefix");
            Assert(rpPlan.Plan != null, "JSON plan parsed");
            Eq(3, rpPlan.Plan.Steps.Count, "JSON plan has 3 steps");
            Assert(rpPlan.Plan.DoneIndices.Contains(0), "JSON plan marks step 0 done");
            Eq(1, rpPlan.Plan.CurrentIndex, "JSON plan current index is 1");
            Eq("Показываю статус. ", ReplyParser.ExtractVisiblePrefix("Показываю статус. <plan>{\"steps\":[\"a").Trim() + " ", "unclosed streaming plan hidden");

            // 2. <plan> markdown checklist fallback
            string rawMdPlan = "Работаю.\n<plan>\n- [x] Открыть Paint\n- [>] Нарисовать дом\n- [ ] Покрасить крышу\n</plan>";
            ParsedReply rpMd = ReplyParser.ParseFullReply(rawMdPlan, geom);
            Assert(rpMd.Plan != null, "markdown plan parsed");
            Eq(3, rpMd.Plan.Steps.Count, "markdown plan has 3 steps");
            Assert(rpMd.Plan.DoneIndices.Contains(0) && !rpMd.Plan.DoneIndices.Contains(1), "markdown done index accurate");
            Eq(1, rpMd.Plan.CurrentIndex, "markdown current index accurate");

            // 3. TaskPlanState tracking, prompt formatting & status formatting
            var state = new TaskPlanState();
            Assert(!state.HasPlan && !state.HasRemainingSteps(), "empty plan state has no remaining steps");
            state.ApplyUpdate(rpPlan.Plan);
            Assert(state.HasPlan && state.HasRemainingSteps(), "applied plan has remaining steps");
            string pBlock = state.FormatForPrompt();
            Assert(pBlock.Contains("[TASK PLAN]") && pBlock.Contains("[x] 1. Открыть сайт") && pBlock.Contains("[>] 2. Ввести промпт"), "plan prompt block formatted");
            string stText = state.FormatStatusText();
            Assert(stText.Contains("2/3") && stText.Contains("Ввести промпт"), "plan status text shows step 2/3");
            state.ApplyUpdate(ReplyParser.TryParsePlanBlock("{\"steps\":[\"A\",\"B\"],\"done\":[0,1]}"));
            Assert(!state.HasRemainingSteps(), "all-done plan has no remaining steps");

            // 4. wait_for_screen parses from <batch>, <action>, and <tool> with clamping
            ParsedReply rpWaitBatch = ReplyParser.ParseFullReply(
                "Жду генерацию. <batch>[{\"type\":\"wait_for_screen\",\"mode\":\"settle\",\"timeout_ms\":99999,\"stable_ms\":200}]</batch>", geom);
            Eq(1, rpWaitBatch.Actions.Count, "wait_for_screen parsed from batch");
            Eq(ActionType.WaitForScreen, rpWaitBatch.Actions[0].Type, "action type WaitForScreen");
            Eq("settle", rpWaitBatch.Actions[0].Mode, "wait mode settle");
            Eq(30000, rpWaitBatch.Actions[0].WaitMs, "timeout clamped to 30000");
            Eq(600, rpWaitBatch.Actions[0].StableMs, "stable clamped to 600");
            Eq(false, rpWaitBatch.Actions[0].IsDesktopMutation, "wait_for_screen is not desktop mutation");

            ParsedReply rpWaitAct = ReplyParser.ParseFullReply(
                "Слежу за экраном. <action>{\"type\":\"wait_for_screen\",\"mode\":\"change\",\"timeout_ms\":500}</action>", geom);
            Eq(1, rpWaitAct.Actions.Count, "wait_for_screen parsed from action tag");
            Eq("change", rpWaitAct.Actions[0].Mode, "wait mode change");
            Eq(2000, rpWaitAct.Actions[0].WaitMs, "timeout clamped to min 2000");

            ParsedReply rpWaitTool = ReplyParser.ParseFullReply(
                "Подожду. <tool>{\"type\":\"wait_for_screen\",\"mode\":\"settle\",\"timeout_ms\":12000,\"stable_ms\":2200}</tool>", geom);
            Eq(1, rpWaitTool.Tools.Count, "wait_for_screen parsed from tool tag");
            Eq("wait_for_screen", rpWaitTool.Tools[0].Type, "tool type wait_for_screen");
            Eq(12000, rpWaitTool.Tools[0].TimeoutMs, "tool timeout preserved");
            Eq(2200, rpWaitTool.Tools[0].StableMs, "tool stable preserved");

            // 5. ScreenStreamBuffer.EvaluateScreenSettleState state machine
            bool saw = false; int evts = 0; long lastCh = 0; string reason;
            Eq(false, ScreenStreamBuffer.EvaluateScreenSettleState("change", 0.002, 500, 10000, 1500, 1200, ref saw, ref evts, ref lastCh, out reason), "change mode ignores tiny noise");
            Eq(true, ScreenStreamBuffer.EvaluateScreenSettleState("change", 0.030, 800, 10000, 1500, 1200, ref saw, ref evts, ref lastCh, out reason), "change mode completes on real change");
            Eq("changed", reason, "change mode reason is changed");

            saw = false; evts = 0; lastCh = 0;
            Eq(false, ScreenStreamBuffer.EvaluateScreenSettleState("settle", 0.025, 500, 10000, 1800, 1200, ref saw, ref evts, ref lastCh, out reason), "settle resets on change");
            Eq(false, ScreenStreamBuffer.EvaluateScreenSettleState("settle", 0.025, 1500, 10000, 1800, 1200, ref saw, ref evts, ref lastCh, out reason), "settle keeps waiting while updating");
            Eq(false, ScreenStreamBuffer.EvaluateScreenSettleState("settle", 0.001, 2500, 10000, 1800, 1200, ref saw, ref evts, ref lastCh, out reason), "settle waits full stableMs window");
            Eq(true, ScreenStreamBuffer.EvaluateScreenSettleState("settle", 0.001, 3400, 10000, 1800, 1200, ref saw, ref evts, ref lastCh, out reason), "settle completes once quiet >= stableMs");
            Eq("settled", reason, "settle mode reason is settled");
            Assert(evts == 2 && saw, "settle tracked 2 change events");

            saw = false; evts = 0; lastCh = 0;
            Eq(true, ScreenStreamBuffer.EvaluateScreenSettleState("settle", 0.025, 10500, 10000, 1800, 1200, ref saw, ref evts, ref lastCh, out reason), "timeout fires cleanly");
            Eq("timeout", reason, "timeout reason accurate");

            // 6. Goal-Verify Gate strictly honors Work vs Flash contract
            bool isPlanNudge;
            Eq(true, AgentOrchestrator.ShouldTriggerGoalVerify(true, false, false, false, false, 2, 36, 3, 2, false, false, 0, out isPlanNudge), "Work triggers Goal-Verify once after actions");
            Eq(false, isPlanNudge, "Goal-Verify flag is not plan nudge");
            Eq(true, AgentOrchestrator.ShouldTriggerGoalVerify(true, false, false, false, false, 2, 36, 3, 0, true, true, 0, out isPlanNudge), "Work nudges unfinished plan steps");
            Eq(true, isPlanNudge, "unfinished plan sets isPlanNudge");
            Eq(false, AgentOrchestrator.ShouldTriggerGoalVerify(true, false, false, false, false, 3, 36, 3, 0, true, false, 0, out isPlanNudge), "Work stops once verified and plan complete");
            Eq(false, AgentOrchestrator.ShouldTriggerGoalVerify(false, false, false, false, false, 1, 20, 3, 2, false, true, 0, out isPlanNudge), "Flash NEVER triggers Goal-Verify");
            Eq(false, AgentOrchestrator.ShouldTriggerGoalVerify(true, false, true, false, false, 1, 36, 3, 2, false, true, 0, out isPlanNudge), "blocked turn skips Goal-Verify");

            // 7. System prompt & EN+RU localization entries
            string sysPrompt = ApiClient.BuildStaticSystemPrompt("ru", true, true);
            Assert(sysPrompt.Contains("wait_for_screen") && sysPrompt.Contains("<plan>"), "system prompt teaches wait_for_screen and <plan>");
            string prevLang = L10n.Language;
            try
            {
                string[] keys = new[] { "ActionWaitForScreen", "StatusWaitingScreen", "StatusGoalVerify", "StatusWorkPlanStep" };
                L10n.Language = "ru";
                for (int i = 0; i < keys.Length; i++)
                    Assert(L10n.T(keys[i]) != keys[i] && L10n.T(keys[i]).Length > 4, "RU key present: " + keys[i]);
                L10n.Language = "en";
                for (int i = 0; i < keys.Length; i++)
                    Assert(L10n.T(keys[i]) != keys[i] && L10n.T(keys[i]).Length > 4, "EN key present: " + keys[i]);
            }
            finally
            {
                L10n.Language = prevLang;
            }
        }

        private static void TestStage2WindowsAndSmartPaste()
        {
            var geom = new CaptureGeometry(new Rectangle(0, 0, 1920, 1080), new Size(1024, 576), 96, 96);

            // 1. focus_window / switch_window parsing & metadata
            ParsedReply rpFocus = ReplyParser.ParseFullReply(
                "Переключаюсь. <batch>[{\"type\":\"focus_window\",\"app\":\"chrome\"}]</batch>", geom);
            Eq(1, rpFocus.Actions.Count, "focus_window parsed from batch");
            Eq(ActionType.FocusWindow, rpFocus.Actions[0].Type, "action type FocusWindow");
            Eq("chrome", rpFocus.Actions[0].Text, "focus_window target chrome");
            Eq(true, rpFocus.Actions[0].IsDesktopMutation, "focus_window is desktop mutation");

            ParsedReply rpSwitch = ReplyParser.ParseFullReply(
                "Открываю окно. <action>{\"type\":\"switch_window\",\"title\":\"Photoshop\"}</action>", geom);
            Eq(1, rpSwitch.Actions.Count, "switch_window parsed from action");
            Eq(ActionType.FocusWindow, rpSwitch.Actions[0].Type, "switch_window maps to FocusWindow");
            Eq("Photoshop", rpSwitch.Actions[0].Text, "switch_window title preserved");

            int fx, fy;
            Eq(false, AgentOrchestrator.ShouldSelfVerifyBatch(rpFocus.Actions, out fx, out fy), "focus_window skips pixel-diff self-verify");

            // 2. EN + RU localization for ActionFocusWindow
            string prevLang = L10n.Language;
            try
            {
                L10n.Language = "ru";
                Assert(L10n.F("ActionFocusWindow", "Chrome").Contains("Chrome"), "RU ActionFocusWindow formats target");
                L10n.Language = "en";
                Assert(L10n.F("ActionFocusWindow", "Chrome").Contains("Chrome"), "EN ActionFocusWindow formats target");
            }
            finally { L10n.Language = prevLang; }

            // 3. ClipboardPaste allows long multi-line prompts up to 8000 chars
            var sbLong = new System.Text.StringBuilder(4600);
            for (int i = 0; i < 150; i++)
                sbLong.Append("Line ").Append(i).Append(": Write clean structured UI code.\n");
            string longPrompt = sbLong.ToString();
            Assert(longPrompt.Length > 4000 && longPrompt.Length < 7900, "test long prompt > 4000 chars");
            string escapedPrompt = longPrompt.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n");
            ParsedReply rpPaste = ReplyParser.ParseFullReply(
                "Вставляю промпт. <batch>[{\"type\":\"clipboard_paste\",\"text\":\"" + escapedPrompt + "\"}]</batch>", geom);
            Eq(1, rpPaste.Actions.Count, "long clipboard_paste parsed");
            Eq(ActionType.ClipboardPaste, rpPaste.Actions[0].Type, "type ClipboardPaste");
            Assert(rpPaste.Actions[0].Text.Length > 4000, "clipboard_paste keeps >4000 chars without truncating at 2000");

            // 4. Smart ShouldUseClipboardForTypeText heuristic
            Eq(false, DesktopExecutor.ShouldUseClipboardForTypeText("hello world"), "short single-line uses Unicode typing");
            Eq(true, DesktopExecutor.ShouldUseClipboardForTypeText("line1\nline2"), "multi-line routes via Smart ClipboardPaste");
            Eq(true, DesktopExecutor.ShouldUseClipboardForTypeText(new string('a', 50)), ">36 chars routes via Smart ClipboardPaste");

            // 5. WindowSnapshot inventory formatting (foreground, bounds, minimized, truncation, maxCount)
            var wins = new List<WindowSnapshot>
            {
                new WindowSnapshot("chrome", "ChatGPT - Super Long Window Title Example Here", 0, 0, 960, 1000, true, false, true),
                new WindowSnapshot("notepad", "notes.txt", 500, 100, 400, 500, true, false, false),
                new WindowSnapshot("mspaint", "Untitled", 0, 0, 0, 0, false, true, false),
                new WindowSnapshot("code", "dag.cs", 10, 10, 800, 800, true, false, false)
            };
            string inv = DesktopExecutor.FormatWindowInventory(wins, 3, 400);
            Assert(inv.Contains("[chrome \"ChatGPT - Super Long Wind...\" @(0,0,960,1000)*]"), "foreground window formatted with bounds and *");
            Assert(inv.Contains("[notepad \"notes.txt\" @(500,100,400,500)]"), "normal window formatted with bounds");
            Assert(inv.Contains("[mspaint \"Untitled\" min]"), "minimized window marked min");
            Assert(!inv.Contains("code"), "maxCount=3 stops before 4th window");

            // 6. UIA focused-element context helpers
            Eq(true, UiTreeInspector.IsEditableRole("Edit"), "Edit is editable");
            Eq(true, UiTreeInspector.IsEditableRole("Document"), "Document is editable");
            Eq(true, UiTreeInspector.IsEditableRole("Combo"), "Combo is editable");
            Eq(false, UiTreeInspector.IsEditableRole("Button"), "Button is not editable");
            Eq("Focus: Edit \"Message ChatGPT\" @(500,890) [TEXT_READY]",
                UiTreeInspector.FormatFocusedElementContext("Edit", "Message ChatGPT", true, 500, 890, true),
                "focused Edit formatted with TEXT_READY");
            Eq("Focus: Button \"Send\" @(780,890) [NOT_TEXT_INPUT]",
                UiTreeInspector.FormatFocusedElementContext("Button", "Send", false, 780, 890, true),
                "focused Button formatted with NOT_TEXT_INPUT");
            Eq("Focus: Document [TEXT_READY]",
                UiTreeInspector.FormatFocusedElementContext("Document", "", true, 0, 0, false),
                "unnamed focused Document without coords");

            // 7. System prompt includes focus_window and [TEXT_READY] guidance
            string sysPrompt = ApiClient.BuildStaticSystemPrompt("ru", true, true);
            Assert(sysPrompt.Contains("focus_window") && sysPrompt.Contains("[TEXT_READY]") && sysPrompt.Contains("8000 chars"),
                "system prompt teaches focus_window, TEXT_READY, and 8000-char clipboard_paste");
        }

        private static void TestStage3CreatorLocalTools()
        {
            string full, err;
            bool isDir;

            // 1. Creator write extensions allowed
            string[] allowedWriteExts = new[] { ".html", ".css", ".js", ".ts", ".py", ".svg", ".md", ".json" };
            for (int i = 0; i < allowedWriteExts.Length; i++)
            {
                string p = "Desktop/dag_project/sample" + allowedWriteExts[i];
                Assert(LocalTools.ResolveSafeUserPath(p, true, out full, out err), "creator write allowed: " + allowedWriteExts[i]);
            }

            // 2. Dangerous executable extensions still blocked for write
            string[] blockedWriteExts = new[] { ".exe", ".bat", ".cmd", ".ps1", ".vbs", ".jse", ".wsf", ".msi", ".dll", ".reg", ".hta", ".lnk", ".pif" };
            for (int i = 0; i < blockedWriteExts.Length; i++)
            {
                string p = "Desktop/dag_project/dropper" + blockedWriteExts[i];
                Assert(!LocalTools.ResolveSafeUserPath(p, true, out full, out err), "dangerous write blocked: " + blockedWriteExts[i]);
            }

            // 3. Temp sandbox: mkdir, file_write (.html/.js), file_move (auto-leaf, rename, guards), ValidateOpenPath
            string sandboxName = "dag-s3-" + Guid.NewGuid().ToString("N");
            string sandboxRel = "temp/" + sandboxName;
            string sandboxFull = Path.Combine(Path.GetTempPath(), sandboxName);
            try
            {
                Assert(LocalTools.CreateDirectorySafe(sandboxRel + "/site").StartsWith("OK:", StringComparison.Ordinal), "mkdir creates site folder");
                Assert(LocalTools.CreateDirectorySafe(sandboxRel + "/archive").StartsWith("OK:", StringComparison.Ordinal), "mkdir creates archive folder");
                Assert(LocalTools.WriteTextFile(sandboxRel + "/site/index.html", "<!doctype html><html><body>Dag</body></html>", false).StartsWith("OK:", StringComparison.Ordinal), "write index.html");
                Assert(LocalTools.WriteTextFile(sandboxRel + "/site/app.js", "console.log('dag');", false).StartsWith("OK:", StringComparison.Ordinal), "write app.js");
                Assert(LocalTools.WriteTextFile(sandboxRel + "/site/app.py", "print('dag')", false).StartsWith("OK:", StringComparison.Ordinal), "write app.py");
                Assert(LocalTools.WriteTextFile(sandboxRel + "/site/icon.svg", "<svg xmlns='http://www.w3.org/2000/svg'></svg>", false).StartsWith("OK:", StringComparison.Ordinal), "write icon.svg");
                Assert(LocalTools.WriteTextFile(sandboxRel + "/loose.txt", "note", false).StartsWith("OK:", StringComparison.Ordinal), "write loose.txt");
                Assert(LocalTools.WriteTextFile(sandboxRel + "/conflict.txt", "existing", false).StartsWith("OK:", StringComparison.Ordinal), "write conflict.txt");
                Assert(LocalTools.WriteTextFile(sandboxRel + "/archive/conflict.txt", "already", false).StartsWith("OK:", StringComparison.Ordinal), "write archive/conflict.txt");

                // Write size cap > 256 KB
                string oversized = new string('x', 256 * 1024 + 1);
                Assert(LocalTools.WriteTextFile(sandboxRel + "/big.txt", oversized, false).StartsWith("ERROR:", StringComparison.Ordinal), "write >256KB rejected");

                // mkdir over existing file blocked
                Assert(LocalTools.CreateDirectorySafe(sandboxRel + "/loose.txt").StartsWith("ERROR:", StringComparison.Ordinal), "mkdir over existing file blocked");

                // Move file into existing dir -> auto-leaf
                string mvDir = LocalTools.MovePathSafe(sandboxRel + "/loose.txt", sandboxRel + "/archive");
                Assert(mvDir.StartsWith("OK:", StringComparison.Ordinal), "move into dir succeeds with auto-leaf");
                Assert(File.Exists(Path.Combine(sandboxFull, "archive", "loose.txt")), "moved file landed inside archive/loose.txt");

                // Rename file
                string mvRen = LocalTools.MovePathSafe(sandboxRel + "/archive/loose.txt", sandboxRel + "/archive/renamed.txt");
                Assert(mvRen.StartsWith("OK:", StringComparison.Ordinal), "rename file succeeds");
                Assert(File.Exists(Path.Combine(sandboxFull, "archive", "renamed.txt")), "renamed file exists");

                // Same-path no-op returns OK
                Assert(LocalTools.MovePathSafe(sandboxRel + "/archive/renamed.txt", sandboxRel + "/archive/renamed.txt").StartsWith("OK:", StringComparison.Ordinal), "move to same path returns OK");

                // Reject overwrite of existing destination
                Assert(LocalTools.MovePathSafe(sandboxRel + "/conflict.txt", sandboxRel + "/archive").StartsWith("ERROR:", StringComparison.Ordinal), "move refuses overwrite inside dir");
                Assert(LocalTools.MovePathSafe(sandboxRel + "/conflict.txt", sandboxRel + "/archive/renamed.txt").StartsWith("ERROR:", StringComparison.Ordinal), "move refuses overwrite existing file");

                // Reject moving protected root folder
                Assert(LocalTools.MovePathSafe("Desktop", sandboxRel + "/moved_desktop").StartsWith("ERROR:", StringComparison.Ordinal), "move refuses protected Desktop root");

                // Reject moving folder inside itself
                Assert(LocalTools.MovePathSafe(sandboxRel + "/site", sandboxRel + "/site/nested").StartsWith("ERROR:", StringComparison.Ordinal), "move refuses folder inside itself");

                // Reject renaming .txt -> .exe / .ps1
                Assert(LocalTools.MovePathSafe(sandboxRel + "/archive/renamed.txt", sandboxRel + "/archive/evil.exe").StartsWith("ERROR:", StringComparison.Ordinal), "move blocks rename to .exe");
                Assert(LocalTools.MovePathSafe(sandboxRel + "/archive/renamed.txt", sandboxRel + "/archive/evil.ps1").StartsWith("ERROR:", StringComparison.Ordinal), "move blocks rename to .ps1");

                // Reject traversal and sensitive files
                Assert(LocalTools.MovePathSafe(sandboxRel + "/archive/renamed.txt", @"Desktop\..\..\Windows\x.txt").StartsWith("ERROR:", StringComparison.Ordinal), "move blocks path traversal");
                Assert(LocalTools.MovePathSafe(sandboxRel + "/archive/renamed.txt", sandboxRel + "/.env").StartsWith("ERROR:", StringComparison.Ordinal), "move blocks .env destination");
                Assert(LocalTools.MovePathSafe(sandboxRel + "/archive/renamed.txt", sandboxRel + "/config.json").StartsWith("ERROR:", StringComparison.Ordinal), "move blocks config.json destination");

                // ValidateOpenPath (never calls OpenPathSafe so zero windows spawn)
                Assert(LocalTools.ValidateOpenPath(sandboxRel + "/site/index.html", out full, out isDir, out err) && !isDir, "open_path allows .html");
                Assert(LocalTools.ValidateOpenPath(sandboxRel + "/site/icon.svg", out full, out isDir, out err) && !isDir, "open_path allows .svg");
                Assert(LocalTools.ValidateOpenPath(sandboxRel + "/archive/renamed.txt", out full, out isDir, out err) && !isDir, "open_path allows .txt");
                Assert(LocalTools.ValidateOpenPath(sandboxRel + "/site", out full, out isDir, out err) && isDir, "open_path allows directory");

                // Strictly block scripts/executables (including .js WSH & .py)
                Assert(!LocalTools.ValidateOpenPath(sandboxRel + "/site/app.js", out full, out isDir, out err), "open_path blocks .js (WSH safety)");
                Assert(!LocalTools.ValidateOpenPath(sandboxRel + "/site/app.py", out full, out isDir, out err), "open_path blocks .py");
                File.WriteAllText(Path.Combine(sandboxFull, "dummy.exe"), "x");
                File.WriteAllText(Path.Combine(sandboxFull, "dummy.bat"), "x");
                File.WriteAllText(Path.Combine(sandboxFull, "dummy.ps1"), "x");
                File.WriteAllText(Path.Combine(sandboxFull, "dummy.lnk"), "x");
                Assert(!LocalTools.ValidateOpenPath(sandboxRel + "/dummy.exe", out full, out isDir, out err), "open_path blocks .exe");
                Assert(!LocalTools.ValidateOpenPath(sandboxRel + "/dummy.bat", out full, out isDir, out err), "open_path blocks .bat");
                Assert(!LocalTools.ValidateOpenPath(sandboxRel + "/dummy.ps1", out full, out isDir, out err), "open_path blocks .ps1");
                Assert(!LocalTools.ValidateOpenPath(sandboxRel + "/dummy.lnk", out full, out isDir, out err), "open_path blocks .lnk");
                Assert(!LocalTools.ValidateOpenPath(sandboxRel + "/.env", out full, out isDir, out err), "open_path blocks .env");
                Assert(!LocalTools.ValidateOpenPath(@"Desktop\..\..\Windows\win.ini", out full, out isDir, out err), "open_path blocks path traversal");
                Assert(!LocalTools.ValidateOpenPath(sandboxRel + "/missing.html", out full, out isDir, out err), "open_path rejects missing file");
            }
            finally
            {
                try { if (Directory.Exists(sandboxFull)) Directory.Delete(sandboxFull, true); } catch { }
            }

            // 4. ReplyParser tool JSON parsing & ordering
            CaptureGeometry geom = new CaptureGeometry(new Rectangle(0, 0, 1920, 1080), new Size(1024, 576), 96, 96);
            string multiReply =
                "Создаю лендинг и открываю. " +
                "<tool>{\"type\":\"create_dir\",\"dir\":\"Desktop/Site\"}</tool>" +
                "<tool>{\"type\":\"file_write\",\"path\":\"Desktop/Site/index.html\",\"text\":\"<h1>Hi</h1>\"}</tool>" +
                "<tool>{\"type\":\"file_move\",\"from\":\"Desktop/a.txt\",\"to\":\"Desktop/Site/a.txt\"}</tool>" +
                "<tool>{\"type\":\"move_file\",\"src\":\"Desktop/b.txt\",\"dest\":\"Desktop/Site/b.txt\"}</tool>" +
                "<tool>{\"type\":\"open_file\",\"path\":\"Desktop/Site/index.html\"}</tool>" +
                "<tool>{\"type\":\"mkdir\"}</tool>" +
                "<tool>{\"type\":\"file_move\",\"from\":\"Desktop/only_src.txt\"}</tool>" +
                "<tool>{\"type\":\"open_path\"}</tool>";

            ParsedReply rp = ReplyParser.ParseFullReply(multiReply, geom);
            Eq(5, rp.Tools.Count, "parsed 5 valid creator tools and ignored 3 incomplete");
            Eq("mkdir", rp.Tools[0].Type, "tool 0 create_dir -> mkdir");
            Eq("Desktop/Site", rp.Tools[0].Path, "tool 0 path");
            Eq("file_write", rp.Tools[1].Type, "tool 1 file_write");
            Eq("file_move", rp.Tools[2].Type, "tool 2 file_move from/to");
            Eq("Desktop/a.txt", rp.Tools[2].Path, "tool 2 src");
            Eq("Desktop/Site/a.txt", rp.Tools[2].DestPath, "tool 2 dst");
            Eq("file_move", rp.Tools[3].Type, "tool 3 move_file src/dest");
            Eq("Desktop/b.txt", rp.Tools[3].Path, "tool 3 src");
            Eq("Desktop/Site/b.txt", rp.Tools[3].DestPath, "tool 3 dst");
            Eq("open_path", rp.Tools[4].Type, "tool 4 open_file -> open_path");
            Eq("Desktop/Site/index.html", rp.Tools[4].Path, "tool 4 path");

            // 5. System prompt includes creator tools & prompt-craft rules while preserving existing invariants
            string sysPrompt = ApiClient.BuildStaticSystemPrompt("ru", true, true);
            Assert(sysPrompt.Contains("mkdir") && sysPrompt.Contains("file_move") && sysPrompt.Contains("open_path") &&
                   sysPrompt.Contains("CREATOR & PROMPT CRAFT"),
                "system prompt teaches mkdir, file_move, open_path, and CREATOR & PROMPT CRAFT");
            Assert(sysPrompt.Contains("Dag v0.6") && sysPrompt.Contains("wait_for_screen") &&
                   sysPrompt.Contains("<plan>") && sysPrompt.Contains("focus_window") &&
                   sysPrompt.Contains("[TEXT_READY]") && sysPrompt.Contains("8000 chars"),
                "system prompt preserves Stage 1 & Stage 2 invariants");

            // 6. Bilingual EN + RU localization entries
            string prevLang = L10n.Language;
            try
            {
                string[] keys = new[] { "StatusCreatingFile", "StatusOrganizingFiles", "StatusOpeningPath" };
                L10n.Language = "ru";
                for (int i = 0; i < keys.Length; i++)
                    Assert(L10n.T(keys[i]) != keys[i] && L10n.T(keys[i]).Length > 4, "RU key present: " + keys[i]);
                L10n.Language = "en";
                for (int i = 0; i < keys.Length; i++)
                    Assert(L10n.T(keys[i]) != keys[i] && L10n.T(keys[i]).Length > 4, "EN key present: " + keys[i]);
            }
            finally { L10n.Language = prevLang; }
        }

        private static void TestStage4ToolLoopFixesAndV06()
        {
            // 1. BuildToolBatchSignature detects duplicates and distinguishes args
            var t1 = new List<ToolRequest>
            {
                new ToolRequest { Type = "file_write", Path = "Desktop/site/index.html", Text = "<h1>A</h1>" }
            };
            var t2 = new List<ToolRequest>
            {
                new ToolRequest { Type = "file_write", Path = "Desktop/site/index.html", Text = "<h1>B</h1>" }
            };
            var t3 = new List<ToolRequest>
            {
                new ToolRequest { Type = "file_write", Path = "Desktop/site/style.css", Text = "body{color:red}" }
            };
            string s1 = AgentOrchestrator.BuildToolBatchSignature(t1);
            string s2 = AgentOrchestrator.BuildToolBatchSignature(t2);
            string s3 = AgentOrchestrator.BuildToolBatchSignature(t3);
            Assert(s1.Length > 0 && s1 == s2, "identical tool call signatures match");
            Assert(s1 != s3, "different paths produce distinct tool signatures");

            // 2. DescribeToolForLog summarizes OK and ERROR cleanly
            string okDesc = AgentOrchestrator.DescribeToolForLog(t1[0], "OK: wrote 10 chars");
            Assert(okDesc.Contains("file_write(") && okDesc.Contains("index.html") && okDesc.EndsWith("-> OK"),
                "DescribeToolForLog formats OK cleanly");
            string errDesc = AgentOrchestrator.DescribeToolForLog(
                new ToolRequest { Type = "open_path", Path = "Desktop/a.exe" },
                "ERROR: Open denied: file type not in safe viewer allowlist");
            Assert(errDesc.Contains("open_path(") && errDesc.Contains("ERROR:"),
                "DescribeToolForLog formats ERROR cleanly");

            // 3. System prompt v0.6 includes single-file HTML & clipboard_read fast-run rules
            string sysPrompt = ApiClient.BuildStaticSystemPrompt("ru", true, true);
            Assert(sysPrompt.Contains("Dag v0.6") &&
                   sysPrompt.Contains("self-contained index.html") &&
                   sysPrompt.Contains("clipboard_read") &&
                   sysPrompt.Contains("TOOLS COMPLETED SO FAR") &&
                   sysPrompt.Contains("NEVER open Notepad"),
                "system prompt v0.6 teaches self-contained HTML, clipboard fast-run, and tool-history reuse");

            // 4. EN+RU localization for v0.6 tabs & neutral global defaults
            string prevLang = L10n.Language;
            try
            {
                string[] keys = new[] { "TabApi", "TabVoice", "TabControl", "PresetLocal" };
                L10n.Language = "ru";
                Eq("Dag v0.6", L10n.T("AppTitle"), "RU AppTitle is Dag v0.6");
                for (int i = 0; i < keys.Length; i++)
                    Assert(L10n.T(keys[i]) != keys[i] && L10n.T(keys[i]).Length > 2, "RU key present: " + keys[i]);
                L10n.Language = "en";
                Eq("Dag v0.6", L10n.T("AppTitle"), "EN AppTitle is Dag v0.6");
                for (int i = 0; i < keys.Length; i++)
                    Assert(L10n.T(keys[i]) != keys[i] && L10n.T(keys[i]).Length > 2, "EN key present: " + keys[i]);
            }
            finally { L10n.Language = prevLang; }

            var freshCfg = new AppConfig();
            Eq("https://openrouter.ai/api/v1", freshCfg.BaseUrl, "fresh default BaseUrl is OpenRouter");
            Eq("google/gemini-2.5-flash", freshCfg.ModelId, "fresh default ModelId is google/gemini-2.5-flash");
            Eq("en", freshCfg.UiLanguage, "fresh default UiLanguage is en");
            Eq("en", freshCfg.SpeechLanguage, "fresh default SpeechLanguage is en");
            Assert(freshCfg.BaseUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
                   string.IsNullOrEmpty(freshCfg.EncryptedApiKey),
                "fresh defaults use HTTPS and ship with empty API key");

            // 5. Transparent wide Dag V0.6 wordmark PNG present on disk
            string wmPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ui_assets", "wordmark-dag-v06.png");
            Assert(File.Exists(wmPath), "wordmark-dag-v06.png exists in ui_assets");
            using (var bmp = new Bitmap(wmPath))
            {
                Assert(bmp.Width > bmp.Height * 2 && bmp.Height >= 64, "wordmark PNG is crisp wide aspect ratio");
                Eq(0, (int)bmp.GetPixel(0, 0).A, "wordmark top-left pixel is transparent");
            }
        }

        private static void TestStage5GamesTimersAndUniversalApps()
        {
            var geom = new CaptureGeometry(new Rectangle(0, 0, 1920, 1080), new Size(1024, 576), 96, 96);

            // 1. key_hold, mouse_move_rel, set_timer parsing & clamping
            string gameBatch =
                "Иду вперёд и поворачиваю камеру. <batch>[" +
                "{\"type\":\"key_hold\",\"key\":\"w+shift\",\"ms\":1200}," +
                "{\"type\":\"mouse_move_rel\",\"dx\":-320,\"dy\":15,\"steps\":12}," +
                "{\"type\":\"set_timer\",\"seconds\":300,\"label\":\"Tea\"}" +
                "]</batch>";
            ParsedReply rp = ReplyParser.ParseFullReply(gameBatch, geom);
            Eq(3, rp.Actions.Count, "parsed key_hold, mouse_move_rel, set_timer");

            Eq(ActionType.KeyHold, rp.Actions[0].Type, "action 0 KeyHold");
            Eq("W+SHIFT", rp.Actions[0].Key, "key_hold chord uppercased");
            Eq(1200, rp.Actions[0].WaitMs, "key_hold duration 1200ms");
            Eq(true, rp.Actions[0].IsDesktopMutation, "KeyHold is desktop mutation");
            Eq(false, rp.Actions[0].HasPoint, "KeyHold has no screen point");

            Eq(ActionType.MouseMoveRel, rp.Actions[1].Type, "action 1 MouseMoveRel");
            Eq(-320, rp.Actions[1].X, "mouse_move_rel dx");
            Eq(15, rp.Actions[1].Y, "mouse_move_rel dy");
            Eq(12, rp.Actions[1].Steps, "mouse_move_rel steps");
            Eq(true, rp.Actions[1].IsDesktopMutation, "MouseMoveRel is desktop mutation");
            Eq(false, rp.Actions[1].HasPoint, "MouseMoveRel has no absolute point");

            Eq(ActionType.SetTimer, rp.Actions[2].Type, "action 2 SetTimer");
            Eq(300, rp.Actions[2].WaitMs, "set_timer 300s");
            Eq("Tea", rp.Actions[2].Text, "set_timer label");
            Eq(false, rp.Actions[2].IsDesktopMutation, "SetTimer is not desktop mutation");

            int fx, fy;
            Eq(false, AgentOrchestrator.ShouldSelfVerifyBatch(rp.Actions, out fx, out fy),
                "game/timer batch skips pixel-diff click-miss self-verify");

            // Clamping & zero-delta rejection
            ParsedReply rpClamp = ReplyParser.ParseFullReply(
                "<batch>[{\"type\":\"key_hold\",\"key\":\"w\",\"ms\":99999},{\"type\":\"mouse_move_rel\",\"dx\":0,\"dy\":0},{\"type\":\"set_timer\",\"minutes\":2}]</batch>", geom);
            Eq(2, rpClamp.Actions.Count, "zero mouse_move_rel rejected while key_hold & minutes timer parsed");
            Eq(5000, rpClamp.Actions[0].WaitMs, "key_hold clamped to 5000ms");
            Eq(120, rpClamp.Actions[1].WaitMs, "set_timer minutes converted to 120s");

            // 2. Hardware scan codes resolved cleanly for game keys
            Assert(DesktopExecutor.VirtualKeyToScanCode((ushort)'W') != 0, "scan code for W is non-zero");
            Assert(DesktopExecutor.VirtualKeyToScanCode((ushort)'A') != 0, "scan code for A is non-zero");
            Assert(DesktopExecutor.VirtualKeyToScanCode((ushort)'S') != 0, "scan code for S is non-zero");
            Assert(DesktopExecutor.VirtualKeyToScanCode((ushort)'D') != 0, "scan code for D is non-zero");
            Assert(DesktopExecutor.VirtualKeyToScanCode(0x20) != 0, "scan code for SPACE is non-zero");
            Assert(DesktopExecutor.VirtualKeyToScanCode(0x0D) != 0, "scan code for ENTER is non-zero");

            // 3. Universal Start Menu launcher safety guards
            Eq(true, DesktopExecutor.IsBlockedAppQuery("powershell"), "powershell blocked");
            Eq(true, DesktopExecutor.IsBlockedAppQuery("cmd"), "cmd blocked");
            Eq(true, DesktopExecutor.IsBlockedAppQuery("regedit"), "regedit blocked");
            Eq(true, DesktopExecutor.IsBlockedAppQuery("Uninstall Blender"), "uninstall shortcut blocked");
            Eq(false, DesktopExecutor.IsBlockedAppQuery("minecraft"), "minecraft allowed query");
            Eq(false, DesktopExecutor.IsBlockedAppQuery("CapCut"), "CapCut allowed query");
            Eq(false, DesktopExecutor.IsSafeAppAllowed("powershell"), "IsSafeAppAllowed blocks powershell");
            Eq(true, DesktopExecutor.IsSafeAppAllowed("notepad"), "IsSafeAppAllowed allows notepad");

            // 4. Instant 0 ms local timer parser & reflex (RU + EN)
            int secs; string lbl;
            Eq(true, FastReflexRouter.TryParseTimerCommand("поставь таймер на 5 минут", out secs, out lbl), "RU 5 min timer");
            Eq(300, secs, "RU 5 min == 300s");
            Eq(true, FastReflexRouter.TryParseTimerCommand("таймер 45 секунд", out secs, out lbl), "RU 45 sec timer");
            Eq(45, secs, "RU 45 sec == 45s");
            Eq(true, FastReflexRouter.TryParseTimerCommand("напомни через 1 час 10 минут проверить рендер", out secs, out lbl), "RU 1h 10m reminder");
            Eq(4200, secs, "RU 1h 10m == 4200s");
            Eq("проверить рендер", lbl, "RU reminder label extracted");
            Eq(true, FastReflexRouter.TryParseTimerCommand("set a timer for 2 minutes tea", out secs, out lbl), "EN 2 min timer");
            Eq(120, secs, "EN 2 min == 120s");
            Eq("tea", lbl, "EN timer label extracted");
            Eq(false, FastReflexRouter.TryParseTimerCommand("открой блокнот", out secs, out lbl), "non-timer rejected");

            ReflexMatch tmReflex = FastReflexRouter.TryMatchInstantReflex("поставь таймер на 5 минут");
            Assert(tmReflex != null && tmReflex.Action.Type == ActionType.SetTimer && tmReflex.Action.WaitMs == 300,
                "instant reflex returns SetTimer 300s");

            // 5. System prompt & EN+RU localization
            string sysPrompt = ApiClient.BuildStaticSystemPrompt("ru", true, true);
            Assert(sysPrompt.Contains("key_hold") && sysPrompt.Contains("mouse_move_rel") &&
                   sysPrompt.Contains("set_timer") && sysPrompt.Contains("GAMES & PRO APPS"),
                "system prompt teaches key_hold, mouse_move_rel, set_timer, and GAMES & PRO APPS");

            string prevLang = L10n.Language;
            try
            {
                string[] keys = new[] { "ActionKeyHold", "ActionMouseRel", "ActionSetTimer", "StatusTimerSet", "StatusTimerDone" };
                L10n.Language = "ru";
                for (int i = 0; i < keys.Length; i++)
                    Assert(L10n.T(keys[i]) != keys[i] && L10n.T(keys[i]).Length > 4, "RU key present: " + keys[i]);
                L10n.Language = "en";
                for (int i = 0; i < keys.Length; i++)
                    Assert(L10n.T(keys[i]) != keys[i] && L10n.T(keys[i]).Length > 4, "EN key present: " + keys[i]);
            }
            finally { L10n.Language = prevLang; }
        }

        private static void Eq<T>(T expected, T actual, string label)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new Exception(label + ": expected '" + expected + "', got '" + actual + "'");
            passed++;
        }

        private static void Assert(bool cond, string label)
        {
            if (!cond) throw new Exception(label);
            passed++;
        }
    }
}
