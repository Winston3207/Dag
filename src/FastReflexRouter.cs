using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace ScreenAssistant
{
    internal sealed class ReflexMatch
    {
        internal readonly AssistantAction Action;
        internal readonly string Caption;

        internal ReflexMatch(AssistantAction action, string caption)
        {
            Action = action;
            Caption = caption;
        }
    }

    internal static class FastReflexRouter
    {
        private static readonly KeyValuePair<string, string>[] AppAliases = new[]
        {
            new KeyValuePair<string, string>("google chrome", "chrome"),
            new KeyValuePair<string, string>("vs code", "code"),
            new KeyValuePair<string, string>("вс код", "code"),
            new KeyValuePair<string, string>("mspaint", "mspaint"),
            new KeyValuePair<string, string>("paint", "mspaint"),
            new KeyValuePair<string, string>("пейнт", "mspaint"),
            new KeyValuePair<string, string>("пеинт", "mspaint"),
            new KeyValuePair<string, string>("пэйнт", "mspaint"),
            new KeyValuePair<string, string>("пэинт", "mspaint"),
            new KeyValuePair<string, string>("паинт", "mspaint"),
            new KeyValuePair<string, string>("пайнт", "mspaint"),
            new KeyValuePair<string, string>("chrome", "chrome"),
            new KeyValuePair<string, string>("хром", "chrome"),
            new KeyValuePair<string, string>("браузер", "chrome"),
            new KeyValuePair<string, string>("notepad", "notepad"),
            new KeyValuePair<string, string>("блокнотик", "notepad"),
            new KeyValuePair<string, string>("блокнот", "notepad"),
            new KeyValuePair<string, string>("calculator", "calc"),
            new KeyValuePair<string, string>("калькулятор", "calc"),
            new KeyValuePair<string, string>("calc", "calc"),
            new KeyValuePair<string, string>("explorer", "explorer"),
            new KeyValuePair<string, string>("проводник", "explorer"),
            new KeyValuePair<string, string>("discord", "discord"),
            new KeyValuePair<string, string>("дискорд", "discord"),
            new KeyValuePair<string, string>("телеграмм", "telegram"),
            new KeyValuePair<string, string>("телеграм", "telegram"),
            new KeyValuePair<string, string>("telegram", "telegram"),
            new KeyValuePair<string, string>("spotify", "spotify"),
            new KeyValuePair<string, string>("спотифай", "spotify"),
            new KeyValuePair<string, string>("msedge", "msedge"),
            new KeyValuePair<string, string>("edge", "msedge"),
            new KeyValuePair<string, string>("эдж", "msedge"),
            new KeyValuePair<string, string>("firefox", "firefox"),
            new KeyValuePair<string, string>("фаерфокс", "firefox"),
            new KeyValuePair<string, string>("winword", "winword"),
            new KeyValuePair<string, string>("word", "winword"),
            new KeyValuePair<string, string>("ворд", "winword"),
            new KeyValuePair<string, string>("excel", "excel"),
            new KeyValuePair<string, string>("эксель", "excel"),
            new KeyValuePair<string, string>("minecraft", "minecraft"),
            new KeyValuePair<string, string>("майнкрафт", "minecraft"),
            new KeyValuePair<string, string>("steam", "steam"),
            new KeyValuePair<string, string>("стим", "steam"),
            new KeyValuePair<string, string>("blender", "blender"),
            new KeyValuePair<string, string>("блендер", "blender"),
            new KeyValuePair<string, string>("capcut", "capcut"),
            new KeyValuePair<string, string>("капкат", "capcut"),
            new KeyValuePair<string, string>("premiere", "premiere"),
            new KeyValuePair<string, string>("премьер", "premiere"),
            new KeyValuePair<string, string>("photoshop", "photoshop"),
            new KeyValuePair<string, string>("фотошоп", "photoshop"),
            new KeyValuePair<string, string>("obs", "obs"),
            new KeyValuePair<string, string>("обс", "obs")
        };

        private static readonly Regex TimerPairRegex = new Regex(
            @"(\d+)\s*(час(?:а|ов)?|ч\b|hours?|hrs?|h\b|минут(?:у|ы)?|мин\b|minutes?|mins?|m\b|секунд(?:у|ы)?|сек\b|seconds?|secs?|s\b)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static bool TryParseTimerCommand(string goal, out int totalSeconds, out string label)
        {
            totalSeconds = 0;
            label = "";
            string raw = (goal ?? "").Trim().TrimEnd('.', '!', '?', ',');
            if (raw.Length < 4) return false;
            string low = raw.ToLowerInvariant();

            bool hasTrigger =
                low.IndexOf("таймер", StringComparison.Ordinal) >= 0 ||
                low.IndexOf("засеки", StringComparison.Ordinal) >= 0 ||
                low.IndexOf("напомни через", StringComparison.Ordinal) >= 0 ||
                low.IndexOf("timer", StringComparison.Ordinal) >= 0 ||
                low.IndexOf("remind me in", StringComparison.Ordinal) >= 0;
            if (!hasTrigger) return false;

            MatchCollection matches = TimerPairRegex.Matches(low);
            if (matches.Count == 0) return false;

            long sum = 0;
            int lastEnd = 0;
            for (int i = 0; i < matches.Count; i++)
            {
                int val;
                if (!int.TryParse(matches[i].Groups[1].Value, out val) || val <= 0)
                    continue;
                string unit = matches[i].Groups[2].Value.ToLowerInvariant();
                if (unit.StartsWith("час", StringComparison.Ordinal) || unit == "ч" || unit.StartsWith("h", StringComparison.Ordinal))
                    sum += val * 3600L;
                else if (unit.StartsWith("мин", StringComparison.Ordinal) || unit.StartsWith("m", StringComparison.Ordinal))
                    sum += val * 60L;
                else
                    sum += val;

                int end = matches[i].Index + matches[i].Length;
                if (end > lastEnd) lastEnd = end;
            }

            if (sum <= 0) return false;
            totalSeconds = (int)Math.Max(5L, Math.Min(86400L, sum));
            if (lastEnd < raw.Length)
            {
                string tail = raw.Substring(lastEnd).Trim(' ', ',', ':', '-', '—');
                if (tail.Length > 0 && tail.Length <= 80)
                    label = tail;
            }
            return true;
        }

        private static readonly string[] LaunchVerbs = new[]
        {
            "открой", "запусти", "зайди в", "зайди", "войди в", "открыть", "включи", "open", "launch", "start"
        };

        private static readonly string[] CloseVerbs = new[]
        {
            "закрой", "закрыть", "убери", "выключи", "close", "quit", "exit"
        };

        private static readonly string[] MinimizeVerbs = new[]
        {
            "сверни", "свернуть", "minimize"
        };

        private static readonly string[] MaximizeVerbs = new[]
        {
            "разверни", "развернуть", "maximize"
        };

        private static readonly string[] SwitchVerbs = new[]
        {
            "переключись на", "перейди в", "вернись в", "покажи", "switch to", "focus"
        };

        private static readonly string[] VisualOrActionCues = new[]
        {
            "экран", "тут", "здесь", "этот", "эта", "это ", "эту", "этом",
            "окн", "кнопк", "нажм", "клик", "навед", "перетащ", "прокрут", "пролиста", "скролл",
            "нарис", "напиш", "введ", "встав", "откро", "закро", "запуст", "зайд", "сверн", "разверн",
            "покаж", "выдел", "подсвет", "обвед", "стрелк", "цвет", "картинк", "фото", "изображен",
            "видн", "видиш", "открыт", "слева", "справа", "сверху", "снизу", "вкладк", "сайт", "страниц",
            "файл", "папк", "код", "ошибк", "баг", "сюда", "смотр",
            "screen", "here", "this", "window", "button", "click", "press", "drag", "scroll",
            "draw", "type", "write", "paste", "open", "close", "launch", "minimize", "maximize",
            "show", "highlight", "circle", "arrow", "color", "image", "see", "look",
            "left", "right", "top", "bottom", "tab", "page", "file", "folder", "error", "bug"
        };

        private static readonly string[] TextOnlyCues = new[]
        {
            "сколько", "что такое", "кто такой", "кто такая", "почему", "зачем",
            "как переводится", "переведи", "объясни", "расскажи", "назови",
            "какая столица", "какой год", "в каком году", "формула", "посчитай",
            "вычисли", "реши", "придумай", "сочини",
            "what is", "who is", "why ", "how much", "how many", "translate",
            "explain", "calculate", "define", "tell me about"
        };

        private static string Cap(string ru, string en)
        {
            return L10n.Language == "en" ? en : ru;
        }

        internal static ReflexMatch TryMatchInstantReflex(string goal)
        {
            string raw = (goal ?? "").Trim().TrimEnd('.', '!', '?', ',');
            string s = raw.ToLowerInvariant();
            if (s.Length == 0) return null;

            // 1. Volume & Media controls (0 ms API, zero capture!)
            if (s == "выключи звук" || s == "убери звук" || s == "без звука" || s == "мут" || s == "замуть" ||
                s == "включи звук" || s == "верни звук" || s == "mute" || s == "unmute")
                return new ReflexMatch(new AssistantAction { Type = ActionType.Key, Key = "VOLUME_MUTE", Steps = 1 }, Cap("Переключаю звук.", "Toggling mute."));

            if (s == "громче" || s == "погромче" || s == "сделай громче" || s == "прибавь звук" ||
                s == "прибавь громкость" || s == "увеличь громкость" || s == "звук погромче" ||
                s == "volume up" || s == "louder")
                return new ReflexMatch(new AssistantAction { Type = ActionType.Key, Key = "VOLUME_UP", Steps = 4 }, Cap("Делаю громче.", "Volume up."));

            if (s == "тише" || s == "потише" || s == "сделай тише" || s == "убавь звук" ||
                s == "убавь громкость" || s == "уменьши громкость" || s == "звук потише" ||
                s == "volume down" || s == "quieter")
                return new ReflexMatch(new AssistantAction { Type = ActionType.Key, Key = "VOLUME_DOWN", Steps = 4 }, Cap("Делаю тише.", "Volume down."));

            if (s == "пауза" || s == "поставь на паузу" || s == "сними с паузы" ||
                s == "играй" || s == "воспроизведи" || s == "pause" || s == "play" || s == "play pause")
                return new ReflexMatch(new AssistantAction { Type = ActionType.Key, Key = "MEDIA_PLAY_PAUSE", Steps = 1 }, Cap("Пауза / Воспроизведение.", "Play / Pause."));

            if (s == "следующий трек" || s == "следующая песня" || s == "next track")
                return new ReflexMatch(new AssistantAction { Type = ActionType.Key, Key = "MEDIA_NEXT", Steps = 1 }, Cap("Следующий трек.", "Next track."));

            if (s == "предыдущий трек" || s == "предыдущая песня" || s == "previous track")
                return new ReflexMatch(new AssistantAction { Type = ActionType.Key, Key = "MEDIA_PREV", Steps = 1 }, Cap("Предыдущий трек.", "Previous track."));

            // 1b. Instant local timer / reminder (0 ms API, zero capture!)
            int timerSecs;
            string timerLabel;
            if (TryParseTimerCommand(raw, out timerSecs, out timerLabel))
            {
                string durText = AssistantAction.FormatDurationShort(timerSecs);
                string cap = string.IsNullOrEmpty(timerLabel)
                    ? L10n.F("StatusTimerSet", durText)
                    : (L10n.F("StatusTimerSet", durText) + " (" + timerLabel + ")");
                return new ReflexMatch(
                    new AssistantAction { Type = ActionType.SetTimer, WaitMs = timerSecs, Text = timerLabel },
                    cap);
            }

            // 2. Quick editing & browser tab hotkeys (0 ms API!)
            if (s == "отмени" || s == "верни назад" || s == "отмени действие" || s == "ctrl z" || s == "контрол зет" || s == "undo")
                return new ReflexMatch(new AssistantAction { Type = ActionType.Hotkey, Key = "CTRL+Z" }, Cap("Отменяю (Ctrl+Z).", "Undo (Ctrl+Z)."));

            if (s == "повтори действие" || s == "верни обратно" || s == "ctrl y" || s == "redo")
                return new ReflexMatch(new AssistantAction { Type = ActionType.Hotkey, Key = "CTRL+Y" }, Cap("Повторяю (Ctrl+Y).", "Redo (Ctrl+Y)."));

            if (s == "скопируй" || s == "копируй" || s == "копировать" || s == "copy")
                return new ReflexMatch(new AssistantAction { Type = ActionType.Hotkey, Key = "CTRL+C" }, Cap("Копирую (Ctrl+C).", "Copy (Ctrl+C)."));

            if (s == "вставь" || s == "вставить" || s == "paste")
                return new ReflexMatch(new AssistantAction { Type = ActionType.Hotkey, Key = "CTRL+V" }, Cap("Вставляю (Ctrl+V).", "Paste (Ctrl+V)."));

            if (s == "сохрани" || s == "сохранить" || s == "save")
                return new ReflexMatch(new AssistantAction { Type = ActionType.Hotkey, Key = "CTRL+S" }, Cap("Сохраняю (Ctrl+S).", "Save (Ctrl+S)."));

            if (s == "выдели всё" || s == "выдели все" || s == "select all")
                return new ReflexMatch(new AssistantAction { Type = ActionType.Hotkey, Key = "CTRL+A" }, Cap("Выделяю всё (Ctrl+A).", "Select all (Ctrl+A)."));

            if (s == "закрой вкладку" || s == "закрыть вкладку" || s == "close tab")
                return new ReflexMatch(new AssistantAction { Type = ActionType.Hotkey, Key = "CTRL+W" }, Cap("Закрываю вкладку (Ctrl+W).", "Closing tab (Ctrl+W)."));

            if (s == "новая вкладка" || s == "открой вкладку" || s == "открой новую вкладку" || s == "new tab")
                return new ReflexMatch(new AssistantAction { Type = ActionType.Hotkey, Key = "CTRL+T" }, Cap("Новая вкладка (Ctrl+T).", "New tab (Ctrl+T)."));

            if (s == "верни вкладку" || s == "открой закрытую вкладку" || s == "reopen tab")
                return new ReflexMatch(new AssistantAction { Type = ActionType.Hotkey, Key = "CTRL+SHIFT+T" }, Cap("Возвращаю вкладку.", "Reopening tab."));

            if (s == "обнови страницу" || s == "перезагрузи страницу" || s == "refresh" || s == "reload")
                return new ReflexMatch(new AssistantAction { Type = ActionType.Hotkey, Key = "CTRL+R" }, Cap("Обновляю страницу.", "Refreshing page."));

            if (s == "пролистай вниз" || s == "скролл вниз" || s == "scroll down")
                return new ReflexMatch(new AssistantAction { Type = ActionType.Scroll, X = 500, Y = 500, Steps = -4 }, Cap("Листаю вниз.", "Scrolling down."));

            if (s == "пролистай вверх" || s == "скролл вверх" || s == "scroll up")
                return new ReflexMatch(new AssistantAction { Type = ActionType.Scroll, X = 500, Y = 500, Steps = 4 }, Cap("Листаю вверх.", "Scrolling up."));

            // Guard: compound commands must go to the agent/pre-launch pipeline
            if (HasCompoundConjunction(s))
                return null;

            // 3. Window Switching / Close / Minimize / Maximize (0 ms HWND, immune to window dragging!)
            if (s == "следующее окно" || s == "переключи окно" || s == "переключись" || s == "другое окно" ||
                s == "альт таб" || s == "alt tab" || s == "switch window" || s == "next window")
                return new ReflexMatch(new AssistantAction { Type = ActionType.Hotkey, Key = "ALT+TAB" }, Cap("Переключаю окно.", "Switching window."));

            int wordCount = CountWords(s);

            if (StartsWithAny(s, SwitchVerbs) && !AgentOrchestrator.GoalHasMoreWorkAfterLaunch(s))
            {
                string switchApp = FindAppAlias(s);
                if (switchApp != null)
                    return new ReflexMatch(new AssistantAction { Type = ActionType.LaunchApp, Text = switchApp }, Cap("Переключаюсь на " + switchApp + ".", "Switching to " + switchApp + "."));
            }

            if (s == "закрой окно" || s == "закрыть окно" || s == "закрой это окно" || s == "закрой это" ||
                s == "close window" || s == "close this")
                return new ReflexMatch(new AssistantAction { Type = ActionType.CloseWindow, Text = "" }, Cap("Закрываю окно.", "Closing window."));

            if (StartsWithAny(s, CloseVerbs) && wordCount <= 3)
            {
                string closeApp = FindAppAlias(s);
                if (closeApp != null)
                    return new ReflexMatch(new AssistantAction { Type = ActionType.CloseWindow, Text = closeApp }, Cap("Закрываю " + closeApp + ".", "Closing " + closeApp + "."));
            }

            if (s == "сверни" || s == "сверни окно" || s == "свернуть" || s == "свернуть окно" ||
                s == "minimize" || s == "minimize window")
                return new ReflexMatch(new AssistantAction { Type = ActionType.MinimizeWindow, Text = "" }, Cap("Сворачиваю окно.", "Minimizing window."));

            if (StartsWithAny(s, MinimizeVerbs) && wordCount <= 3)
            {
                string minApp = FindAppAlias(s);
                if (minApp != null)
                    return new ReflexMatch(new AssistantAction { Type = ActionType.MinimizeWindow, Text = minApp }, Cap("Сворачиваю " + minApp + ".", "Minimizing " + minApp + "."));
            }

            if (s == "разверни" || s == "разверни окно" || s == "развернуть" || s == "развернуть окно" ||
                s == "на весь экран" || s == "maximize" || s == "maximize window")
                return new ReflexMatch(new AssistantAction { Type = ActionType.MaximizeWindow, Text = "" }, Cap("Разворачиваю окно.", "Maximizing window."));

            if (StartsWithAny(s, MaximizeVerbs) && wordCount <= 3)
            {
                string maxApp = FindAppAlias(s);
                if (maxApp != null)
                    return new ReflexMatch(new AssistantAction { Type = ActionType.MaximizeWindow, Text = maxApp }, Cap("Разворачиваю " + maxApp + ".", "Maximizing " + maxApp + "."));
            }

            // 4. Quick URLs & 0 ms Instant Browser Search (single-intent only)
            if (!AgentOrchestrator.GoalHasMoreWorkAfterLaunch(s))
            {
                if (s == "открой ютуб" || s == "открой youtube" || s == "запусти ютуб" || s == "open youtube")
                    return new ReflexMatch(new AssistantAction { Type = ActionType.OpenUrl, Text = "https://www.youtube.com" }, Cap("Открываю YouTube.", "Opening YouTube."));
                if (s == "открой гугл" || s == "открой google" || s == "open google")
                    return new ReflexMatch(new AssistantAction { Type = ActionType.OpenUrl, Text = "https://www.google.com" }, Cap("Открываю Google.", "Opening Google."));
            }

            string ytQuery = TryExtractPrefixQuery(raw, s, new[]
            {
                "найди в ютубе ", "поищи в ютубе ", "открой в ютубе ",
                "найди на ютубе ", "поищи на ютубе ",
                "search youtube for ", "youtube "
            });
            if (ytQuery != null && ytQuery.Length >= 2)
            {
                return new ReflexMatch(
                    new AssistantAction { Type = ActionType.OpenUrl, Text = "https://www.youtube.com/results?search_query=" + Uri.EscapeDataString(ytQuery) },
                    Cap("Ищу на YouTube: " + ytQuery, "Searching YouTube: " + ytQuery));
            }

            string explicitGoogleQuery = TryExtractPrefixQuery(raw, s, new[]
            {
                "найди в гугле ", "поищи в гугле ", "открой в гугле ",
                "загугли в браузере ", "search google for ", "google search "
            });
            if (explicitGoogleQuery != null && explicitGoogleQuery.Length >= 2)
            {
                return new ReflexMatch(
                    new AssistantAction { Type = ActionType.OpenUrl, Text = "https://www.google.com/search?q=" + Uri.EscapeDataString(explicitGoogleQuery) },
                    Cap("Открываю Google: " + explicitGoogleQuery, "Searching Google: " + explicitGoogleQuery));
            }

            string directGoogleQuery = TryExtractPrefixQuery(raw, s, new[]
            {
                "загугли ", "погугли ", "google "
            });
            if (directGoogleQuery != null && directGoogleQuery.Length >= 2 && !HasFactualHudCue(s))
            {
                return new ReflexMatch(
                    new AssistantAction { Type = ActionType.OpenUrl, Text = "https://www.google.com/search?q=" + Uri.EscapeDataString(directGoogleQuery) },
                    Cap("Открываю Google: " + directGoogleQuery, "Searching Google: " + directGoogleQuery));
            }

            // 5. Pure single-intent launch commands
            if (AgentOrchestrator.GoalHasMoreWorkAfterLaunch(s))
                return null;

            if (!StartsWithLaunchVerb(s))
                return null;

            string appKey = FindAppAlias(s);
            if (appKey == null)
                return null;

            return new ReflexMatch(
                new AssistantAction { Type = ActionType.LaunchApp, Text = appKey },
                Cap("Открываю " + appKey + ".", "Opening " + appKey + "."));
        }

        internal static bool HasVisualCue(string goal)
        {
            string s = (goal ?? "").Trim().ToLowerInvariant();
            if (s.Length == 0) return false;
            if (FindAppAlias(s) != null)
                return true;
            for (int i = 0; i < VisualOrActionCues.Length; i++)
            {
                if (s.IndexOf(VisualOrActionCues[i], StringComparison.Ordinal) >= 0)
                    return true;
            }
            return false;
        }

        internal static bool HasCursorDeicticCue(string goal)
        {
            string s = (goal ?? "").Trim().ToLowerInvariant();
            if (s.Length == 0) return false;
            string[] cues = new[]
            {
                "сюда", "здесь", "тут", "под курсор", "под мышк", "навед", "вот эт",
                "look here", "under cursor", "right here", "this button", "this icon"
            };
            for (int i = 0; i < cues.Length; i++)
            {
                if (s.IndexOf(cues[i], StringComparison.Ordinal) >= 0)
                    return true;
            }
            return false;
        }

        internal static bool CanUseTextOnlyPath(string goal)
        {
            string s = (goal ?? "").Trim().ToLowerInvariant();
            if (s.Length < 4) return false;

            if (HasVisualCue(s))
                return false;

            if (s.EndsWith("?", StringComparison.Ordinal))
                return true;

            for (int i = 0; i < TextOnlyCues.Length; i++)
            {
                if (s.IndexOf(TextOnlyCues[i], StringComparison.Ordinal) >= 0)
                    return true;
            }
            return false;
        }

        internal static string TryExtractPreSearchQuery(string goal)
        {
            string raw = (goal ?? "").Trim();
            if (raw.Length < 4) return null;
            string s = raw.ToLowerInvariant();

            if (FindAppAlias(s) != null ||
                s.IndexOf("нажм", StringComparison.Ordinal) >= 0 ||
                s.IndexOf("клик", StringComparison.Ordinal) >= 0 ||
                s.IndexOf("нарис", StringComparison.Ordinal) >= 0 ||
                s.IndexOf("click", StringComparison.Ordinal) >= 0 ||
                s.IndexOf("draw", StringComparison.Ordinal) >= 0)
                return null;

            string[] stripPrefixes = new[]
            {
                "найди в интернете ", "поищи в интернете ", "узнай в интернете ",
                "погугли ", "загугли ", "search web for ", "search online for ",
                "google ", "look up "
            };
            for (int i = 0; i < stripPrefixes.Length; i++)
            {
                string p = stripPrefixes[i];
                if (s.StartsWith(p, StringComparison.Ordinal))
                {
                    string q = raw.Substring(p.Length).Trim().TrimEnd('?', '.', '!', ',');
                    return q.Length >= 3 ? q : null;
                }
            }

            string[] keepQueryTriggers = new[]
            {
                "курс ", "какой курс ", "погода ", "какая погода ", "последняя версия ",
                "weather in ", "price of ", "latest version of "
            };
            for (int i = 0; i < keepQueryTriggers.Length; i++)
            {
                if (s.IndexOf(keepQueryTriggers[i], StringComparison.Ordinal) >= 0)
                {
                    string q = raw.TrimEnd('?', '.', '!', ',');
                    return q.Length >= 3 ? q : null;
                }
            }
            return null;
        }

        internal static string TryParseWorkModeSwitch(string goal)
        {
            string s = (goal ?? "").Trim().ToLowerInvariant().TrimEnd('.', '!', '?', ',', '…');
            if (s.Length == 0) return null;

            if (s == "режим work" || s == "режим ворк" || s == "режим работы" || s == "режим крафт" ||
                s == "включи режим work" || s == "включи режим ворк" || s == "включи work" ||
                s == "work mode" || s == "craft mode" || s == "deep mode")
                return "work";

            if (s == "режим flash" || s == "режим флэш" || s == "режим флеш" || s == "быстрый режим" ||
                s == "включи режим flash" || s == "включи режим флеш" || s == "включи flash" ||
                s == "flash mode" || s == "fast mode")
                return "flash";

            return null;
        }

        internal static bool IsCraftTask(string goal)
        {
            string s = (goal ?? "").Trim().ToLowerInvariant();
            if (s.Length == 0) return false;
            string[] craftCues = new[]
            {
                "детализирован", "в деталях", "подробн", "по шагам", "пошагов",
                "реалистичн", "не спеш", "аккуратн", "качествен",
                "домик", "пейзаж", "портрет", "замок", "корабл", "торт",
                "detailed", "step by step", "elaborate", "realistic", "take your time",
                "landscape", "portrait", "castle"
            };
            for (int i = 0; i < craftCues.Length; i++)
            {
                if (s.IndexOf(craftCues[i], StringComparison.Ordinal) >= 0)
                    return true;
            }
            return false;
        }

        internal static bool ShouldUseSmartModel(string goal, int step, string workMode)
        {
            return AppConfig.NormalizeWorkMode(workMode) == "work";
        }

        internal static bool ShouldUseSmartModel(string goal, int step)
        {
            if (step >= 3) return true;
            string raw = (goal ?? "").Trim();
            if (raw.Length >= 140) return true;
            string s = raw.ToLowerInvariant();
            string[] complexCues = new[]
            {
                "подробно", "подумай", "проанализируй", "сравни", "архитектур",
                "оптимизир", "почему не работает", "исправь ошибку", "разбери код",
                "напиши скрипт", "напиши код", "таблиц",
                "analyze", "compare", "architecture", "debug", "fix error",
                "write code", "in detail", "step by step"
            };
            for (int i = 0; i < complexCues.Length; i++)
            {
                if (s.IndexOf(complexCues[i], StringComparison.Ordinal) >= 0)
                    return true;
            }
            return false;
        }

        internal static bool TryStripWakeWord(string rawText, bool inFollowUpWindow, out string cleanedGoal, out bool wokeByName)
        {
            cleanedGoal = "";
            wokeByName = false;
            string raw = (rawText ?? "").Trim();
            if (raw.Length == 0) return false;

            if (AgentOrchestrator.IsStopCommand(raw))
            {
                cleanedGoal = raw;
                return true;
            }

            string lower = raw.ToLowerInvariant();
            string[] wakePrefixes = new[]
            {
                "эй даг", "слушай даг", "привет даг", "окей даг",
                "hey dag", "ok dag", "okay dag", "hi dag",
                "даг", "дак", "dag"
            };

            for (int i = 0; i < wakePrefixes.Length; i++)
            {
                string wp = wakePrefixes[i];
                if (lower.StartsWith(wp, StringComparison.Ordinal))
                {
                    bool boundaryOk = lower.Length == wp.Length || !char.IsLetterOrDigit(lower[wp.Length]);
                    if (boundaryOk)
                    {
                        wokeByName = true;
                        cleanedGoal = raw.Substring(wp.Length).TrimStart(' ', ',', ':', '.', '!', '?', '-', '—', '\t').Trim();
                        return true;
                    }
                }
            }

            if (inFollowUpWindow)
            {
                cleanedGoal = raw;
                return true;
            }

            return false;
        }

        internal static string TryExtractPreLaunchApp(string goal)
        {
            string s = (goal ?? "").Trim().ToLowerInvariant();
            if (s.Length == 0) return null;
            if (!AgentOrchestrator.GoalHasMoreWorkAfterLaunch(s))
                return null;

            // Pre-launch ONLY when the phrase explicitly asks to open/enter/launch an app or says "в <app> напиши/нарисуй"
            bool explicitLaunch = StartsWithLaunchVerb(s) ||
                                  s.IndexOf("открой ", StringComparison.Ordinal) >= 0 ||
                                  s.IndexOf("запусти ", StringComparison.Ordinal) >= 0 ||
                                  s.IndexOf("зайди в ", StringComparison.Ordinal) >= 0 ||
                                  s.IndexOf("в paint ", StringComparison.Ordinal) >= 0 ||
                                  s.IndexOf("в пеинт", StringComparison.Ordinal) >= 0 ||
                                  s.IndexOf("в пейнт", StringComparison.Ordinal) >= 0 ||
                                  s.IndexOf("в паинт", StringComparison.Ordinal) >= 0 ||
                                  s.IndexOf("в пайнт", StringComparison.Ordinal) >= 0;
            if (!explicitLaunch)
            {
                // Implicit Paint pre-launch for drawing requests ("нарисуй детализированный домик", "draw a house")
                bool asksToDraw = s.IndexOf("нарисуй", StringComparison.Ordinal) >= 0 ||
                                  s.IndexOf("рисуй", StringComparison.Ordinal) >= 0 ||
                                  s.IndexOf("draw ", StringComparison.Ordinal) >= 0;
                if (asksToDraw && FindAppAlias(s) == null && !IsHudAnnotationCue(s))
                    return "mspaint";
                return null;
            }

            return FindAppAlias(s);
        }

        private static string TryExtractPrefixQuery(string raw, string lower, string[] prefixes)
        {
            for (int i = 0; i < prefixes.Length; i++)
            {
                string p = prefixes[i];
                if (lower.StartsWith(p, StringComparison.Ordinal))
                {
                    string q = raw.Substring(p.Length).Trim().TrimEnd('?', '.', '!', ',');
                    return q.Length >= 2 ? q : null;
                }
            }
            return null;
        }

        private static bool HasFactualHudCue(string s)
        {
            string[] cues = new[]
            {
                "курс", "погод", "сколько", "кто ", "когда ", "почему",
                "что такое", "расскажи", "объясни", "ответь", "напиши",
                "latest", "price", "weather", "what is", "who is", "how much", "explain"
            };
            for (int i = 0; i < cues.Length; i++)
            {
                if (s.IndexOf(cues[i], StringComparison.Ordinal) >= 0)
                    return true;
            }
            return false;
        }

        private static bool IsHudAnnotationCue(string s)
        {
            string[] cues = new[]
            {
                "стрелк", "кружок вокруг", "обвед", "подсвет", "рамк", "на экране",
                "arrow", "highlight", "box around", "on screen", "overlay"
            };
            for (int i = 0; i < cues.Length; i++)
            {
                if (s.IndexOf(cues[i], StringComparison.Ordinal) >= 0)
                    return true;
            }
            return false;
        }

        private static bool HasCompoundConjunction(string s)
        {
            return s.IndexOf(" и ", StringComparison.Ordinal) >= 0 ||
                   s.IndexOf(" and ", StringComparison.Ordinal) >= 0 ||
                   s.IndexOf(" потом ", StringComparison.Ordinal) >= 0 ||
                   s.IndexOf(" затем ", StringComparison.Ordinal) >= 0 ||
                   s.IndexOf(" then ", StringComparison.Ordinal) >= 0 ||
                   s.IndexOf(',') >= 0;
        }

        private static int CountWords(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            string[] parts = s.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            return parts.Length;
        }

        private static bool StartsWithLaunchVerb(string s)
        {
            return StartsWithAny(s, LaunchVerbs);
        }

        private static bool StartsWithAny(string s, string[] verbs)
        {
            for (int i = 0; i < verbs.Length; i++)
            {
                if (s.StartsWith(verbs[i], StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        private static string FindAppAlias(string s)
        {
            for (int i = 0; i < AppAliases.Length; i++)
            {
                string alias = AppAliases[i].Key;
                int idx = s.IndexOf(alias, StringComparison.OrdinalIgnoreCase);
                if (idx >= 0)
                {
                    bool leftOk = idx == 0 || !char.IsLetterOrDigit(s[idx - 1]);
                    int end = idx + alias.Length;
                    bool rightOk = end >= s.Length || !char.IsLetterOrDigit(s[end]);
                    if (leftOk && rightOk)
                        return AppAliases[i].Value;
                }
            }
            return null;
        }
    }
}
