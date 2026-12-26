using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ScreenAssistant
{
    internal sealed class TaskPlanState
    {
        internal readonly List<string> Steps = new List<string>();
        internal readonly HashSet<int> DoneIndices = new HashSet<int>();
        internal int CurrentIndex = -1;

        internal bool HasPlan
        {
            get { return Steps.Count > 0; }
        }

        internal void ApplyUpdate(TaskPlanUpdate upd)
        {
            if (upd == null || upd.Steps == null || upd.Steps.Count == 0)
                return;
            Steps.Clear();
            DoneIndices.Clear();
            for (int i = 0; i < upd.Steps.Count; i++)
                Steps.Add(upd.Steps[i]);
            foreach (int idx in upd.DoneIndices)
            {
                if (idx >= 0 && idx < Steps.Count)
                    DoneIndices.Add(idx);
            }
            CurrentIndex = upd.CurrentIndex;
            if (CurrentIndex < 0 || CurrentIndex >= Steps.Count || DoneIndices.Contains(CurrentIndex))
            {
                CurrentIndex = -1;
                for (int i = 0; i < Steps.Count; i++)
                {
                    if (!DoneIndices.Contains(i))
                    {
                        CurrentIndex = i;
                        break;
                    }
                }
            }
        }

        internal bool HasRemainingSteps()
        {
            return HasPlan && DoneIndices.Count < Steps.Count;
        }

        internal string FormatForPrompt()
        {
            if (!HasPlan) return "";
            var sb = new StringBuilder(256);
            sb.Append("[TASK PLAN]\n");
            for (int i = 0; i < Steps.Count; i++)
            {
                string marker = DoneIndices.Contains(i) ? "[x]" : (i == CurrentIndex ? "[>]" : "[ ]");
                sb.Append(marker).Append(' ').Append(i + 1).Append(". ").Append(Steps[i]).Append('\n');
            }
            sb.Append("[/TASK PLAN]");
            return sb.ToString();
        }

        internal string FormatStatusText()
        {
            if (!HasRemainingSteps()) return "";
            int activeIdx = (CurrentIndex >= 0 && CurrentIndex < Steps.Count) ? CurrentIndex : 0;
            string label = Steps[activeIdx] ?? "";
            if (label.Length > 48) label = label.Substring(0, 48).TrimEnd() + "…";
            int shownIdx = Math.Min(Steps.Count, DoneIndices.Count + 1);
            return L10n.F("StatusWorkPlanStep", shownIdx, Steps.Count, label);
        }
    }

    internal sealed class AgentOrchestrator : IDisposable
    {
        private static readonly HashSet<string> DanglingWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "и", "а", "но", "или", "чтобы", "чтоб", "где", "как", "когда", "если", "ну",
            "короче", "типа", "значит", "про", "для", "в", "во", "на", "с", "со", "к",
            "от", "до", "по", "из", "у", "о", "об", "мне", "ещё", "еще", "то", "так", "вот",
            "and", "or", "but", "to", "for", "with", "in", "on", "the", "a", "an", "about", "that"
        };

        private static readonly HashSet<string> IntroOnlyWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "слушай", "эй", "помощник", "смотри", "давай", "сделай", "открой", "нарисуй",
            "покажи", "найди", "напиши", "пожалуйста", "скажи", "сейчас", "хочу", "помоги",
            "можешь", "подскажи", "hey", "assistant", "look",
            "open", "draw", "show", "find", "please", "could", "can"
        };

        private static readonly HashSet<string> CoreStopWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "стоп", "стой", "остановись", "отмена", "хватит", "прекрати", "отстань",
            "stop", "cancel", "abort", "nevermind"
        };

        private static readonly HashSet<string> AllowedStopModifiers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "не", "надо", "подожди", "погоди", "даг", "эй",
            "hey", "dag", "wait", "no", "please", "пожалуйста", "давай"
        };

        private static readonly string[] NewTaskPrefixes = new[]
        {
            "открой ", "открыть ", "запусти ", "зайди ", "войди ", "закрой ",
            "сверни ", "разверни ", "переключи", "найди ", "поищи ", "покажи ",
            "посмотри", "смотри ", "нарисуй ", "напиши ", "включи ", "выключи ",
            "open ", "launch ", "close ", "minimize ", "maximize ", "switch ",
            "find ", "search ", "show ", "look ", "draw ", "write "
        };

        private static readonly string[] ContinuationPrefixes = new[]
        {
            "и ", "а ", "но ", "ещё ", "еще ", "потом ", "затем ", "добавь ", "плюс ", "вот ",
            "and ", "then ", "also ", "no "
        };

        private static readonly HashSet<string> ResumePhrases = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "продолжай", "продолжи", "продолжить", "дальше", "доделай", "доделай задачу",
            "продолжай задачу", "continue", "resume", "keep going", "go on"
        };

        private readonly AppConfig config;
        private readonly ScreenStreamBuffer screenBuffer = new ScreenStreamBuffer();
        private readonly IdleCursorArbitrator arbitrator = new IdleCursorArbitrator();
        private readonly List<AssistantTurn> history = new List<AssistantTurn>();
        private readonly object runGate = new object();
        private readonly object puzzleGate = new object();
        private readonly List<string> activePuzzleParts = new List<string>();
        private readonly Queue<string> pendingFragments = new Queue<string>();
        private DateTime waitingForMoreUtc = DateTime.MinValue;
        private DateTime lastFragmentUtc = DateTime.MinValue;
        private CancellationTokenSource activeCts;
        private volatile bool isExecutingActions;
        private string activeTurnGoal = "";
        private string activeTurnProgress = "";
        private string lastInterruptedGoal = "";
        private string lastInterruptedProgress = "";
        private DateTime lastInterruptedUtc = DateTime.MinValue;
        private bool disposed;
        private readonly object timerGate = new object();
        private readonly List<Timer> activeTimers = new List<Timer>();

        internal readonly MemoryStore Memory = new MemoryStore();
        internal readonly SkillLearner Learner = new SkillLearner();

        // UI callbacks
        internal Action<string> OnStatus;
        internal Action<string> OnSubtitle;
        internal Action<string> OnTimerAlert;
        internal Action<string> OnPendingFragment;
        internal Action<int> OnMemoryCountChanged;
        internal Action<int> OnLearnedCountChanged;
        internal Action<CaptureGeometry, DrawCommand> OnDraw;
        internal Action<CaptureGeometry, int, int, string, bool> OnAiCursor;
        internal Action OnHideAiCursor;
        internal Func<string, bool, CancellationToken, Task<bool>> OnRequestApproval;
        internal Action<bool> OnBusyChanged;
        internal Action<LatencyTrace> OnTurnMetrics;
        internal Action<string> OnWorkModeChanged;

        internal void ScheduleLocalTimer(int seconds, string label)
        {
            int sec = Math.Max(5, Math.Min(86400, seconds));
            string tag = (label ?? "").Trim();
            string durText = AssistantAction.FormatDurationShort(sec);
            string doneDisplay = tag.Length > 0 ? (tag + " (" + durText + ")") : durText;

            Timer timer = null;
            timer = new Timer(delegate
            {
                lock (timerGate)
                {
                    if (timer != null)
                        activeTimers.Remove(timer);
                }
                try { if (timer != null) timer.Dispose(); } catch { }
                if (disposed) return;

                try { System.Media.SystemSounds.Exclamation.Play(); } catch { }
                string alert = L10n.F("StatusTimerDone", doneDisplay);
                if (OnTimerAlert != null)
                    OnTimerAlert(alert);
                else
                    EmitSubtitle(alert);
            }, null, sec * 1000, Timeout.Infinite);

            lock (timerGate)
            {
                if (disposed)
                {
                    try { timer.Dispose(); } catch { }
                    return;
                }
                activeTimers.Add(timer);
            }
        }

        internal void SetWorkMode(string mode)
        {
            string norm = AppConfig.NormalizeWorkMode(mode);
            config.WorkMode = norm;
            if (OnWorkModeChanged != null)
                OnWorkModeChanged(norm);
        }

        internal bool IsBusy
        {
            get { lock (runGate) { return activeCts != null; } }
        }

        internal int MemoryEpisodeCount
        {
            get { return Memory.EpisodeCount; }
        }

        internal int LearnedCount
        {
            get { return Learner.TotalLearnedCount; }
        }

        internal AgentOrchestrator(AppConfig appConfig)
        {
            config = appConfig;
            Memory.Load(config.MemoryMode);
            Learner.Load();
        }

        internal void ClearLearnedSkills()
        {
            Learner.Clear();
            NotifyLearnedCount();
        }

        private void NotifyLearnedCount()
        {
            if (OnLearnedCountChanged != null)
                OnLearnedCountChanged(Learner.TotalLearnedCount);
        }

        internal void SetMemoryMode(string mode)
        {
            config.MemoryMode = AppConfig.NormalizeMemoryMode(mode);
            if (config.MemoryMode == "disk" && Memory.EpisodeCount == 0)
            {
                Memory.Load("disk");
            }
            else
            {
                Memory.SetStorageMode(config.MemoryMode);
            }
            NotifyMemoryCount();
        }

        internal void ClearMemory()
        {
            Memory.Clear();
            NotifyMemoryCount();
        }

        internal string GetRecentSpeechContext()
        {
            var sb = new StringBuilder(160);
            try
            {
                string fgTitle = DesktopExecutor.GetForegroundWindowTitle();
                if (!string.IsNullOrEmpty(fgTitle))
                {
                    if (fgTitle.Length > 40) fgTitle = fgTitle.Substring(0, 40);
                    sb.Append(fgTitle).Append(". ");
                }
            }
            catch { }

            lock (history)
            {
                int start = Math.Max(0, history.Count - 2);
                for (int i = start; i < history.Count; i++)
                {
                    string t = (history[i].Text ?? "").Trim();
                    if (t.Length > 0)
                        sb.Append(t).Append(' ');
                }
            }
            string hints = Learner.BuildWhisperHintSuffix();
            if (!string.IsNullOrEmpty(hints))
                sb.Append(hints).Append(' ');
            string s = sb.ToString().Trim();
            return s.Length <= 110 ? s : s.Substring(s.Length - 110);
        }

        internal void StartScreenStream()
        {
            screenBuffer.Configure(config.MaxCaptureWidth, config.JpegQuality);
            screenBuffer.Start();
        }

        internal void StopScreenStream()
        {
            screenBuffer.Stop();
        }

        internal void ReconfigureStream()
        {
            screenBuffer.Configure(config.MaxCaptureWidth, config.JpegQuality);
        }

        internal void ClearHistory()
        {
            lock (history) { history.Clear(); }
        }

        internal void ResetPuzzle()
        {
            lock (puzzleGate)
            {
                activePuzzleParts.Clear();
                pendingFragments.Clear();
                waitingForMoreUtc = DateTime.MinValue;
            }
        }

        internal void CancelCurrent()
        {
            CancellationTokenSource cts;
            lock (runGate)
            {
                cts = activeCts;
                activeCts = null;
            }
            lock (puzzleGate)
            {
                if (!string.IsNullOrWhiteSpace(activeTurnGoal))
                {
                    lastInterruptedGoal = activeTurnGoal;
                    lastInterruptedProgress = activeTurnProgress;
                    lastInterruptedUtc = DateTime.UtcNow;
                }
            }
            if (cts != null)
            {
                try { cts.Cancel(); } catch { }
            }
            ResetPuzzle();
            if (OnHideAiCursor != null) OnHideAiCursor();
            if (OnBusyChanged != null) OnBusyChanged(false);
        }

        internal static bool IsResumeCommand(string text)
        {
            string norm = (text ?? "").Trim().ToLowerInvariant().TrimEnd('.', '!', '?', ',', '…');
            return ResumePhrases.Contains(norm);
        }

        private string ExpandResumeIfNeeded(string text)
        {
            if (!IsResumeCommand(text))
                return text;

            string goal = "";
            string prog = "";
            lock (puzzleGate)
            {
                if (!string.IsNullOrWhiteSpace(lastInterruptedGoal) &&
                    (DateTime.UtcNow - lastInterruptedUtc).TotalSeconds <= 90.0)
                {
                    goal = lastInterruptedGoal;
                    prog = lastInterruptedProgress;
                    lastInterruptedGoal = "";
                    lastInterruptedProgress = "";
                    lastInterruptedUtc = DateTime.MinValue;
                }
            }
            if (string.IsNullOrWhiteSpace(goal))
                return text;

            return "[RESUME INTERRUPTED TASK]: " + goal +
                   (string.IsNullOrWhiteSpace(prog) ? "" : ("\n[ALREADY DONE]: " + prog)) +
                   "\nContinue and finish this exact desktop task now. Do NOT play unrelated media.";
        }

        internal CapturedFrame SnapshotNow()
        {
            return screenBuffer.CaptureNow(config.MaxCaptureWidth, config.JpegQuality);
        }

        internal static bool IsStopCommand(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            string s = text.Trim().ToLowerInvariant();
            string cleaned = s.Replace('.', ' ').Replace(',', ' ').Replace('!', ' ').Replace('?', ' ')
                .Replace('…', ' ').Replace('—', ' ').Replace('-', ' ').Replace(':', ' ').Replace(';', ' ');
            string[] words = cleaned.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0 || words.Length > 3) return false;
            if (words.Length == 2 && words[0] == "не" && words[1] == "надо")
                return true;

            bool hasCoreStop = false;
            for (int i = 0; i < words.Length; i++)
            {
                string w = words[i];
                if (CoreStopWords.Contains(w))
                    hasCoreStop = true;
                else if (!AllowedStopModifiers.Contains(w))
                    return false;
            }
            return hasCoreStop;
        }

        internal static bool IsNewTaskSwitchCommand(string text)
        {
            string s = (text ?? "").Trim().ToLowerInvariant().TrimEnd('.', '!', '?', ',', '…');
            if (s.Length == 0) return false;
            if (FastReflexRouter.TryMatchInstantReflex(s) != null)
                return true;
            if (IsCorrectionFragment(s))
                return false;
            for (int i = 0; i < ContinuationPrefixes.Length; i++)
            {
                if (s.StartsWith(ContinuationPrefixes[i], StringComparison.Ordinal))
                    return false;
            }
            for (int i = 0; i < NewTaskPrefixes.Length; i++)
            {
                if (s.StartsWith(NewTaskPrefixes[i], StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        internal static bool GoalHasMoreWorkAfterLaunch(string goal)
        {
            string s = (goal ?? "").Trim().ToLowerInvariant();
            if (s.Length == 0) return false;
            string[] cues = new[]
            {
                " и ", "напиш", "нарис", "найд", "введ", "нажм", "сдела", "включ",
                "постав", "отправ", "поищ", "покаж", "выбер", "созда", "открой ",
                "write", "draw", "type", "search", "find", "click", "play"
            };
            for (int i = 0; i < cues.Length; i++)
            {
                if (cues[i] == "открой ")
                    continue;
                if (s.IndexOf(cues[i], StringComparison.Ordinal) >= 0)
                    return true;
            }
            string[] words = s.TrimEnd('.', '!', '?').Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            return words.Length >= 4;
        }

        internal static bool IsCorrectionFragment(string text)
        {
            string s = (text ?? "").Trim().ToLowerInvariant();
            if (s.Length == 0) return false;
            string[] cues = new[]
            {
                "нет ", "не туда", "не то", "подожди", "другой", "другую", "вместо",
                "лучше", "поменяй", "no ", "wait", "wrong", "instead"
            };
            if (s == "нет" || s == "no") return true;
            for (int i = 0; i < cues.Length; i++)
            {
                if (s.IndexOf(cues[i], StringComparison.Ordinal) >= 0)
                    return true;
            }
            return false;
        }

        internal static bool LooksIncompleteFragment(string text)
        {
            string s = (text ?? "").Trim();
            if (s.Length == 0) return false;
            if (s.EndsWith("...") || s.EndsWith("…") || s.EndsWith(",") || s.EndsWith("-") || s.EndsWith("—"))
                return true;

            string cleaned = s.TrimEnd('.', '!', '?', ',', ';', ':', '-', '—', '…').Trim();
            if (cleaned.Length == 0) return true;

            string[] words = cleaned.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return true;

            string last = words[words.Length - 1].ToLowerInvariant();
            if (DanglingWords.Contains(last))
                return true;

            if (words.Length <= 2)
            {
                bool allIntro = true;
                for (int i = 0; i < words.Length; i++)
                {
                    if (!IntroOnlyWords.Contains(words[i].ToLowerInvariant()))
                    {
                        allIntro = false;
                        break;
                    }
                }
                if (allIntro) return true;
            }
            return false;
        }

        internal async Task SubmitVoiceFragmentAsync(string fragment, Func<bool> isMicStillSpeaking, CapturedFrame preCaptured = null, long sttMs = 0)
        {
            string text = Learner.ApplyVoiceFixes((fragment ?? "").Trim());
            if (text.Length == 0) return;

            if (IsStopCommand(text))
            {
                CancelCurrent();
                EmitStatus(L10n.T("StatusStopped"));
                return;
            }

            string modeSwitch = FastReflexRouter.TryParseWorkModeSwitch(text);
            if (modeSwitch != null)
            {
                SetWorkMode(modeSwitch);
                config.Save();
                string msg = modeSwitch == "work" ? L10n.T("StatusModeWork") : L10n.T("StatusModeFlash");
                EmitStatus(msg);
                EmitSubtitle(msg);
                return;
            }

            // Skydive Barge-In / Instant Task Switch
            if (IsBusy)
            {
                if (WhisperServerHost.IsFillerOnly(text))
                    return;

                if (IsNewTaskSwitchCommand(text))
                {
                    bool wasExec = isExecutingActions;
                    EmitStatus(L10n.T("StatusSwitchingTask"));
                    EmitSubtitle("«" + text + "»");
                    CancelCurrent();
                    if (wasExec)
                        await Task.Delay(60).ConfigureAwait(false);
                    lock (puzzleGate)
                    {
                        activePuzzleParts.Clear();
                        activePuzzleParts.Add(text);
                        lastFragmentUtc = DateTime.UtcNow;
                    }
                    await RunGoalInternalAsync(text, true, preCaptured, true, sttMs).ConfigureAwait(false);
                    return;
                }

                if (IsCorrectionFragment(text))
                {
                    string fgProc = "";
                    try { fgProc = DesktopExecutor.GetForegroundProcessName(); } catch { }
                    Learner.RecordCorrection(fgProc, "last action", text);
                    NotifyLearnedCount();
                }

                if (!isExecutingActions)
                {
                    string prevGoal;
                    lock (puzzleGate) { prevGoal = activeTurnGoal; }
                    string merged = string.IsNullOrWhiteSpace(prevGoal) ? text : (prevGoal + " " + text).Trim();
                    EmitStatus(L10n.T("StatusBargeIn"));
                    CancelCurrent();
                    lock (puzzleGate)
                    {
                        activePuzzleParts.Clear();
                        activePuzzleParts.Add(merged);
                        lastFragmentUtc = DateTime.UtcNow;
                    }
                    await RunGoalInternalAsync(merged, true, preCaptured, true, sttMs).ConfigureAwait(false);
                    return;
                }

                lock (puzzleGate)
                {
                    pendingFragments.Enqueue(text);
                    lastFragmentUtc = DateTime.UtcNow;
                }
                if (OnPendingFragment != null) OnPendingFragment(text);
                return;
            }

            text = ExpandResumeIfNeeded(text);
            bool continuingWaitMore;
            lock (puzzleGate)
            {
                continuingWaitMore = activePuzzleParts.Count > 0 &&
                                     waitingForMoreUtc != DateTime.MinValue &&
                                     (DateTime.UtcNow - waitingForMoreUtc).TotalSeconds <= 15.0;
                if (!continuingWaitMore)
                {
                    activePuzzleParts.Clear();
                }
                waitingForMoreUtc = DateTime.MinValue;
                activePuzzleParts.Add(text);
                lastFragmentUtc = DateTime.UtcNow;
            }

            // Brief non-blocking stitch window ONLY when the sentence strictly looks cut off!
            // Never silently drop the user's goal if they briefly start speaking again.
            if (LooksIncompleteFragment(text))
            {
                EmitStatus(L10n.T("StatusStitching"));
                DateTime deadline = DateTime.UtcNow.AddMilliseconds(450);
                DateTime hardCap = DateTime.UtcNow.AddMilliseconds(2500);
                while (DateTime.UtcNow < deadline && DateTime.UtcNow < hardCap)
                {
                    if (IsBusy)
                        return;
                    await Task.Delay(70).ConfigureAwait(false);
                    bool speaking = isMicStillSpeaking != null && isMicStillSpeaking();
                    if (speaking)
                    {
                        deadline = DateTime.UtcNow.AddMilliseconds(400);
                    }
                    lock (puzzleGate)
                    {
                        if (pendingFragments.Count > 0)
                        {
                            while (pendingFragments.Count > 0)
                                activePuzzleParts.Add(pendingFragments.Dequeue());
                            lastFragmentUtc = DateTime.UtcNow;
                            deadline = DateTime.UtcNow.AddMilliseconds(350);
                        }
                    }
                }
            }

            string combinedGoal;
            lock (puzzleGate)
            {
                while (pendingFragments.Count > 0)
                    activePuzzleParts.Add(pendingFragments.Dequeue());
                combinedGoal = string.Join(" ", activePuzzleParts.ToArray()).Trim();
            }

            await RunGoalInternalAsync(combinedGoal, true, preCaptured, false, sttMs).ConfigureAwait(false);
        }

        internal async Task RunGoalAsync(string userGoal, bool isLiveVoice, CapturedFrame preCaptured = null, long sttMs = 0)
        {
            string prompt = Learner.ApplyVoiceFixes((userGoal ?? "").Trim());
            if (prompt.Length == 0) return;

            string modeSwitch = FastReflexRouter.TryParseWorkModeSwitch(prompt);
            if (modeSwitch != null)
            {
                SetWorkMode(modeSwitch);
                config.Save();
                string msg = modeSwitch == "work" ? L10n.T("StatusModeWork") : L10n.T("StatusModeFlash");
                EmitStatus(msg);
                EmitSubtitle(msg);
                return;
            }

            if (isLiveVoice && IsBusy)
            {
                await SubmitVoiceFragmentAsync(prompt, null, preCaptured, sttMs).ConfigureAwait(false);
                return;
            }

            prompt = ExpandResumeIfNeeded(prompt);
            lock (puzzleGate)
            {
                activePuzzleParts.Clear();
                pendingFragments.Clear();
                waitingForMoreUtc = DateTime.MinValue;
                activePuzzleParts.Add(prompt);
            }
            await RunGoalInternalAsync(prompt, isLiveVoice, preCaptured, true, sttMs).ConfigureAwait(false);
        }

        private async Task RunGoalInternalAsync(string initialGoal, bool isLiveVoice, CapturedFrame preCaptured, bool interruptPrevious, long sttMs)
        {
            string apiKey = config.GetApiKey();
            bool isLocal = config.BaseUrl.StartsWith("http://localhost", StringComparison.OrdinalIgnoreCase) ||
                           config.BaseUrl.StartsWith("http://127.0.0.1", StringComparison.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(apiKey) && !isLocal)
            {
                EmitStatus(L10n.T("ErrNoKey"));
                return;
            }

            if (interruptPrevious)
                CancelCurrent();

            var cts = new CancellationTokenSource();
            lock (runGate)
            {
                if (disposed) return;
                if (activeCts != null && !interruptPrevious)
                {
                    // Another turn grabbed the slot; push text to pending queue instead of aborting
                    lock (puzzleGate) { pendingFragments.Enqueue(initialGoal); }
                    if (OnPendingFragment != null) OnPendingFragment(initialGoal);
                    return;
                }
                activeCts = cts;
            }

            CancellationToken token = cts.Token;
            if (OnBusyChanged != null) OnBusyChanged(true);

            try
            {
                await ExecuteLoopAsync(initialGoal, apiKey, isLiveVoice, preCaptured, sttMs, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                bool showStopped;
                lock (runGate) { showStopped = activeCts == null || ReferenceEquals(activeCts, cts); }
                if (showStopped)
                    EmitStatus(L10n.T("StatusStopped"));
            }
            catch (ApiException ex)
            {
                EmitStatus(ex.Message);
                EmitSubtitle(ex.Message);
            }
            catch (Exception ex)
            {
                EmitStatus(ex.Message);
            }
            finally
            {
                bool isOwner = false;
                lock (runGate)
                {
                    if (ReferenceEquals(activeCts, cts))
                    {
                        activeCts = null;
                        isOwner = true;
                    }
                }
                if (isOwner)
                {
                    isExecutingActions = false;
                    lock (puzzleGate) { activeTurnGoal = ""; }
                    if (OnHideAiCursor != null) OnHideAiCursor();
                    if (OnBusyChanged != null) OnBusyChanged(false);
                }
                cts.Dispose();
            }
        }

        internal static bool ShouldSelfVerifyBatch(IList<AssistantAction> actions, out int focusX, out int focusY)
        {
            focusX = 500;
            focusY = 500;
            if (actions == null || actions.Count == 0)
                return false;

            bool hasInteractive = false;
            for (int i = 0; i < actions.Count; i++)
            {
                AssistantAction a = actions[i];
                if (a == null) continue;
                if (a.Type == ActionType.WaitForScreen || a.Type == ActionType.SetTimer ||
                    a.Type == ActionType.KeyHold || a.Type == ActionType.MouseMoveRel)
                {
                    continue;
                }
                if (a.Type == ActionType.CloseWindow || a.Type == ActionType.MinimizeWindow ||
                    a.Type == ActionType.MaximizeWindow || a.Type == ActionType.LaunchApp ||
                    a.Type == ActionType.FocusWindow || a.Type == ActionType.OpenUrl)
                {
                    return false;
                }
                if (a.Type == ActionType.Click || a.Type == ActionType.DoubleClick ||
                    a.Type == ActionType.Drag || a.Type == ActionType.Stroke ||
                    a.Type == ActionType.TypeText || a.Type == ActionType.ClipboardPaste ||
                    a.Type == ActionType.UiInvoke || a.Type == ActionType.UiSetValue)
                {
                    hasInteractive = true;
                }
                if (a.HasPoint)
                {
                    focusX = a.X;
                    focusY = a.Y;
                }
            }
            return hasInteractive;
        }

        internal static bool ShouldTriggerGoalVerify(
            bool isWorkMode,
            bool mustContinue,
            bool isBlocked,
            bool userIntervened,
            bool hasPendingFragments,
            int step,
            int maxSteps,
            int executedCount,
            int lastTurnActionCount,
            bool goalVerifiedOnce,
            bool hasRemainingPlanSteps,
            int planNudges,
            out bool isPlanNudge)
        {
            isPlanNudge = false;
            if (!isWorkMode || mustContinue || isBlocked || userIntervened || hasPendingFragments || step >= maxSteps)
                return false;
            if (hasRemainingPlanSteps && planNudges < 2)
            {
                isPlanNudge = true;
                return true;
            }
            if (!goalVerifiedOnce && executedCount > 0 && lastTurnActionCount > 0)
                return true;
            return false;
        }

        internal static string BuildToolBatchSignature(IList<ToolRequest> tools)
        {
            if (tools == null || tools.Count == 0)
                return "";
            var sb = new StringBuilder(128);
            for (int i = 0; i < tools.Count; i++)
            {
                ToolRequest tr = tools[i];
                if (tr == null) continue;
                if (sb.Length > 0) sb.Append(";;");
                int textLen = tr.Text != null ? tr.Text.Length : 0;
                sb.Append(tr.Type ?? "").Append('|')
                  .Append((tr.Path ?? "").Trim()).Append('|')
                  .Append((tr.DestPath ?? "").Trim()).Append('|')
                  .Append((tr.Query ?? "").Trim()).Append('|')
                  .Append((tr.Url ?? "").Trim()).Append('|')
                  .Append((tr.Id ?? "").Trim()).Append('|')
                  .Append((tr.Mode ?? "").Trim()).Append('|')
                  .Append(tr.X).Append(',').Append(tr.Y).Append(',').Append(tr.W).Append(',').Append(tr.H).Append('|')
                  .Append("len=").Append(textLen);
            }
            return sb.ToString();
        }

        internal static string DescribeToolForLog(ToolRequest tr, string result)
        {
            if (tr == null) return "";
            string type = tr.Type ?? "tool";
            string arg = "";
            if (type == "file_move")
                arg = (tr.Path ?? "") + " -> " + (tr.DestPath ?? "");
            else if (!string.IsNullOrEmpty(tr.Path))
                arg = tr.Path;
            else if (!string.IsNullOrEmpty(tr.Query))
                arg = tr.Query;
            else if (!string.IsNullOrEmpty(tr.Url))
                arg = tr.Url;
            else if (!string.IsNullOrEmpty(tr.Id))
                arg = tr.Id;
            else if (type == "zoom_region")
                arg = tr.X + "," + tr.Y + " " + tr.W + "x" + tr.H;
            else if (type == "wait_for_screen")
                arg = string.IsNullOrEmpty(tr.Mode) ? "settle" : tr.Mode;
            if (arg.Length > 80) arg = arg.Substring(0, 77) + "...";

            string body = (result ?? "").Trim();
            string status = "OK";
            int errIdx = body.IndexOf("ERROR:", StringComparison.OrdinalIgnoreCase);
            if (errIdx >= 0)
            {
                string errText = body.Substring(errIdx).Replace('\r', ' ').Replace('\n', ' ').Trim();
                if (errText.Length > 90) errText = errText.Substring(0, 87) + "...";
                status = errText;
            }
            else if (body.IndexOf("Blocked by current safety mode", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                status = "BLOCKED (safety)";
            }

            return arg.Length > 0
                ? (type + "(" + arg + ") -> " + status)
                : (type + "() -> " + status);
        }

        private async Task ExecuteLoopAsync(string initialGoal, string apiKey, bool isLiveVoice, CapturedFrame preCaptured, long sttMs, CancellationToken token)
        {
            string activeWorkMode = AppConfig.NormalizeWorkMode(config.WorkMode);
            string combinedGoal = initialGoal;
            string currentPrompt = initialGoal;
            bool isCraftTurn = (activeWorkMode == "work");
            int maxSteps = isCraftTurn
                ? Math.Max(36, Math.Min(48, Math.Max(config.MaxMacroSteps, 36)))
                : Math.Max(1, Math.Min(20, config.MaxMacroSteps));
            int maxToolFollowUps = isCraftTurn ? 24 : 6;
            lock (puzzleGate) { activeTurnGoal = initialGoal; activeTurnProgress = ""; }
            int toolFollowUps = 0;
            int autoVerifyRetries = 0;
            int planNudges = 0;
            bool goalVerifiedOnce = false;
            string lastWaitReport = "";
            var toolHistory = new List<string>();
            string lastToolSig = "";
            int repeatToolCount = 0;
            var planState = new TaskPlanState();
            ZoomCropFrame pendingZoomFrame = null;
            CapturedFrame reusableNextFrame = null;
            var executedLog = new List<string>();
            var collectedWebFacts = new StringBuilder(1024);
            string lastAssistantCaption = "";
            var trace = new LatencyTrace(isLiveVoice ? "voice" : "text", config.ModelId, sttMs);
            trace.WorkMode = isCraftTurn ? "work" : "flash";

            for (int step = 1; step <= maxSteps; step++)
            {
                token.ThrowIfCancellationRequested();
                if (arbitrator.PollDoubleEscape())
                    throw new OperationCanceledException();

                bool preLaunchRan = false;
                // Step 1 ultra-fast local reflexes (0 ms API cost, zero screen capture!)
                if (step == 1 && config.AllowDesktopControl && config.Safety != SafetyLevel.RequestReview)
                {
                    Stopwatch reflexWatch = Stopwatch.StartNew();
                    ReflexMatch reflex = FastReflexRouter.TryMatchInstantReflex(combinedGoal);
                    trace.ReflexMs += reflexWatch.ElapsedMilliseconds;
                    if (reflex != null)
                    {
                        trace.UsedReflex = true;
                        trace.Route = "reflex";
                        EmitStatus(L10n.T("StatusReflex"));
                        EmitSubtitle(reflex.Caption);
                        if (reflex.Action.Type == ActionType.SetTimer)
                        {
                            ScheduleLocalTimer(reflex.Action.WaitMs, reflex.Action.Text);
                        }
                        else
                        {
                            bool dummyIntervened;
                            CaptureGeometry reflexGeom = reflex.Action.HasPoint
                                ? ScreenCapture.GetPrimaryGeometry(config.MaxCaptureWidth)
                                : null;
                            Stopwatch execReflexWatch = Stopwatch.StartNew();
                            isExecutingActions = true;
                            try
                            {
                                await Task.Run(() =>
                                {
                                    DesktopExecutor.ExecuteBatch(
                                        new[] { reflex.Action },
                                        reflexGeom,
                                        arbitrator,
                                        config.ZeroStealCursor,
                                        null,
                                        out dummyIntervened,
                                        token);
                                }, token).ConfigureAwait(false);
                            }
                            finally { isExecutingActions = false; }
                            trace.ExecMs += execReflexWatch.ElapsedMilliseconds;
                            screenBuffer.InvalidateCache();
                        }
                        trace.ActionsCount += 1;
                        executedLog.Add(reflex.Action.Describe());
                        lock (puzzleGate) { activeTurnProgress = string.Join("; ", executedLog.ToArray()); }
                        Learner.RecordSuccess(DesktopExecutor.GetForegroundProcessName(), combinedGoal, new[] { reflex.Action });
                        NotifyLearnedCount();
                        RecordCurrentEpisode(combinedGoal, reflex.Caption, executedLog, "");
                        EmitStatus(isLiveVoice ? L10n.T("StatusLive") : L10n.T("StatusDone"));
                        FinalizeMetrics(trace);
                        return;
                    }

                    // Speculative pre-launch for compound commands ("зайди в Paint и напиши Привет") or implicit Paint draws -> saves 1 whole API turn!
                    Stopwatch preMatchWatch = Stopwatch.StartNew();
                    string preApp = FastReflexRouter.TryExtractPreLaunchApp(combinedGoal);
                    trace.ReflexMs += preMatchWatch.ElapsedMilliseconds;
                    if (!string.IsNullOrEmpty(preApp))
                    {
                        bool isPaint = string.Equals(preApp, "mspaint", StringComparison.OrdinalIgnoreCase);
                        bool alreadyFg = DesktopExecutor.IsAppForeground(preApp);
                        if (!alreadyFg)
                        {
                            preLaunchRan = true;
                            trace.Route = "prelaunch+api";
                            if (isPaint)
                            {
                                string plMsg = L10n.T("StatusPrelaunchPaint");
                                EmitStatus(plMsg);
                                EmitSubtitle(plMsg);
                            }
                            else
                            {
                                EmitStatus(L10n.F("StatusPrelaunchApp", preApp));
                            }
                            Stopwatch preLaunchWatch = Stopwatch.StartNew();
                            bool launched;
                            isExecutingActions = true;
                            try
                            {
                                launched = await Task.Run(() =>
                                {
                                    bool ok = DesktopExecutor.LaunchOrFocusAppPublic(preApp, arbitrator, token);
                                    if (ok && isPaint && isCraftTurn)
                                    {
                                        DesktopExecutor.MaximizeWindowSafe("mspaint");
                                        Thread.Sleep(150);
                                    }
                                    return ok;
                                }, token).ConfigureAwait(false);
                            }
                            finally { isExecutingActions = false; }
                            trace.ExecMs += preLaunchWatch.ElapsedMilliseconds;
                            if (launched)
                            {
                                screenBuffer.InvalidateCache();
                                executedLog.Add(L10n.F("ActionLaunchApp", preApp));
                                lock (puzzleGate) { activeTurnProgress = string.Join("; ", executedLog.ToArray()); }
                                preCaptured = null; // force fresh capture of the newly opened app window!
                                currentPrompt = "[ACTIVE GOAL]: " + combinedGoal +
                                                "\n[PROGRESS SO FAR]:\n- " + string.Join("\n- ", executedLog.ToArray()) +
                                                "\n[NEXT]: The target app is NOW open on screen. Complete the remaining part of [ACTIVE GOAL] immediately with <batch>. Do NOT call launch_app again.";
                                if (isPaint)
                                {
                                    if (isCraftTurn)
                                    {
                                        currentPrompt = currentPrompt +
                                                        "\n[PAINT ACTIVE — WORK MODE]: Paint is open and maximized on screen. Do NOT rush into 1 turn. Work layer by layer (Step 1: main silhouette/walls/base shapes; Step 2: roof/structure/key parts; Step 3+: windows, doors, fine details, colors/Fill bucket, scenery, final polish). Use real mouse actions in <batch> and emit <action>{\"type\":\"continue\"}</action> after each layer so you inspect the updated canvas and keep refining until genuinely detailed.";
                                    }
                                    else
                                    {
                                        currentPrompt = currentPrompt +
                                                        "\n[PAINT ACTIVE]: Paint canvas is ready on screen right now. Emit ONE <batch> with real mouse actions (click Shape tool + wait 150 + drag on canvas, OR stroke polyline on the white canvas) to finish drawing in this single turn. Do NOT use <draw> overlay tags.";
                                    }
                                }
                            }
                        }
                        else if (isPaint && isCraftTurn)
                        {
                            // Paint is already foreground in Work mode — maximize canvas immediately
                            isExecutingActions = true;
                            try
                            {
                                await Task.Run(() =>
                                {
                                    DesktopExecutor.MaximizeWindowSafe("mspaint");
                                    Thread.Sleep(150);
                                }, token).ConfigureAwait(false);
                            }
                            finally { isExecutingActions = false; }
                            screenBuffer.InvalidateCache();
                            preCaptured = null;
                        }
                    }
                }

                // Speculative DuckDuckGo Pre-Search (runs in parallel with screen capture & context assembly!)
                Task<string> preSearchTask = null;
                Stopwatch preSearchWatch = null;
                string preSearchQuery = null;
                if (step == 1 && !preLaunchRan && executedLog.Count == 0 && config.AllowWebSearch)
                {
                    preSearchQuery = FastReflexRouter.TryExtractPreSearchQuery(combinedGoal);
                    if (!string.IsNullOrEmpty(preSearchQuery))
                    {
                        preSearchWatch = Stopwatch.StartNew();
                        EmitStatus(L10n.F("StatusSearching", preSearchQuery));
                        preSearchTask = WebResearchTool.SearchAsync(preSearchQuery, 5, token);
                    }
                }

                // Absorb any pending voice fragments before capturing / sending next step
                string newlyStitched = DrainPendingIntoPuzzle(ref combinedGoal);
                if (!string.IsNullOrEmpty(newlyStitched) && step > 1)
                {
                    currentPrompt = currentPrompt + "\n[USER ADDED TO REQUEST]: " + newlyStitched +
                                    "\nFull combined goal: " + combinedGoal;
                }

                bool skipScreenForPreSearch = (preSearchTask != null && !FastReflexRouter.HasVisualCue(combinedGoal));
                bool textOnly = skipScreenForPreSearch || (step == 1 && executedLog.Count == 0 && FastReflexRouter.CanUseTextOnlyPath(combinedGoal));
                CapturedFrame frame = null;
                CaptureGeometry geom = null;
                string memoryIndex = "";
                string fgProc = "";
                string learnedContext = "";
                string desktopContext = "";
                string uiTreeContext = "";
                int uiaBudgetMs, uiaMaxNodes;
                DeviceProfile.ComputeUiTreeBudget(
                    DeviceProfile.Current.CpuCores, DeviceProfile.Current.IsOnBattery(), out uiaBudgetMs, out uiaMaxNodes);

                if (textOnly)
                {
                    if (preSearchTask != null)
                        trace.Route = "presearch+api";
                    else
                        trace.Route = "api_text";

                    Stopwatch ctxWatch = Stopwatch.StartNew();
                    memoryIndex = Memory.BuildCompressedIndexPrompt(20, config.UiLanguage);
                    fgProc = DesktopExecutor.GetForegroundProcessName();
                    learnedContext = Learner.BuildPromptContext(fgProc);
                    desktopContext = DesktopExecutor.GetDesktopContextSummary();
                    trace.ContextMs += ctxWatch.ElapsedMilliseconds;
                }
                else
                {
                    if (reusableNextFrame != null)
                    {
                        frame = reusableNextFrame;
                        reusableNextFrame = null;
                        trace.ScreenCacheHit = true;
                        geom = frame.Geometry;
                    }
                    else if (step == 1 && preCaptured != null)
                    {
                        frame = preCaptured;
                        trace.ScreenCacheHit = true;
                        geom = frame.Geometry;
                    }

                    Stopwatch ctxWatch = Stopwatch.StartNew();
                    memoryIndex = Memory.BuildCompressedIndexPrompt(20, config.UiLanguage);
                    fgProc = DesktopExecutor.GetForegroundProcessName();
                    learnedContext = Learner.BuildPromptContext(fgProc);
                    desktopContext = DesktopExecutor.GetDesktopContextSummary(geom);

                    if (frame != null)
                    {
                        Task<string> uiTreeTask = config.AllowDesktopControl
                            ? UiTreeInspector.CaptureForegroundUiTreeAsync(geom, uiaBudgetMs, uiaMaxNodes, token)
                            : Task.FromResult("");
                        Task<string> cursorTask = UiTreeInspector.CaptureCursorContextAsync(geom, 60, token);
                        Task<string> focusTask = config.AllowDesktopControl
                            ? UiTreeInspector.CaptureFocusedElementContextAsync(geom, 55, token)
                            : Task.FromResult("");
                        await Task.WhenAll(uiTreeTask, cursorTask, focusTask).ConfigureAwait(false);
                        uiTreeContext = uiTreeTask.Result ?? "";
                        string cursorContext = cursorTask.Result ?? "";
                        if (!string.IsNullOrEmpty(cursorContext))
                            desktopContext = desktopContext + " | " + cursorContext;
                        string focusContext = focusTask.Result ?? "";
                        if (!string.IsNullOrEmpty(focusContext))
                            desktopContext = desktopContext + " | " + focusContext;
                        trace.ContextMs += ctxWatch.ElapsedMilliseconds;
                    }
                    else
                    {
                        CaptureGeometry fastGeom = ScreenCapture.GetPrimaryGeometry(config.MaxCaptureWidth);
                        desktopContext = DesktopExecutor.GetDesktopContextSummary(fastGeom);
                        Stopwatch capWatch = Stopwatch.StartNew();
                        bool captureCacheHit = false;
                        long captureElapsed = 0;
                        int stepCopy = step;

                        Task<CapturedFrame> captureTask = Task.Run(() =>
                        {
                            bool hit;
                            CapturedFrame f = screenBuffer.CaptureNow(config.MaxCaptureWidth, config.JpegQuality, stepCopy == 1, out hit);
                            captureCacheHit = hit;
                            captureElapsed = capWatch.ElapsedMilliseconds;
                            return f;
                        }, token);

                        Task<string> uiTreeTask = config.AllowDesktopControl
                            ? UiTreeInspector.CaptureForegroundUiTreeAsync(fastGeom, uiaBudgetMs, uiaMaxNodes, token)
                            : Task.FromResult("");
                        Task<string> cursorTask = UiTreeInspector.CaptureCursorContextAsync(fastGeom, 60, token);
                        Task<string> focusTask = config.AllowDesktopControl
                            ? UiTreeInspector.CaptureFocusedElementContextAsync(fastGeom, 55, token)
                            : Task.FromResult("");

                        await Task.WhenAll(captureTask, uiTreeTask, cursorTask, focusTask).ConfigureAwait(false);

                        frame = captureTask.Result;
                        if (step == 1)
                            trace.ScreenCacheHit = captureCacheHit;
                        trace.CaptureMs += captureElapsed;
                        geom = frame.Geometry;

                        uiTreeContext = uiTreeTask.Result ?? "";
                        string cursorContext = cursorTask.Result ?? "";
                        if (!string.IsNullOrEmpty(cursorContext))
                            desktopContext = desktopContext + " | " + cursorContext;
                        string focusContext = focusTask.Result ?? "";
                        if (!string.IsNullOrEmpty(focusContext))
                            desktopContext = desktopContext + " | " + focusContext;
                        trace.ContextMs += ctxWatch.ElapsedMilliseconds;
                    }
                }

                // Auto-Cursor 1:1 Hi-Res Loupe when the user points and says "тут / здесь / сюда / look here"
                if (step == 1 && !textOnly && geom != null && pendingZoomFrame == null && FastReflexRouter.HasCursorDeicticCue(combinedGoal))
                {
                    System.Drawing.Point physCur = DesktopExecutor.GetCursorPhysicalPosition();
                    int cx, cy;
                    if (UiTreeInspector.NormalizePhysicalPoint(physCur.X, physCur.Y, geom, out cx, out cy))
                    {
                        pendingZoomFrame = ScreenCapture.CaptureZoomRegion(geom, cx, cy, 220, 220, 640, 85);
                    }
                }

                if (preSearchTask != null)
                {
                    string preResult = "";
                    try { preResult = await preSearchTask.ConfigureAwait(false); }
                    catch (OperationCanceledException) { throw; }
                    catch { preResult = ""; }
                    if (preSearchWatch != null)
                        trace.ToolMs += preSearchWatch.ElapsedMilliseconds;
                    if (!string.IsNullOrWhiteSpace(preResult))
                    {
                        if (collectedWebFacts.Length < 1800) collectedWebFacts.Append(preResult).Append("\n");
                        if (!preLaunchRan && trace.Route == "api")
                            trace.Route = "presearch+api";
                        currentPrompt = currentPrompt +
                                        "\n\n[PRE-SEARCH RESULTS (DuckDuckGo)]\n" + preResult +
                                        "\n[/PRE-SEARCH RESULTS]\nAnswer concisely using these fresh results. Do NOT call web_search again unless the answer is missing.";
                    }
                }

                if (step == 1 && isCraftTurn && currentPrompt.IndexOf("[WORK MODE", StringComparison.Ordinal) < 0 &&
                    currentPrompt.IndexOf("WORK MODE]", StringComparison.Ordinal) < 0)
                {
                    currentPrompt = "[WORK MODE — Step 1/" + maxSteps + "]: Quality and visual precision matter more than speed. Plan cleanly, verify each step on screen, and emit <action>{\"type\":\"continue\"}</action> until every detail is truly complete.\n" + currentPrompt;
                }

                EmitStatus(isCraftTurn ? L10n.F("StatusWorkStep", step, maxSteps) : L10n.T("StatusThinking"));

                string activeModel = (!string.IsNullOrWhiteSpace(config.SmartModelId) &&
                                      FastReflexRouter.ShouldUseSmartModel(combinedGoal, step, activeWorkMode))
                    ? config.SmartModelId.Trim()
                    : config.ModelId;
                trace.ModelId = activeModel;
                trace.UsedApi = true;
                trace.Steps = step;
                CaptureGeometry liveGeom = geom ?? ScreenCapture.GetPrimaryGeometry(config.MaxCaptureWidth);
                bool canStreamExec = config.AllowDesktopControl && config.Safety != SafetyLevel.RequestReview;
                var liveExecGate = new object();
                Task liveExecChain = Task.FromResult(0);
                int liveExecutedCount = 0;
                bool liveStopped = false;
                bool liveUserIntervened = false;
                bool liveBatchHadLaunch = false;
                long liveExecMs = 0;
                ActionType prevLiveType = ActionType.None;
                System.Drawing.Point liveFinalPos = DesktopExecutor.GetCursorPhysicalPosition();
                var liveExecutedDescs = new List<string>();

                Action<AssistantAction> handleLiveAction = liveAct =>
                {
                    if (liveAct == null) return;
                    if (liveAct.Type == ActionType.WaitForScreen || liveAct.Type == ActionType.SetTimer)
                    {
                        lock (liveExecGate) { liveStopped = true; }
                        return;
                    }
                    if (liveAct.HasPoint && OnAiCursor != null)
                        OnAiCursor(liveGeom, liveAct.X, liveAct.Y, liveAct.Label, false);

                    if (!canStreamExec) return;

                    lock (liveExecGate)
                    {
                        if (liveStopped || liveUserIntervened || token.IsCancellationRequested || HasPendingCorrection())
                        {
                            liveStopped = true;
                            return;
                        }
                        if (config.Safety == SafetyLevel.Auto && DesktopExecutor.IsDangerousAction(liveAct, liveGeom))
                        {
                            liveStopped = true;
                            return;
                        }

                        AssistantAction capturedAct = liveAct;
                        liveExecChain = liveExecChain.ContinueWith(prev => RunLiveActionAsync(
                            capturedAct,
                            liveGeom,
                            liveExecGate,
                            () => liveStopped || liveUserIntervened || token.IsCancellationRequested,
                            () =>
                            {
                                lock (liveExecGate) { return prevLiveType; }
                            },
                            (elapsedMs, newPos, hadLaunch, intervened) =>
                            {
                                lock (liveExecGate)
                                {
                                    liveExecMs += elapsedMs;
                                    liveFinalPos = newPos;
                                    prevLiveType = capturedAct.Type;
                                    if (hadLaunch) liveBatchHadLaunch = true;
                                    if (intervened)
                                    {
                                        liveUserIntervened = true;
                                        liveStopped = true;
                                    }
                                    liveExecutedCount++;
                                    liveExecutedDescs.Add(capturedAct.Describe());
                                }
                            },
                            () =>
                            {
                                lock (liveExecGate) { liveStopped = true; }
                            },
                            token), TaskScheduler.Default).Unwrap();
                    }
                };

                Stopwatch apiWatch = Stopwatch.StartNew();
                ParsedReply reply = null;
                System.Runtime.ExceptionServices.ExceptionDispatchInfo streamError = null;
                int firstTokenFlag = 0;
                int stepForHb = step;
                using (var hbCts = CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    CancellationToken hbToken = hbCts.Token;
                    Task hbTask = Task.Run(async () =>
                    {
                        try
                        {
                            while (!hbToken.IsCancellationRequested && Interlocked.CompareExchange(ref firstTokenFlag, 0, 0) == 0)
                            {
                                await Task.Delay(1000, hbToken).ConfigureAwait(false);
                                if (hbToken.IsCancellationRequested || Interlocked.CompareExchange(ref firstTokenFlag, 0, 0) != 0)
                                    break;
                                string elapsed = (apiWatch.ElapsedMilliseconds / 1000.0).ToString("0", CultureInfo.InvariantCulture);
                                EmitStatus(isCraftTurn
                                    ? L10n.F("StatusWorkWaitingModel", stepForHb, maxSteps, elapsed)
                                    : L10n.F("StatusWaitingModel", elapsed));
                            }
                        }
                        catch { }
                    });
                    GC.KeepAlive(hbTask);
                    try
                    {
                        ZoomCropFrame stepZoom = pendingZoomFrame;
                        pendingZoomFrame = null;
                        if (stepZoom != null)
                            trace.UsedZoom = true;

                        reply = await ApiClient.StreamStepAsync(
                            config.BaseUrl,
                            activeModel,
                            apiKey,
                            config.UiLanguage,
                            config.AllowDesktopControl,
                            config.AllowWebSearch,
                            memoryIndex,
                            learnedContext,
                            desktopContext,
                            uiTreeContext,
                            SnapshotHistory(),
                            currentPrompt,
                            frame,
                            visible => EmitSubtitle(visible),
                            drawCmd =>
                            {
                                if (OnDraw != null)
                                    OnDraw(liveGeom, drawCmd);
                            },
                            handleLiveAction,
                            ttftMs =>
                            {
                                Interlocked.Exchange(ref firstTokenFlag, 1);
                                if (trace.ApiTtftMs < 0)
                                    trace.ApiTtftMs = ttftMs;
                                EmitStatus(L10n.F("StatusStreamingTimed", (ttftMs / 1000.0).ToString("0.0", CultureInfo.InvariantCulture)));
                            },
                            isCraftTurn,
                            stepZoom,
                            token).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        streamError = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex);
                    }
                    finally
                    {
                        try { hbCts.Cancel(); } catch { }
                    }
                }

                Task chainToAwait;
                lock (liveExecGate)
                {
                    liveStopped = true;
                    chainToAwait = liveExecChain;
                }
                try { await chainToAwait.ConfigureAwait(false); }
                catch { }
                finally { isExecutingActions = false; }

                if (streamError != null)
                    streamError.Throw();
                trace.ApiTotalMs += apiWatch.ElapsedMilliseconds;
                trace.ActionsCount += reply.Actions.Count;
                trace.DrawsCount += reply.Draws.Count;
                if (trace.ApiTtftMs < 0 && reply.TtftMs >= 0)
                    trace.ApiTtftMs = reply.TtftMs;

                int executedLive;
                bool intervenedLive;
                bool launchedLive;
                long elapsedLiveMs;
                System.Drawing.Point finalPosLive;
                List<string> descsLive;
                lock (liveExecGate)
                {
                    executedLive = liveExecutedCount;
                    intervenedLive = liveUserIntervened;
                    launchedLive = liveBatchHadLaunch;
                    elapsedLiveMs = liveExecMs;
                    finalPosLive = liveFinalPos;
                    descsLive = new List<string>(liveExecutedDescs);
                }

                if (executedLive > 0)
                {
                    trace.ExecMs += elapsedLiveMs;
                    screenBuffer.InvalidateCache();
                    for (int i = 0; i < descsLive.Count; i++)
                        executedLog.Add(descsLive[i]);
                    lock (puzzleGate) { activeTurnProgress = string.Join("; ", executedLog.ToArray()); }
                }

                if (intervenedLive)
                {
                    RecordCurrentEpisode(combinedGoal, lastAssistantCaption, executedLog, collectedWebFacts.ToString());
                    EmitStatus(L10n.T("StatusUserTookOver"));
                    FinalizeMetrics(trace);
                    return;
                }

                token.ThrowIfCancellationRequested();

                if (reply.IsIgnored && isLiveVoice)
                {
                    EmitStatus(L10n.T("StatusLive"));
                    return;
                }

                if (reply.WantsMoreInput && isLiveVoice)
                {
                    // Keep puzzle open so the next spoken fragment joins seamlessly
                    lock (puzzleGate) { waitingForMoreUtc = DateTime.UtcNow; }
                    if (!string.IsNullOrWhiteSpace(reply.DisplayText))
                        EmitSubtitle(reply.DisplayText);
                    EmitStatus(L10n.T("StatusWaitMore"));
                    return;
                }

                if (reply.Plan != null)
                {
                    planState.ApplyUpdate(reply.Plan);
                    if (isCraftTurn && planState.HasRemainingSteps())
                        EmitStatus(planState.FormatStatusText());
                }

                if (!string.IsNullOrWhiteSpace(reply.DisplayText))
                {
                    lastAssistantCaption = reply.DisplayText;
                    EmitSubtitle(reply.DisplayText);
                }

                // 1. Fast built-in tools run in parallel via Task.WhenAll
                if (reply.Tools.Count > 0 && toolFollowUps < maxToolFollowUps)
                {
                    Stopwatch toolWatch = Stopwatch.StartNew();
                    int toolCount = reply.Tools.Count;
                    var toolTasks = new Task<string>[toolCount];
                    var toolFacts = new string[toolCount];
                    var toolRan = new bool[toolCount];
                    bool statusShown = false;
                    Task fsChain = Task.FromResult(0);
                    bool anyOpenedPath = false;

                    for (int t = 0; t < toolCount; t++)
                    {
                        token.ThrowIfCancellationRequested();
                        ToolRequest tr = reply.Tools[t];
                        ToolRequest trCopy = tr;
                        int idx = t;
                        if (tr.Type == "memory_expand")
                        {
                            if (!statusShown) { EmitStatus(L10n.T("StatusMemoryRecall")); statusShown = true; }
                            toolRan[idx] = true;
                            toolTasks[idx] = Task.Run(() =>
                            {
                                string expanded = Memory.ExpandEpisode(tr.Id);
                                return "[MEMORY EXPAND " + tr.Id + "]\n" + expanded + "\n\n";
                            }, token);
                        }
                        else if (tr.Type == "memory_search")
                        {
                            if (!statusShown) { EmitStatus(L10n.T("StatusMemoryRecall")); statusShown = true; }
                            toolRan[idx] = true;
                            toolTasks[idx] = Task.Run(() =>
                            {
                                string found = Memory.SearchEpisodes(tr.Query, 4);
                                return "[MEMORY SEARCH: " + tr.Query + "]\n" + found + "\n\n";
                            }, token);
                        }
                        else if (tr.Type == "web_search" && config.AllowWebSearch)
                        {
                            EmitStatus(L10n.F("StatusSearching", tr.Query));
                            statusShown = true;
                            toolRan[idx] = true;
                            toolTasks[idx] = WebResearchTool.SearchAsync(tr.Query, 5, token).ContinueWith(task =>
                            {
                                string res = task.Result ?? "";
                                toolFacts[idx] = res + "\n";
                                return res + "\n\n";
                            }, token, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
                        }
                        else if (tr.Type == "fetch_page" && config.AllowWebSearch)
                        {
                            if (!statusShown) { EmitStatus(L10n.T("StatusFetching")); statusShown = true; }
                            toolRan[idx] = true;
                            toolTasks[idx] = WebResearchTool.FetchPageTextAsync(tr.Url, 3200, token).ContinueWith(task =>
                            {
                                string page = task.Result ?? "";
                                toolFacts[idx] = tr.Url + ": " + (page.Length > 400 ? page.Substring(0, 400) : page) + "\n";
                                return "Page " + tr.Url + ":\n" + page + "\n\n";
                            }, token, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
                        }
                        else if (tr.Type == "clipboard_read")
                        {
                            if (!statusShown) { EmitStatus(L10n.T("StatusLocalTool")); statusShown = true; }
                            toolRan[idx] = true;
                            toolTasks[idx] = Task.Run(() =>
                            {
                                string clip = LocalTools.ReadClipboardText(4000);
                                return "[CLIPBOARD]\n" + clip + "\n[/CLIPBOARD]\n\n";
                            }, token);
                        }
                        else if (tr.Type == "clipboard_write")
                        {
                            if (!statusShown) { EmitStatus(L10n.T("StatusLocalTool")); statusShown = true; }
                            toolRan[idx] = true;
                            bool canWrite = config.AllowDesktopControl && config.Safety != SafetyLevel.RequestReview;
                            toolTasks[idx] = Task.Run(() =>
                            {
                                string res = canWrite
                                    ? LocalTools.WriteClipboardText(tr.Text)
                                    : "Blocked by current safety mode (Request Review or desktop control OFF).";
                                return "[CLIPBOARD WRITE]\n" + res + "\n\n";
                            }, token);
                        }
                        else if (tr.Type == "file_read")
                        {
                            if (!statusShown) { EmitStatus(L10n.T("StatusLocalTool")); statusShown = true; }
                            toolRan[idx] = true;
                            toolTasks[idx] = Task.Run(() =>
                            {
                                string content = LocalTools.ReadTextFile(tr.Path, 4000);
                                return "[FILE READ: " + tr.Path + "]\n" + content + "\n[/FILE READ]\n\n";
                            }, token);
                        }
                        else if (tr.Type == "file_write")
                        {
                            if (!statusShown) { EmitStatus(L10n.T("StatusCreatingFile")); statusShown = true; }
                            toolRan[idx] = true;
                            bool canWrite = config.AllowDesktopControl && config.Safety != SafetyLevel.RequestReview;
                            Task<string> chainedWrite = fsChain.ContinueWith(prev =>
                            {
                                token.ThrowIfCancellationRequested();
                                string res = canWrite
                                    ? LocalTools.WriteTextFile(trCopy.Path, trCopy.Text, trCopy.Append)
                                    : "Blocked by current safety mode (Request Review or desktop control OFF).";
                                return "[FILE WRITE: " + trCopy.Path + "]\n" + res + "\n\n";
                            }, token, TaskContinuationOptions.None, TaskScheduler.Default);
                            fsChain = chainedWrite;
                            toolTasks[idx] = chainedWrite;
                        }
                        else if (tr.Type == "mkdir")
                        {
                            if (!statusShown) { EmitStatus(L10n.T("StatusOrganizingFiles")); statusShown = true; }
                            toolRan[idx] = true;
                            bool canWrite = config.AllowDesktopControl && config.Safety != SafetyLevel.RequestReview;
                            Task<string> chainedMkdir = fsChain.ContinueWith(prev =>
                            {
                                token.ThrowIfCancellationRequested();
                                string res = canWrite
                                    ? LocalTools.CreateDirectorySafe(trCopy.Path)
                                    : "Blocked by current safety mode (Request Review or desktop control OFF).";
                                return "[MKDIR: " + trCopy.Path + "]\n" + res + "\n\n";
                            }, token, TaskContinuationOptions.None, TaskScheduler.Default);
                            fsChain = chainedMkdir;
                            toolTasks[idx] = chainedMkdir;
                        }
                        else if (tr.Type == "file_move")
                        {
                            if (!statusShown) { EmitStatus(L10n.T("StatusOrganizingFiles")); statusShown = true; }
                            toolRan[idx] = true;
                            bool canWrite = config.AllowDesktopControl && config.Safety != SafetyLevel.RequestReview;
                            Task<string> chainedMove = fsChain.ContinueWith(prev =>
                            {
                                token.ThrowIfCancellationRequested();
                                string res = canWrite
                                    ? LocalTools.MovePathSafe(trCopy.Path, trCopy.DestPath)
                                    : "Blocked by current safety mode (Request Review or desktop control OFF).";
                                return "[FILE MOVE: " + trCopy.Path + " -> " + trCopy.DestPath + "]\n" + res + "\n\n";
                            }, token, TaskContinuationOptions.None, TaskScheduler.Default);
                            fsChain = chainedMove;
                            toolTasks[idx] = chainedMove;
                        }
                        else if (tr.Type == "open_path")
                        {
                            if (!statusShown) { EmitStatus(L10n.T("StatusOpeningPath")); statusShown = true; }
                            toolRan[idx] = true;
                            bool canWrite = config.AllowDesktopControl && config.Safety != SafetyLevel.RequestReview;
                            Task<string> chainedOpen = fsChain.ContinueWith(prev =>
                            {
                                token.ThrowIfCancellationRequested();
                                string res = canWrite
                                    ? LocalTools.OpenPathSafe(trCopy.Path)
                                    : "Blocked by current safety mode (Request Review or desktop control OFF).";
                                if (canWrite && res.StartsWith("OK:", StringComparison.Ordinal))
                                {
                                    anyOpenedPath = true;
                                    Thread.Sleep(550);
                                    screenBuffer.InvalidateCache();
                                }
                                return "[OPEN PATH: " + trCopy.Path + "]\n" + res + "\n\n";
                            }, token, TaskContinuationOptions.None, TaskScheduler.Default);
                            fsChain = chainedOpen;
                            toolTasks[idx] = chainedOpen;
                        }
                        else if (tr.Type == "list_dir")
                        {
                            if (!statusShown) { EmitStatus(L10n.T("StatusLocalTool")); statusShown = true; }
                            toolRan[idx] = true;
                            toolTasks[idx] = Task.Run(() =>
                            {
                                string listing = LocalTools.ListDirectory(tr.Path, 40);
                                return "[DIRECTORY: " + tr.Path + "]\n" + listing + "\n[/DIRECTORY]\n\n";
                            }, token);
                        }
                        else if (tr.Type == "zoom_region")
                        {
                            if (!statusShown) { EmitStatus(L10n.T("StatusZooming")); statusShown = true; }
                            toolRan[idx] = true;
                            toolTasks[idx] = Task.Run(() =>
                            {
                                ZoomCropFrame z = ScreenCapture.CaptureZoomRegion(liveGeom, tr.X, tr.Y, tr.W, tr.H, 640, 85);
                                if (z == null)
                                    return "[ZOOM REGION] Capture unavailable.\n\n";
                                pendingZoomFrame = z;
                                return "[ZOOM REGION READY: " + z.Caption + "]\n\n";
                            }, token);
                        }
                        else if (tr.Type == "wait_for_screen")
                        {
                            EmitStatus(L10n.F("StatusWaitingScreen", 0));
                            statusShown = true;
                            toolRan[idx] = true;
                            toolTasks[idx] = screenBuffer.WaitForScreenStateAsync(
                                tr.Mode, tr.TimeoutMs, tr.StableMs,
                                sec => EmitStatus(L10n.F("StatusWaitingScreen", sec)),
                                () => arbitrator.PollDoubleEscape(),
                                token).ContinueWith(task =>
                            {
                                ScreenWaitResult wr = task.Result;
                                if (wr != null && wr.FinalFrame != null)
                                    reusableNextFrame = wr.FinalFrame;
                                string r = wr != null ? wr.Reason : "timeout";
                                double elSec = wr != null ? (wr.ElapsedMs / 1000.0) : 0.0;
                                int updCount = wr != null ? wr.ChangeEvents : 0;
                                return "[WAIT FOR SCREEN]: mode=" + (tr.Mode ?? "settle") +
                                       ", reason=" + r +
                                       ", elapsed=" + elSec.ToString("0.1", CultureInfo.InvariantCulture) + "s" +
                                       ", visual_updates=" + updCount + ".\n\n";
                            }, token, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
                        }
                        else
                        {
                            toolTasks[idx] = Task.FromResult("");
                        }
                    }

                    string[] toolResults = await Task.WhenAll(toolTasks).ConfigureAwait(false);
                    if (anyOpenedPath)
                        reusableNextFrame = null;
                    var toolOutput = new StringBuilder(1400);
                    bool anyToolRan = false;
                    for (int t = 0; t < toolCount; t++)
                    {
                        if (!toolRan[t]) continue;
                        anyToolRan = true;
                        if (!string.IsNullOrEmpty(toolResults[t]))
                            toolOutput.Append(toolResults[t]);
                        if (!string.IsNullOrEmpty(toolFacts[t]) && collectedWebFacts.Length < 1800)
                            collectedWebFacts.Append(toolFacts[t]);
                    }
                    trace.ToolMs += toolWatch.ElapsedMilliseconds;

                    if (anyToolRan)
                    {
                        toolFollowUps++;
                        for (int t = 0; t < toolCount; t++)
                        {
                            if (!toolRan[t]) continue;
                            ToolRequest doneTr = reply.Tools[t];
                            string logEntry = DescribeToolForLog(doneTr, toolResults[t]);
                            if (logEntry.Length > 0)
                            {
                                toolHistory.Add(logEntry);
                                if (toolHistory.Count > 16)
                                    toolHistory.RemoveAt(0);
                                string dt = doneTr != null ? (doneTr.Type ?? "") : "";
                                if (dt == "file_write" || dt == "mkdir" || dt == "file_move" || dt == "open_path" || dt == "clipboard_write")
                                {
                                    executedLog.Add(logEntry);
                                }
                            }
                        }
                        if (executedLog.Count > 0)
                            lock (puzzleGate) { activeTurnProgress = string.Join("; ", executedLog.ToArray()); }

                        string sig = BuildToolBatchSignature(reply.Tools);
                        if (sig.Length > 0 && sig == lastToolSig)
                            repeatToolCount++;
                        else
                        {
                            lastToolSig = sig;
                            repeatToolCount = 0;
                        }

                        if (repeatToolCount >= 3)
                            toolFollowUps = maxToolFollowUps;

                        string extra = DrainPendingIntoPuzzle(ref combinedGoal);
                        string planPromptBlock = planState.HasPlan ? ("\n" + planState.FormatForPrompt()) : "";
                        string toolsDoneBlock = toolHistory.Count > 0
                            ? ("\n[TOOLS COMPLETED SO FAR]\n- " + string.Join("\n- ", toolHistory.ToArray()))
                            : "";
                        string loopWarn = repeatToolCount >= 1
                            ? "\n[LOOP GUARD]: You just repeated the same tool call. Do NOT repeat it again — either advance to the next step (write missing files / open_path) or emit <action>{\"type\":\"done\"}</action>."
                            : "";
                        currentPrompt = "Full combined user goal: " + combinedGoal +
                                        (string.IsNullOrEmpty(extra) ? "" : ("\n[USER ADDED]: " + extra)) +
                                        planPromptBlock +
                                        toolsDoneBlock +
                                        "\n\n[TOOL RESULT]\n" + toolOutput.ToString().Trim() +
                                        loopWarn +
                                        "\n\nContinue from [TOOLS COMPLETED SO FAR] without repeating completed tool calls. Emit the next needed <tool>/<batch> or finish cleanly.";
                        continue;
                    }
                }

                // 2. Only re-plan BEFORE executing if the user gave an explicit CORRECTION!
                // Otherwise execute reflexively NOW and absorb any follow-up right after.
                if (HasPendingCorrection())
                {
                    string extra = DrainPendingIntoPuzzle(ref combinedGoal);
                    currentPrompt = "[ACTIVE GOAL]: " + combinedGoal +
                                    "\n[USER CORRECTED]: " + extra +
                                    (executedLog.Count > 0 ? ("\n[PROGRESS SO FAR]: " + string.Join("; ", executedLog.ToArray())) : "") +
                                    (collectedWebFacts.Length > 0 ? ("\n[FACTS]: " + collectedWebFacts.ToString().Trim()) : "") +
                                    "\nRe-plan cleanly for the corrected goal without repeating completed launches.";
                    continue;
                }

                // 3. Done / Blocked / no desktop actions
                if (reply.Actions.Count == 0 || reply.IsBlocked)
                {
                    if (HasPendingFragments())
                    {
                        string extra = DrainPendingIntoPuzzle(ref combinedGoal);
                        currentPrompt = "Full combined user goal: " + combinedGoal +
                                        "\n[USER ADDED]: " + extra;
                        continue;
                    }
                    bool earlyPlanNudge;
                    if (!reply.IsDone && !reply.IsBlocked &&
                        ShouldTriggerGoalVerify(
                            isCraftTurn, false, reply.IsBlocked, false, false,
                            step, maxSteps, executedLog.Count, 0,
                            goalVerifiedOnce, planState.HasRemainingSteps(), planNudges, out earlyPlanNudge) &&
                        earlyPlanNudge)
                    {
                        planNudges++;
                        EmitStatus(L10n.T("StatusGoalVerify"));
                        currentPrompt = "[PLAN CHECK — UNFINISHED STEPS]\n" +
                                        "[ACTIVE GOAL]: " + combinedGoal +
                                        "\n" + planState.FormatForPrompt() +
                                        (executedLog.Count > 0 ? ("\n[PROGRESS SO FAR]:\n- " + string.Join("\n- ", executedLog.ToArray())) : "") +
                                        "\n[NEXT]: You stopped with unfinished plan steps. Either execute the remaining steps with <batch>/<tool> and <action>{\"type\":\"continue\"}</action>, or mark all steps done in <plan> and emit <action>{\"type\":\"done\"}</action>.";
                        continue;
                    }
                    RecordCurrentEpisode(combinedGoal, lastAssistantCaption, executedLog, collectedWebFacts.ToString());
                    EmitStatus(isLiveVoice ? L10n.T("StatusLive") : L10n.T("StatusDone"));
                    FinalizeMetrics(trace);
                    return;
                }

                // Ensure geometry exists if a text-only turn unexpectedly emitted desktop actions
                if (geom == null)
                    geom = ScreenCapture.GetPrimaryGeometry(config.MaxCaptureWidth);

                // 4. If desktop control is disabled, illustrate with AI cursor + draw box only
                if (!config.AllowDesktopControl)
                {
                    for (int i = 0; i < reply.Actions.Count; i++)
                    {
                        AssistantAction a = reply.Actions[i];
                        if (a.HasPoint && OnDraw != null)
                        {
                            OnDraw(geom, new DrawCommand
                            {
                                Kind = "box",
                                X = a.X,
                                Y = a.Y,
                                W = 80,
                                H = 45,
                                ColorName = "cyan",
                                Text = a.Describe(),
                                TtlMs = 10000
                            });
                            if (OnAiCursor != null) OnAiCursor(geom, a.X, a.Y, a.Label, true);
                        }
                    }
                    RecordCurrentEpisode(combinedGoal, lastAssistantCaption, executedLog, collectedWebFacts.ToString());
                    EmitStatus(L10n.T("StatusDrawOnly"));
                    FinalizeMetrics(trace);
                    return;
                }

                // 5. Compute remaining actions not yet executed during SSE streaming
                var remainingActions = new List<AssistantAction>();
                int skipLive = Math.Min(executedLive, reply.Actions.Count);
                for (int i = skipLive; i < reply.Actions.Count; i++)
                    remainingActions.Add(reply.Actions[i]);

                DateTime beforeExecUtc = DateTime.UtcNow;
                bool userIntervened = false;
                bool batchHadLaunch = launchedLive;
                bool hadWaitForScreen = false;
                System.Drawing.Point finalPos = finalPosLive;

                if (remainingActions.Count > 0)
                {
                    SafetyLevel safety = config.Safety;
                    bool hasDangerous = DesktopExecutor.IsBatchDangerous(remainingActions, geom);
                    bool needApproval = (safety == SafetyLevel.RequestReview) || (safety == SafetyLevel.Auto && hasDangerous);

                    AssistantAction first = remainingActions[0];
                    if (first.HasPoint && OnAiCursor != null)
                        OnAiCursor(geom, first.X, first.Y, L10n.T("AiCursorLabel"), false);

                    if (needApproval && OnRequestApproval != null)
                    {
                        string summary = FormatBatchSummary(remainingActions);
                        EmitStatus(hasDangerous ? L10n.T("StatusDangerPrompt") : L10n.T("StatusReviewPrompt"));
                        bool approved = await OnRequestApproval(summary, hasDangerous, token).ConfigureAwait(false);
                        if (!approved)
                        {
                            EmitStatus(isLiveVoice ? L10n.T("StatusLive") : L10n.T("StatusStopped"));
                            return;
                        }
                    }

                    // 6. Wait for human mouse idle ONLY when not using Zero-Steal Ghost Cursor or when dragging/stroking
                    bool needsIdleWait = !config.ZeroStealCursor || DesktopExecutor.BatchHasDragOrStroke(remainingActions);
                    if (needsIdleWait)
                    {
                        await arbitrator.WaitForHumanIdleAsync(
                            config.MouseIdleMs,
                            waiting =>
                            {
                                if (waiting)
                                {
                                    EmitStatus(L10n.T("StatusWaitingIdle"));
                                    if (first.HasPoint && OnAiCursor != null)
                                        OnAiCursor(geom, first.X, first.Y, L10n.T("StatusWaitingIdle"), false);
                                }
                            },
                            token).ConfigureAwait(false);
                    }

                    EmitStatus(L10n.F("StatusExecuting", remainingActions.Count));
                    beforeExecUtc = DateTime.UtcNow;
                    for (int i = 0; i < remainingActions.Count; i++)
                    {
                        if (remainingActions[i].Type == ActionType.LaunchApp)
                            batchHadLaunch = true;
                    }

                    // Execute desktop actions in order, running any WaitForScreen locally with 0 API calls
                    int cursorIdx = 0;
                    while (cursorIdx < remainingActions.Count && !userIntervened)
                    {
                        var chunk = new List<AssistantAction>();
                        while (cursorIdx < remainingActions.Count && remainingActions[cursorIdx].Type != ActionType.WaitForScreen)
                        {
                            AssistantAction curAct = remainingActions[cursorIdx];
                            cursorIdx++;
                            if (curAct.Type == ActionType.SetTimer)
                            {
                                ScheduleLocalTimer(curAct.WaitMs, curAct.Text);
                                executedLog.Add(curAct.Describe());
                                lock (puzzleGate) { activeTurnProgress = string.Join("; ", executedLog.ToArray()); }
                                continue;
                            }
                            chunk.Add(curAct);
                        }

                        if (chunk.Count > 0)
                        {
                            Stopwatch execWatch = Stopwatch.StartNew();
                            isExecutingActions = true;
                            try
                            {
                                finalPos = await Task.Run(() =>
                                {
                                    return DesktopExecutor.ExecuteBatch(
                                        chunk,
                                        geom,
                                        arbitrator,
                                        config.ZeroStealCursor,
                                        (act, pulse) =>
                                        {
                                            if (OnAiCursor != null)
                                                OnAiCursor(geom, act.X, act.Y, act.Label, pulse);
                                        },
                                        out userIntervened,
                                        token);
                                }, token).ConfigureAwait(false);
                            }
                            finally { isExecutingActions = false; }
                            trace.ExecMs += execWatch.ElapsedMilliseconds;
                            screenBuffer.InvalidateCache();
                            for (int i = 0; i < chunk.Count; i++)
                                executedLog.Add(chunk[i].Describe());
                            lock (puzzleGate) { activeTurnProgress = string.Join("; ", executedLog.ToArray()); }
                        }

                        if (userIntervened)
                            break;

                        if (cursorIdx < remainingActions.Count && remainingActions[cursorIdx].Type == ActionType.WaitForScreen)
                        {
                            AssistantAction waitAct = remainingActions[cursorIdx];
                            cursorIdx++;
                            hadWaitForScreen = true;
                            EmitStatus(L10n.F("StatusWaitingScreen", 0));
                            ScreenWaitResult wr = await screenBuffer.WaitForScreenStateAsync(
                                waitAct.Mode, waitAct.WaitMs, waitAct.StableMs,
                                sec => EmitStatus(L10n.F("StatusWaitingScreen", sec)),
                                () => arbitrator.PollDoubleEscape(),
                                token).ConfigureAwait(false);
                            if (wr != null && wr.FinalFrame != null)
                                reusableNextFrame = wr.FinalFrame;
                            lastWaitReport = "[SCREEN WAIT RESULT]: mode=" + (waitAct.Mode ?? "settle") +
                                             ", reason=" + (wr != null ? wr.Reason : "timeout") +
                                             ", elapsed=" + ((wr != null ? wr.ElapsedMs : 0) / 1000.0).ToString("0.1", CultureInfo.InvariantCulture) + "s" +
                                             ", visual_updates=" + (wr != null ? wr.ChangeEvents : 0) +
                                             ". Fresh screenshot attached.";
                            executedLog.Add(waitAct.Describe());
                            lock (puzzleGate) { activeTurnProgress = string.Join("; ", executedLog.ToArray()); }
                        }
                    }
                }

                if (userIntervened)
                {
                    RecordCurrentEpisode(combinedGoal, lastAssistantCaption, executedLog, collectedWebFacts.ToString());
                    EmitStatus(L10n.T("StatusUserTookOver"));
                    FinalizeMetrics(trace);
                    return;
                }

                // Absorb any voice fragment spoken DURING execution seamlessly
                if (HasPendingFragments())
                {
                    string extra = DrainPendingIntoPuzzle(ref combinedGoal);
                    await Task.Delay(batchHadLaunch ? 200 : 250, token).ConfigureAwait(false);
                    currentPrompt = "Full combined user goal: " + combinedGoal +
                                    "\n[USER ADDED WHILE EXECUTING]: " + extra +
                                    "\n[Already executed: " + string.Join("; ", executedLog.ToArray()) + "]" +
                                    "\nContinue from the updated screen. Do NOT repeat completed launches/clicks.";
                    continue;
                }

                bool mustContinue = reply.WantsContinue ||
                                    hadWaitForScreen ||
                                    (step == 1 && batchHadLaunch && GoalHasMoreWorkAfterLaunch(combinedGoal));

                int maxVerifyRetries = isCraftTurn ? 2 : 1;
                if (!mustContinue && !hadWaitForScreen && !userIntervened && !HasPendingFragments() &&
                    frame != null && config.AllowDesktopControl &&
                    step < maxSteps && autoVerifyRetries < maxVerifyRetries)
                {
                    int focusX, focusY;
                    if (ShouldSelfVerifyBatch(reply.Actions, out focusX, out focusY))
                    {
                        await Task.Delay(180, token).ConfigureAwait(false);
                        bool dummyHit;
                        CapturedFrame afterFrame = screenBuffer.CaptureNow(config.MaxCaptureWidth, config.JpegQuality, false, out dummyHit);
                        double visualDiff = ScreenCapture.ComputeFrameLumaDiff(frame.ImageBytes, afterFrame.ImageBytes, 24, 14, 10);
                        if (visualDiff < 0.004)
                        {
                            autoVerifyRetries++;
                            trace.SelfVerifyRetries = autoVerifyRetries;
                            EmitStatus(L10n.T("StatusSelfVerify"));
                            pendingZoomFrame = ScreenCapture.CaptureZoomRegion(geom, focusX, focusY, 240, 240, 640, 85);
                            reusableNextFrame = afterFrame;
                            currentPrompt = "[SELF-VERIFY ALERT]\n" +
                                            "[ACTIVE GOAL]: " + combinedGoal +
                                            "\nYour previous action(s) near (" + focusX + "," + focusY + ") caused almost zero visible change on screen (diff=" + visualDiff.ToString("0.0000", CultureInfo.InvariantCulture) + ")." +
                                            "\nA 1:1 Hi-Res zoom image centered on (" + focusX + "," + focusY + ") with global 0..1000 margins is attached." +
                                            "\nInspect it carefully and retry with exact [UI ELEMENTS] / ui_invoke / ui_set_value or corrected (x,y) coordinates. If the action is intentionally silent (e.g. clipboard copy or save), respond briefly that it is done without repeating.";
                            continue;
                        }
                    }
                }

                if (!userIntervened)
                {
                    Learner.RecordSuccess(fgProc, combinedGoal, reply.Actions);
                    NotifyLearnedCount();
                }

                bool isPlanNudge;
                if (ShouldTriggerGoalVerify(
                    isCraftTurn, mustContinue, reply.IsBlocked, userIntervened, HasPendingFragments(),
                    step, maxSteps, executedLog.Count, reply.Actions.Count,
                    goalVerifiedOnce, planState.HasRemainingSteps(), planNudges, out isPlanNudge))
                {
                    if (isPlanNudge) planNudges++;
                    else goalVerifiedOnce = true;

                    EmitStatus(L10n.T("StatusGoalVerify"));
                    await Task.Delay(220, token).ConfigureAwait(false);
                    bool dummyVerifyHit;
                    reusableNextFrame = screenBuffer.CaptureNow(config.MaxCaptureWidth, config.JpegQuality, false, out dummyVerifyHit);
                    string verifyHeader = isPlanNudge ? "[PLAN CHECK — UNFINISHED STEPS]" : "[FINAL GOAL VERIFICATION]";
                    string verifyPlan = planState.HasPlan ? ("\n" + planState.FormatForPrompt()) : "";
                    currentPrompt = verifyHeader +
                                    "\n[ACTIVE GOAL]: " + combinedGoal +
                                    verifyPlan +
                                    "\n[PROGRESS SO FAR]:\n- " + string.Join("\n- ", executedLog.ToArray()) +
                                    "\n[NEXT]: Carefully inspect the fresh screenshot against [ACTIVE GOAL]. If ANY requirement or plan step is missing, incomplete, or visibly wrong, fix/finish it now with <batch>/<tool> and <action>{\"type\":\"continue\"}</action>. Only if EVERYTHING is truly complete on screen, emit an updated <plan> (all done) and <action>{\"type\":\"done\"}</action> with NO actions.";
                    continue;
                }

                if (!mustContinue)
                {
                    RecordCurrentEpisode(combinedGoal, lastAssistantCaption, executedLog, collectedWebFacts.ToString());
                    EmitStatus(isLiveVoice ? L10n.T("StatusLive") : L10n.T("StatusDone"));
                    FinalizeMetrics(trace);
                    return;
                }

                if (!hadWaitForScreen)
                {
                    if (batchHadLaunch)
                    {
                        // LaunchOrFocusApp already waited for window render
                        await Task.Delay(250, token).ConfigureAwait(false);
                    }
                    else
                    {
                        await screenBuffer.WaitForChangeAsync(beforeExecUtc, isCraftTurn ? 650 : 800, token).ConfigureAwait(false);
                    }
                }

                if (arbitrator.DidUserIntervene(finalPos, 45))
                {
                    RecordCurrentEpisode(combinedGoal, lastAssistantCaption, executedLog, collectedWebFacts.ToString());
                    EmitStatus(L10n.T("StatusUserTookOver"));
                    FinalizeMetrics(trace);
                    return;
                }

                string planBlock = planState.HasPlan ? ("\n" + planState.FormatForPrompt()) : "";
                string waitBlock = string.IsNullOrEmpty(lastWaitReport) ? "" : ("\n" + lastWaitReport);
                lastWaitReport = "";

                if (isCraftTurn)
                {
                    currentPrompt = "[WORK MODE — Step " + (step + 1) + "/" + maxSteps + "]\n" +
                                    "[ACTIVE GOAL]: " + combinedGoal +
                                    planBlock +
                                    waitBlock +
                                    "\n[PROGRESS SO FAR]:\n- " + string.Join("\n- ", executedLog.ToArray()) +
                                    "\n[NEXT]: Visually inspect the fresh screenshot right now. Continue adding the next layer of detail or fixing any imperfections with real <batch> actions. Update <plan> as steps complete. Do NOT rush or repeat completed actions. Keep emitting <action>{\"type\":\"continue\"}</action> until every detail is genuinely finished.";
                }
                else
                {
                    currentPrompt = "[ACTIVE GOAL]: " + combinedGoal +
                                    planBlock +
                                    waitBlock +
                                    "\n[PROGRESS SO FAR]:\n- " + string.Join("\n- ", executedLog.ToArray()) +
                                    "\n[NEXT]: Look at the updated screenshot right now. Complete the remaining part of [ACTIVE GOAL] immediately with <batch>. Do NOT repeat completed launches/clicks.";
                }
            }

            RecordCurrentEpisode(combinedGoal, lastAssistantCaption, executedLog, collectedWebFacts.ToString());
            EmitStatus(isLiveVoice ? L10n.T("StatusLive") : L10n.T("StatusDone"));
            FinalizeMetrics(trace);
        }

        private async Task RunLiveActionAsync(
            AssistantAction action,
            CaptureGeometry geom,
            object liveExecGate,
            Func<bool> shouldAbort,
            Func<ActionType> getPrevType,
            Action<long, System.Drawing.Point, bool, bool> onExecuted,
            Action onAbortChain,
            CancellationToken token)
        {
            if (action == null || shouldAbort() || arbitrator.PollDoubleEscape())
            {
                onAbortChain();
                return;
            }

            try
            {
                if (action.Type == ActionType.Drag || action.Type == ActionType.Stroke || !config.ZeroStealCursor)
                {
                    await arbitrator.WaitForHumanIdleAsync(config.MouseIdleMs, null, token).ConfigureAwait(false);
                }
                if (shouldAbort() || arbitrator.PollDoubleEscape())
                {
                    onAbortChain();
                    return;
                }

                ActionType prevType = getPrevType();
                if ((action.Type == ActionType.TypeText || action.Type == ActionType.ClipboardPaste) &&
                    (prevType == ActionType.Click || prevType == ActionType.DoubleClick))
                {
                    await Task.Delay(180, token).ConfigureAwait(false);
                }
                if (shouldAbort() || arbitrator.PollDoubleEscape())
                {
                    onAbortChain();
                    return;
                }

                isExecutingActions = true;
                bool intervened = false;
                Stopwatch sw = Stopwatch.StartNew();
                System.Drawing.Point pos;
                try
                {
                    pos = await Task.Run(() =>
                    {
                        return DesktopExecutor.ExecuteBatch(
                            new[] { action },
                            geom,
                            arbitrator,
                            config.ZeroStealCursor,
                            (act, pulse) =>
                            {
                                if (OnAiCursor != null)
                                    OnAiCursor(geom, act.X, act.Y, act.Label, pulse);
                            },
                            out intervened,
                            token);
                    }, token).ConfigureAwait(false);
                }
                finally
                {
                    isExecutingActions = false;
                }
                onExecuted(sw.ElapsedMilliseconds, pos, action.Type == ActionType.LaunchApp, intervened);
            }
            catch
            {
                onAbortChain();
            }
        }

        private void FinalizeMetrics(LatencyTrace trace)
        {
            if (trace == null) return;
            trace.Finish();
            PerfLogger.Record(trace);
            if (OnTurnMetrics != null)
                OnTurnMetrics(trace);
        }

        private bool HasPendingFragments()
        {
            lock (puzzleGate) { return pendingFragments.Count > 0; }
        }

        private bool HasPendingCorrection()
        {
            lock (puzzleGate)
            {
                if (pendingFragments.Count == 0) return false;
                foreach (string f in pendingFragments)
                {
                    if (IsCorrectionFragment(f))
                        return true;
                }
                return false;
            }
        }

        private string DrainPendingIntoPuzzle(ref string combinedGoal)
        {
            var added = new List<string>();
            lock (puzzleGate)
            {
                while (pendingFragments.Count > 0)
                {
                    string f = pendingFragments.Dequeue();
                    if (!string.IsNullOrWhiteSpace(f))
                    {
                        added.Add(f);
                        activePuzzleParts.Add(f);
                    }
                }
                if (activePuzzleParts.Count > 0)
                    combinedGoal = string.Join(" ", activePuzzleParts.ToArray()).Trim();
            }
            return added.Count > 0 ? string.Join(" ", added.ToArray()) : "";
        }

        private void RecordCurrentEpisode(string combinedGoal, string assistantCaption, List<string> executedLog, string webFacts)
        {
            List<string> parts;
            lock (puzzleGate)
            {
                parts = activePuzzleParts.Count > 0
                    ? new List<string>(activePuzzleParts)
                    : new List<string> { combinedGoal };
                activePuzzleParts.Clear();
                waitingForMoreUtc = DateTime.MinValue;
                activeTurnProgress = "";
                lastInterruptedGoal = "";
                lastInterruptedProgress = "";
                lastInterruptedUtc = DateTime.MinValue;
            }

            string fgApp = "";
            try { fgApp = DesktopExecutor.GetForegroundWindowTitle(); } catch { }
            Memory.RecordEpisode(fgApp, parts, assistantCaption, executedLog, webFacts);
            // Append ONE clean turn pair per completed goal so history never fills with "[step 2 update]" noise!
            if (!string.IsNullOrWhiteSpace(combinedGoal))
            {
                AppendHistory("user", combinedGoal);
                string outcome = !string.IsNullOrWhiteSpace(assistantCaption) ? assistantCaption : "";
                if (executedLog != null && executedLog.Count > 0)
                {
                    string actSummary = string.Join("; ", executedLog.ToArray());
                    outcome = string.IsNullOrEmpty(outcome) ? ("Done: " + actSummary) : (outcome + " [" + actSummary + "]");
                }
                if (string.IsNullOrEmpty(outcome)) outcome = "ok";
                AppendHistory("assistant", outcome);
            }
            NotifyMemoryCount();
        }

        private void NotifyMemoryCount()
        {
            if (OnMemoryCountChanged != null)
                OnMemoryCountChanged(Memory.EpisodeCount);
        }

        private static string FormatBatchSummary(IList<AssistantAction> actions)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < actions.Count; i++)
            {
                if (i > 0) sb.Append(" → ");
                sb.Append(actions[i].Describe());
            }
            return sb.ToString();
        }

        private List<AssistantTurn> SnapshotHistory()
        {
            lock (history) { return new List<AssistantTurn>(history); }
        }

        private void AppendHistory(string role, string text)
        {
            lock (history)
            {
                history.Add(new AssistantTurn(role, text ?? ""));
                while (history.Count > 16)
                    history.RemoveAt(0);
            }
        }

        private void EmitStatus(string text)
        {
            if (OnStatus != null) OnStatus(text);
        }

        private void EmitSubtitle(string text)
        {
            if (OnSubtitle != null) OnSubtitle(text);
        }

        public void Dispose()
        {
            lock (runGate)
            {
                if (disposed) return;
                disposed = true;
            }
            CancelCurrent();
            lock (timerGate)
            {
                for (int i = 0; i < activeTimers.Count; i++)
                {
                    try { activeTimers[i].Dispose(); } catch { }
                }
                activeTimers.Clear();
            }
            screenBuffer.Dispose();
        }
    }
}
