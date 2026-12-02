# Contributing to PvZ Fusion Translation

Thank you for helping translate and improve *Plants vs. Zombies: Fusion*! Whether you are fixing a typo, translating a new game mode, reporting untranslated text, or improving the build/localization tools, this guide covers how to contribute smoothly.

---

## Ways to Contribute

| Contribution Type | How to Start |
|---|---|
| **Submit Translation Edits** | Edit JSON/textures with [PvZ Fusion Localizer](docs/LOCALIZER.md) and open a **Pull Request** |
| **Report Untranslated Text** | Open a [Report Untranslated Text](https://github.com/Tproplay/Pvz-Fusion-Translation-Lite/issues/new?template=report_untranslated.yml) issue (or click **Help -> Report Untranslated** inside Localizer) |
| **Report Game Bugs / Crashes** | Open a [Bug / Crash Report](https://github.com/Tproplay/Pvz-Fusion-Translation-Lite/issues/new?template=bug_report.yml) issue |
| **Localizer Feedback** | Open a [Localizer Feedback](https://github.com/Tproplay/Pvz-Fusion-Translation-Lite/issues/new?template=localizer_feedback.yml) issue |
| **Community Discussion** | Join the [Discord Server](https://discord.gg/mDeAWbfnKP) |

---

## Pull Request Workflow (Translators)

1. **Fork & Clone**
   - Fork [`Tproplay/Pvz-Fusion-Translation-Lite`](https://github.com/Tproplay/Pvz-Fusion-Translation-Lite) to your GitHub account.
   - Clone your fork locally and create a descriptive branch:
     ```powershell
     git checkout -b fix/odyssey-typos
     ```

2. **Edit Using PvZ Fusion Localizer (Recommended)**
   - Follow the [Localizer Setup Guide](docs/LOCALIZER.md#setup-guide) to launch `PvzFusionLocalizer.exe` against your cloned repo.
   - Make your edits in **String Tables (`Ctrl+2`)** or **Textures (`Ctrl+3`)**.
   - Check the **Warnings** filter before saving — resolve any placeholder (`{0}`), rich-text tag, or protected-enum warnings.
   - Save your changes (`Ctrl+S` / `Ctrl+Shift+S`).

3. **Test Your Changes (Optional but Appreciated)**
   - Run the Python unit test suite:
     ```powershell
     .\.venv\Scripts\python.exe -m unittest discover -s tests -v
     ```
   - If you have a local PC game copy, you can run a PC build from **Build & Audit (`Ctrl+4`)** or via CLI:
     ```powershell
     .\.venv\Scripts\python.exe scripts\build_pc.py
     ```

4. **Commit & Open a Pull Request**
   - Commit only the translation/code files you intended to change (avoid committing temporary `build/` outputs or personal game files):
     ```powershell
     git add localization/
     git commit -m "Translate Odyssey buff descriptions"
     git push origin fix/odyssey-typos
     ```
   - Open a Pull Request against `main` on GitHub and summarize what you translated or fixed (include screenshots if you verified in-game).

---

## Translation Data Rules

To keep builds deterministic and prevent in-game crashes, please follow these project rules:

1. **JSON-Only Translations**
   - All translations live under `localization/<locale>/` (never hardcode translations inside Python scripts).
2. **Preserve Placeholders & Unity Rich-Text Tags**
   - Keep numeric placeholders (`{0}`, `{1}`, ...) intact.
   - Keep Unity tags balanced (`<color=...>...</color>`, `<b>...</b>`, `<i>...</i>`, `<size=...>...</size>`, `<align=...>`) and verify them in Localizer's live preview.
3. **1-Based Capture Groups in Regex Rules**
   - In `Strings/core/translation_regexs.json`, dynamic capture group replacements must use **1-based** indexing (`{1}`, `{2}` or `$1`, `$2`). Never use `{0}` as a regex capture reference.
4. **Do Not Translate Protected Internal Enums**
   - Entries listed in `Strings/config/shooting_group_names.json` are parsed dynamically by the game via reflection/`Enum.Parse()`. Translating them will crash the game or corrupt save files.
5. **Keep Existing Ordering**
   - Do not reorder `-------Section` / `-------Version-X.Y` markers in `Strings/core/translation_strings.json` or IL2CPP IDs in `Enums/*.json`.

---

## Translation Folder Layout (`localization/<locale>/`)

```text
localization/<locale>/
├── locale.json                    # Locale metadata (name, native_name, game_version)
├── Almanac/                       # Plant & Zombie Almanac + type tables
├── Editor/                        # Level Editor help & Custom Level Converter maps
├── Strings/
│   ├── core/                      # translation_strings.json, translation_regexs.json, changelog.txt
│   ├── modes/                     # abyss_buffs, odyssey_evolution, travel_buffs, tips_fs, tips_iz, etc.
│   ├── android/                   # Android-specific overrides & fallbacks
│   └── config/                    # Internal maps & protected enum guards
├── Enums/                         # IL2CPP enum ID/name tables
├── Fonts/                         # Locale TrueType font (e.g. English.ttf)
└── Textures/                      # Localized UI/sprite overrides
```

---

## Code & Toolkit Contributions

- **Python (`scripts/`)**: Follow existing helpers in `scripts/lib/common.py` (such as `resolve_data_file`), and run `.\.venv\Scripts\python.exe -m unittest discover -s tests -v` before opening a PR.
- **C# / WPF (`tools/PvzFusionLocalizer/`)**: Target `.NET 10` (`net10.0-windows`), keep changes clean with `dotnet build tools\PvzFusionLocalizer\PvzFusionLocalizer.csproj -c Release` (0 warnings/errors), and test `--mcp` compatibility if modifying `LocaleRepository` or `McpServer`.
