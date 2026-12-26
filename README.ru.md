<p align="center">
  <img src="docs/images/dag-github-icon.png" alt="Логотип Dag" width="128">
</p>

<h1 align="center">Dag v0.6</h1>

<p align="center">
  <strong>Open-source автономный AI-помощник для Windows в одном <code>.exe</code> без установки</strong>
</p>

<p align="center">
  <a href="#дорожная-карта-и-статус-ранней-версии"><img src="https://img.shields.io/badge/Status-Early%20Alpha%20v0.6-orange.svg" alt="Early Alpha v0.6"></a>
  <a href="https://github.com/Winston3207/Dag/actions/workflows/build.yml"><img src="https://github.com/Winston3207/Dag/actions/workflows/build.yml/badge.svg" alt="Build and Test"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-blue.svg" alt="License: MIT"></a>
  <a href="#быстрый-старт"><img src="https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-0078D4.svg" alt="Platform: Windows"></a>
</p>

<p align="center">
  <a href="https://github.com/Winston3207/Dag/releases/latest"><img src="https://img.shields.io/badge/⬇_Скачать_Dag_v0.6_(.exe)-10B981?style=for-the-badge" alt="Скачать Dag v0.6"></a>
  <a href="https://github.com/Winston3207/Dag/issues/new?template=feature_request.yml"><img src="https://img.shields.io/badge/💡_Предложить_идею-7C3AED?style=for-the-badge" alt="Предложить идею"></a>
  <a href="https://github.com/Winston3207/Dag/issues/new?template=bug_report.yml"><img src="https://img.shields.io/badge/🐛_Сообщить_о_баге-DC2626?style=for-the-badge" alt="Сообщить о баге"></a>
</p>

<p align="center">
  <a href="README.md">English</a> | <strong>Русский</strong>
</p>

> [!WARNING]
> **Ранняя сырая версия (`v0.6 Alpha`):** Dag сейчас находится на **очень ранней стадии разработки**. Это экспериментальный прототип — часть сценариев, управление играми или сложные задачи могут работать нестабильно. Проект активно обновляется и дорабатывается с каждым релизом. Если вы нашли баг или хотите предложить, что добавить в Dag дальше — обязательно напишите в [Issues](https://github.com/Winston3207/Dag/issues/new/choose)!

Лёгкий и быстрый open-source AI-помощник рабочего стола для Windows, собираемый в один файл `Dag.exe` (`.NET Framework 4.8`, без установочных пакетов). Dag анализирует экран по запросу, слушает речь локально через Whisper (Vulkan GPU или CPU) или через облачный STT, рисует подсказки поверх экрана и автономно управляет окнами, играми и файлами через любую OpenAI-совместимую vision-модель.

<p align="center">
  <img src="docs/images/dag-settings-glass.png" alt="Настройки Dag v0.6 в стиле Liquid Glass" width="540">
</p>
<p align="center">
  <img src="docs/images/dag-pill-work.png" alt="Плавающая панель Dag v0.6 в режиме Work" width="540">
</p>

## Основные возможности

- **Плавающая панель и настройки в стиле Liquid Glass (`BottomBarWindow.cs`):** матовое полупрозрачное стекло поверх рабочего стола (исключено из захвата экрана через `WDA_EXCLUDEFROMCAPTURE`), 3 вкладки настроек (**Модели и API**, **Голос и STT**, **Управление**), полная локализация **EN + RU** и пружинный переключатель `Flash | Work`.
- **Два режима — `Flash` и `Work`:**
  - `Flash`: мгновенные локальные рефлексы (`0 мс` до API для запуска программ, таймеров, отмены, прокрутки, поиска) и быстрые одношаговые ответы.
  - `Work`: автономный многошаговый режим (до 48 шагов) с планом `<plan>`, ожиданием изменений экрана `wait_for_screen`, лупой `zoom_region` 1:1 и финальной самопроверкой.
- **Управление Windows, играми и про-приложениями (`DesktopExecutor.cs`, `UiTreeInspector.cs`):**
  - Аппаратные скан-коды клавиатуры и удержание клавиш (`key_hold`, например `W+SHIFT`, `SPACE`) + плавные относительные повороты камеры (`mouse_move_rel`) для 3D-игр и видеоредакторов.
  - Универсальный запуск любых установленных приложений через индекс меню «Пуск» (`launch_app`: Blender, OBS, CapCut, Premiere, Steam, Minecraft и др.) + переключение `focus_window`.
  - Мгновенные локальные таймеры и напоминания за `0 мс` (`set_timer`, например *«поставь таймер на 5 минут»*) со звуковым сигналом и уведомлением на HUD.
  - Инспекция UI Automation (`ui_invoke`, `ui_set_value`), проверка фокуса `[TEXT_READY]`, умная вставка через буфер (до 8 000 символов) и призрачный курсор.
- **Безопасные инструменты созидания (`LocalTools.cs`):**
  - Строгая песочница (`Рабочий стол`, `Документы`, `Загрузки`, `Temp`) с защитой от path traversal, чувствительных файлов (`.env`, `config.json`) и исполняемых скриптов (`.exe/.bat/.ps1/.lnk`).
  - `file_read`, `file_write` (`.html/.css/.js/.ts/.py/.svg/.md/.json/.txt`), `list_dir`, `mkdir`, `file_move`, `clipboard_read/write` и безопасный `open_path` по allowlist.
  - Встроенный веб-поиск (`WebResearchTool.cs`), 3-уровневая GZip-память (`MemoryStore.cs`) и локальное самообучение (`SkillLearner.cs`).
- **Голосовой ввод без озвучки (`VoiceEngine.cs`):** только визуальная обратная связь (без TTS). Поддержка локального `whisper.cpp` (Vulkan GPU / CPU), облачного STT (`gpt-4o-transcribe`), режимов Live, Wake Word (`«Даг»`) и Push-to-Talk (`Right Alt`).
- **Стандартные пресеты OpenAI-совместимых провайдеров:** **OpenAI**, **OpenRouter**, **Google Gemini**, **Groq** и **Local (Ollama / LM Studio)** — либо любой собственный HTTPS-эндпоинт.

## Быстрый старт

### Вариант 1: Скачать готовый `Dag.exe` (без кода и компиляции)
1. Перейдите в раздел [**Releases → Latest**](https://github.com/Winston3207/Dag/releases/latest) и скачайте архив **`Dag-v0.6-win-x64.zip`**.
2. Распакуйте архив в любую папку (важно, чтобы `Dag.exe` и папка `ui_assets` лежали рядом).
3. Запустите **`Dag.exe`** двойным кликом *(если Windows SmartScreen покажет предупреждение из-за отсутствия платной цифровой подписи — нажмите **Подробнее → Выполнить в любом случае**, либо соберите `.exe` сами из исходников ниже)*.
4. Нажмите на шестерёнку (`⚙`), выберите пресет (`OpenAI`, `OpenRouter`, `Gemini`, `Groq` или `Local`), вставьте API-ключ, нажмите **Список** для выбора vision-модели и **Сохранить**.

### Вариант 2: Собрать из исходного кода
- Windows 10 / 11 (x64)
- Встроенный компилятор .NET Framework 4.8 (`csc.exe`, уже есть в Windows — Visual Studio и NuGet не нужны)

```powershell
git clone https://github.com/Winston3207/Dag.git
cd Dag
.\Build.cmd
.\Dag.exe --test
.\Dag.exe
```

### Опционально: локальный Whisper STT
Текстовый ввод и облачный STT работают сразу. Для быстрого офлайн-распознавания речи:

```powershell
# Скачает whisper.cpp (Windows x64) и компактную модель 'small' (~190 МБ)
.\scripts\download-whisper.ps1 -Model small

# Или более точную модель 'large-v3-turbo' (~574 МБ)
.\scripts\download-whisper.ps1 -Model turbo
```

Для ускорения на GPU (AMD/NVIDIA/Intel) распакуйте Vulkan-сборку `whisper.cpp` в папку `whisper-vulkan\` рядом с `Dag.exe`.

## Дорожная карта и статус ранней версии

Dag развивается открыто и обновляется пошагово:

- **v0.6 (Текущая — ранняя альфа):** интерфейс Liquid Glass, режимы `Flash | Work`, песочница инструментов создания файлов, аппаратные скан-коды для игр, локальные таймеры за 0 мс, запуск любых программ из меню «Пуск».
- **v0.7 (Далее):** усиленная автономная самопроверка, ещё более точное управление играми и про-программами, новые локальные рефлексы по запросам сообщества.
- **v1.0 (Цель):** стабильный автономный AI-помощник Windows для повседневной работы.

## Идеи, баги и обратная связь

Так как Dag — ранняя версия, **ваши идеи и баг-репорты напрямую определяют, что появится в следующем обновлении** (можно писать на русском или английском):

- 💡 **Есть идея, что добавить в Dag дальше?** → [Предложить идею](https://github.com/Winston3207/Dag/issues/new?template=feature_request.yml) (или поставьте 👍 уже открытым идеям)
- 🐛 **Нашли баг, кривой клик или вылет?** → [Сообщить о баге](https://github.com/Winston3207/Dag/issues/new?template=bug_report.yml)
- 🛠️ **Хотите помочь кодом?** → Смотрите [CONTRIBUTING.md](CONTRIBUTING.md)

## Безопасность и приватность

- **Шифрование ключей:** API-ключ шифруется локально через Windows **DPAPI** (`CurrentUser`) в `%LocalAppData%\ScreenAssistant\config.json` и никогда не хранится открытым текстом.
- **3 уровня защиты:** `Request Review` (подтверждение каждого действия), `Auto` *(по умолчанию)*, `Turbo` (полный автопилот с мгновенным стопом по кнопке микрофона, движению мыши, слову «стой» или двойному `Esc`).
- **Скрытие от скриншотов:** `WDA_EXCLUDEFROMCAPTURE` гарантирует, что Dag не захватывает собственное окно.
- **Ноль телеметрии:** запросы уходят только на выбранный вами API-эндпоинт и при явном веб-поиске.

## Лицензия

Проект распространяется по лицензии [MIT](LICENSE).
