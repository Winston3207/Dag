# Contributing to Dag

Thank you for checking out **Dag**!

> **Early Alpha Notice:** Dag `v0.6` is an early, rapidly evolving prototype. Expect rough edges — your bug reports, feature ideas, and pull requests directly shape `v0.7` and `v1.0`.

## Ways to Help

1. **Report a Bug** — Found a misclick, crash, voice issue, or broken game control? Open a [Bug Report](../../issues/new?template=bug_report.yml). You can write in **English or Russian**.
2. **Suggest What to Build Next** — Have an idea for a new reflex, tool, UI improvement, or app integration? Open a [Feature Idea](../../issues/new?template=feature_request.yml) or upvote existing ideas with 👍.
3. **Submit a Pull Request** — Small, focused PRs are always welcome.

## Development Rules

Dag compiles into a single zero-install `.NET Framework 4.8` executable using the built-in Windows C# 5.0 compiler (`csc.exe`):

- **C# 5.0 syntax only:** Do not use `$"..."` interpolated strings, `?.`, `??=`, `out var`, `using var`, `=>` expression-bodied members, tuples, `nameof`, or auto-property initializers.
- **No TTS (`System.Speech.dll`):** Dag provides visual-only feedback.
- **Bilingual UI (`EN + RU`):** Add every user-facing string to `src/Localization.cs` in both English and Russian.
- **Privacy & Safety:** Never commit API keys, personal paths, or proprietary provider endpoints. Keep `LocalTools.cs` sandboxed.

## Build & Verify Before Opening a PR

```powershell
.\Build.cmd
.\Dag.exe --test
.\Dag.exe --gui-test
```

All automated checks (`Dag.exe --test`) and the headless GUI smoke test (`Dag.exe --gui-test`) must pass with zero compiler warnings.
