using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using PvzFusionLocalizer.Helpers;
using PvzFusionLocalizer.Models;

namespace PvzFusionLocalizer.Services;

public sealed record FileStateSnapshot(string FullPath, DateTime LastWriteTimeUtc, string Sha256Hex);

public sealed class LocaleRepository
{
    private static readonly JsonSerializerOptions JsonWriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public string RepoRoot { get; }
    public string LocalizationRoot => Path.Combine(RepoRoot, "localization");
    public string DumpsDir => Path.Combine(LocalizationRoot, "Dumps");

    public LocaleRepository(string repoRoot)
    {
        RepoRoot = Path.GetFullPath(repoRoot);
    }

    public static string? FindRepoRoot(string startDir)
    {
        var dir = new DirectoryInfo(startDir);
        while (dir != null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "localization")) &&
                Directory.Exists(Path.Combine(dir.FullName, "scripts")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        return null;
    }

    public List<LocaleManifest> DiscoverLocales()
    {
        var results = new List<LocaleManifest>();
        if (!Directory.Exists(LocalizationRoot))
        {
            return results;
        }

        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Dumps", "Enhanced", "untranslated_screenshot"
        };

        foreach (var dir in Directory.GetDirectories(LocalizationRoot).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            var code = Path.GetFileName(dir);
            if (reserved.Contains(code) || code.StartsWith('.'))
            {
                continue;
            }

            var manifestPath = Path.Combine(dir, "locale.json");
            LocaleManifest manifest;
            if (File.Exists(manifestPath))
            {
                manifest = JsonSerializer.Deserialize<LocaleManifest>(File.ReadAllText(manifestPath, Encoding.UTF8))
                           ?? new LocaleManifest { Code = code, Name = code, NativeName = code };
                if (string.IsNullOrWhiteSpace(manifest.Code))
                {
                    manifest.Code = code;
                }
            }
            else
            {
                manifest = new LocaleManifest { Code = code, Name = code, NativeName = code };
            }

            results.Add(manifest);
        }

        return results;
    }

    public LocaleManifest CreateLocale(string code, string name, string nativeName, bool seedFromEnglish, string gameVersion = "4.2")
    {
        code = code.Trim();
        if (string.IsNullOrWhiteSpace(code))
        {
            throw new ArgumentException("Locale code cannot be empty.");
        }

        var targetDir = Path.Combine(LocalizationRoot, code);
        if (Directory.Exists(targetDir))
        {
            throw new InvalidOperationException($"Locale '{code}' already exists.");
        }

        var enDir = Path.Combine(LocalizationRoot, "en");
        if (!Directory.Exists(enDir))
        {
            throw new DirectoryNotFoundException($"Reference English locale not found at {enDir}");
        }

        Directory.CreateDirectory(targetDir);
        foreach (var sub in new[] { "Strings", "Almanac", "Enums", "Fonts", "Textures" })
        {
            Directory.CreateDirectory(Path.Combine(targetDir, sub));
        }

        CopyDirectoryRecursive(Path.Combine(enDir, "Fonts"), Path.Combine(targetDir, "Fonts"));
        if (seedFromEnglish)
        {
            CopyDirectoryRecursive(Path.Combine(enDir, "Textures"), Path.Combine(targetDir, "Textures"));
        }

        foreach (var sub in new[] { "Strings", "Almanac", "Editor", "Enums" })
        {
            var srcSub = Path.Combine(enDir, sub);
            var dstSub = Path.Combine(targetDir, sub);
            if (!Directory.Exists(srcSub)) continue;

            foreach (var file in Directory.GetFiles(srcSub, "*", SearchOption.AllDirectories))
            {
                var relPath = Path.GetRelativePath(srcSub, file);
                var fileName = Path.GetFileName(file);
                var dstFile = Path.Combine(dstSub, relPath);
                var dstParent = Path.GetDirectoryName(dstFile);
                if (!string.IsNullOrEmpty(dstParent))
                {
                    Directory.CreateDirectory(dstParent);
                }

                if (seedFromEnglish || IsStructuralFile(fileName))
                {
                    File.Copy(file, dstFile, overwrite: true);
                }
                else
                {
                    SeedBlankJsonOrText(file, dstFile);
                }
            }
        }

        var resolvedName = string.IsNullOrWhiteSpace(name) ? code : name.Trim();
        var manifest = new LocaleManifest
        {
            Code = code,
            Name = resolvedName,
            NativeName = string.IsNullOrWhiteSpace(nativeName) ? resolvedName : nativeName.Trim(),
            Font = "Fonts/English.ttf",
            GameVersion = string.IsNullOrWhiteSpace(gameVersion) ? "4.2" : gameVersion.Trim()
        };
        SaveManifest(manifest);
        return manifest;
    }

    public void SaveManifest(LocaleManifest manifest)
    {
        var path = Path.Combine(LocalizationRoot, manifest.Code, "locale.json");
        WriteTextAtomic(path, JsonSerializer.Serialize(manifest, JsonWriteOptions));
    }

    public List<TableDescriptor> GetTablesForLocale(string localeCode)
    {
        var tables = new List<TableDescriptor>
        {
            new() { Id = "strings_main", ShortName = "Main UI & Metadata", DisplayName = "Main UI & Metadata (translation_strings.json)", Category = "Strings", RelativePath = "Strings/core/translation_strings.json", Kind = TableKind.FlatDict, Description = "Core UI labels, menus, buttons, and IL2CPP metadata strings." },
            new() { Id = "strings_regex", ShortName = "Regex Rules", DisplayName = "Regex Rules (translation_regexs.json)", Category = "Strings", RelativePath = "Strings/core/translation_regexs.json", Kind = TableKind.RegexDict, Description = "Dynamic pattern-matching rules with 1-based capture groups ({1}, $1)." },
            new() { Id = "strings_odyssey", ShortName = "Odyssey Evolutions", DisplayName = "Odyssey Evolutions (odyssey_evolution.json)", Category = "Strings", RelativePath = "Strings/modes/odyssey_evolution.json", Kind = TableKind.FlatDict, Description = "Odyssey Evolved / Super Stack Up mode descriptions and modifiers." },
            new() { Id = "strings_parallel_universe", ShortName = "Parallel Universe", DisplayName = "Parallel Universe (parallel_universe_monos.json)", Category = "Strings", RelativePath = "Strings/modes/parallel_universe_monos.json", Kind = TableKind.FlatDict, Description = "Parallel Universe mode dialogue, plant names, and ability descriptions." },
            new() { Id = "strings_runtime_text", ShortName = "Runtime Text Rules", DisplayName = "Runtime Text Rules (runtime_text.json)", Category = "Strings", RelativePath = "Strings/config/runtime_text.json", Kind = TableKind.RuntimeText, Description = "Structured rules embedded into data.unity3d (exact, replace, regex with 1-based groups, exclude_objects)." },
            new() { Id = "strings_inspector_names", ShortName = "Inspector Names", DisplayName = "Inspector Names (inspector_names.json)", Category = "Strings", RelativePath = "Strings/config/inspector_names.json", Kind = TableKind.FlatDict, Description = "IL2CPP v31 [InspectorName] attribute labels (e.g. PlantCategory seed-picker buttons)." },
            new() { Id = "strings_shooting_groups", ShortName = "Shooting Almanac Groups", DisplayName = "Shooting Almanac Groups (shooting_almanac_groups.json)", Category = "Strings", RelativePath = "Strings/config/shooting_almanac_groups.json", Kind = TableKind.FlatDict, Description = "Localized display names for shooting almanac groups." },
            new() { Id = "strings_abyss", ShortName = "Abyss Buffs", DisplayName = "Abyss Buffs (abyss_buffs.json)", Category = "Strings", RelativePath = "Strings/modes/abyss_buffs.json", Kind = TableKind.FlatDict, Description = "Realm / Abyss modifier names and buff descriptions." },
            new() { Id = "strings_travel", ShortName = "Travel Buffs", DisplayName = "Travel Buffs (travel_buffs.json)", Category = "Strings", RelativePath = "Strings/modes/travel_buffs.json", Kind = TableKind.TravelBuffs, DumpRelativePath = "travel_buffs.json", Description = "Investment Odyssey travel buff titles and full descriptions." },
            new() { Id = "strings_tips_fs", ShortName = "Tips — Fusion", DisplayName = "Tips - Fusion (tips_fs.json)", Category = "Strings", RelativePath = "Strings/modes/tips_fs.json", Kind = TableKind.FlatDict, DumpRelativePath = "tips_fs.json", Description = "Fusion Showcase & Recipe level loading/banner tips." },
            new() { Id = "strings_tips_iz", ShortName = "Tips — I, Zombie", DisplayName = "Tips - I, Zombie (tips_iz.json)", Category = "Strings", RelativePath = "Strings/modes/tips_iz.json", Kind = TableKind.FlatDict, DumpRelativePath = "tips_iz.json", Description = "I, Zombie puzzle level titles, tutorials, and chapter tips." },
            new() { Id = "strings_inlevel", ShortName = "In-Level Overrides", DisplayName = "In-Level Overrides (in_level_overrides.json)", Category = "Strings", RelativePath = "Strings/config/in_level_overrides.json", Kind = TableKind.FlatDict, Description = "Single-line in-level level titles overriding multi-line menu card titles." },
            new() { Id = "strings_android", ShortName = "Android Metadata", DisplayName = "Android Metadata (android_metadata_strings.json)", Category = "Strings", RelativePath = "Strings/android/android_metadata_strings.json", Kind = TableKind.FlatDict, Description = "Android-specific fallback and verified IL2CPP metadata strings." },
            new() { Id = "strings_changelog", ShortName = "Changelog", DisplayName = "Changelog (changelog.txt)", Category = "Strings", RelativePath = "Strings/core/changelog.txt", Kind = TableKind.PlainText, DumpRelativePath = "changelog.txt", Description = "In-game version update changelog displayed on the main menu." },
            new() { Id = "almanac_plants", ShortName = "Plants Almanac & Names", DisplayName = "Plants Almanac & Names (LawnStrings + PlantType)", Category = "Almanac", RelativePath = "Almanac/LawnStringsTranslate.json", Kind = TableKind.AlmanacPlants, DumpRelativePath = "LawnStrings.json", Description = "Combined plant names (synced with PlantType), combat info, and flavor bios." },
            new() { Id = "almanac_zombies", ShortName = "Zombies Almanac & Names", DisplayName = "Zombies Almanac & Names (ZombieStrings + ZombieType)", Category = "Almanac", RelativePath = "Almanac/ZombieStringsTranslate.json", Kind = TableKind.AlmanacZombies, DumpRelativePath = "ZombieStrings.json", Description = "Combined zombie names (synced with ZombieType), stats, and flavor bios." },
            new() { Id = "almanac_details", ShortName = "Detail Strings", DisplayName = "Detail Strings (DetailStringsTranslate.json)", Category = "Almanac", RelativePath = "Almanac/DetailStringsTranslate.json", Kind = TableKind.DetailStrings, DumpRelativePath = "DetailStrings.json", Description = "Almanac mechanics explanations and keyword tooltip entries." },
        };

        var enumsDir = Path.Combine(LocalizationRoot, localeCode, "Enums");
        if (!Directory.Exists(enumsDir))
        {
            enumsDir = Path.Combine(LocalizationRoot, "en", "Enums");
        }
        if (Directory.Exists(enumsDir))
        {
            foreach (var enumFile in Directory.GetFiles(enumsDir, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileName(enumFile);
                var cleanName = Path.GetFileNameWithoutExtension(name);
                tables.Add(new TableDescriptor
                {
                    Id = $"enum_{cleanName}",
                    ShortName = cleanName,
                    DisplayName = $"Enum: {name}",
                    Category = "Enums",
                    RelativePath = $"Enums/{name}",
                    Description = $"IL2CPP enum identifiers for {cleanName} (used in custom levels and game reflection).",
                    Kind = TableKind.FlatDict
                });
            }
        }

        return tables;
    }

    public HashSet<string> LoadProtectedKeys(string localeCode)
    {
        var candidates = new[]
        {
            Path.Combine(LocalizationRoot, localeCode, "Strings", "config", "shooting_group_names.json"),
            Path.Combine(LocalizationRoot, localeCode, "Strings", "shooting_group_names.json"),
            Path.Combine(LocalizationRoot, "en", "Strings", "config", "shooting_group_names.json"),
            Path.Combine(LocalizationRoot, "en", "Strings", "shooting_group_names.json"),
        };
        var path = candidates.FirstOrDefault(File.Exists);
        if (path == null)
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }

        var list = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(path, Encoding.UTF8));
        return list != null ? new HashSet<string>(list, StringComparer.Ordinal) : new HashSet<string>(StringComparer.Ordinal);
    }

    public List<TranslationEntry> LoadTable(string localeCode, TableDescriptor table, HashSet<string>? preloadedProtectedKeys = null)
    {
        var protectedKeys = preloadedProtectedKeys ?? LoadProtectedKeys(localeCode);
        var enPath = Path.Combine(LocalizationRoot, "en", table.RelativePath.Replace('/', Path.DirectorySeparatorChar));
        var targetPath = ResolveLocaleTablePath(localeCode, table);
        var dumpPath = table.DumpRelativePath != null
            ? Path.Combine(DumpsDir, table.DumpRelativePath.Replace('/', Path.DirectorySeparatorChar))
            : null;

        var enTypePath = table.Kind switch
        {
            TableKind.AlmanacPlants => Path.Combine(LocalizationRoot, "en", "Almanac", "PlantType.json"),
            TableKind.AlmanacZombies => Path.Combine(LocalizationRoot, "en", "Almanac", "ZombieType.json"),
            _ => null
        };
        var tgtTypePath = table.Kind switch
        {
            TableKind.AlmanacPlants => Path.Combine(LocalizationRoot, localeCode, "Almanac", "PlantType.json"),
            TableKind.AlmanacZombies => Path.Combine(LocalizationRoot, localeCode, "Almanac", "ZombieType.json"),
            _ => null
        };

        string? izMapPath = null;
        if (table.Id == "strings_tips_iz")
        {
            izMapPath = new[]
            {
                Path.Combine(LocalizationRoot, localeCode, "Strings", "config", "custom_iz_level_map.json"),
                Path.Combine(LocalizationRoot, localeCode, "Strings", "custom_iz_level_map.json"),
                Path.Combine(LocalizationRoot, "en", "Strings", "config", "custom_iz_level_map.json"),
                Path.Combine(LocalizationRoot, "en", "Strings", "custom_iz_level_map.json"),
            }.FirstOrDefault(File.Exists);
        }

        return table.Kind switch
        {
            TableKind.FlatDict or TableKind.RegexDict => LoadFlatDictEntries(dumpPath, izMapPath, enPath, targetPath, protectedKeys, table.Kind, localeCode),
            TableKind.AlmanacPlants => LoadAlmanacEntries(dumpPath, enPath, targetPath, enTypePath, tgtTypePath, "plants", "seedType", localeCode),
            TableKind.AlmanacZombies => LoadAlmanacEntries(dumpPath, enPath, targetPath, enTypePath, tgtTypePath, "zombies", "theZombieType", localeCode),
            TableKind.TravelBuffs => LoadTravelBuffEntries(dumpPath, enPath, targetPath, localeCode),
            TableKind.DetailStrings => LoadDetailStringsEntries(dumpPath, enPath, targetPath, protectedKeys, localeCode),
            TableKind.RuntimeText => LoadRuntimeTextEntries(enPath, targetPath, localeCode),
            TableKind.PlainText => LoadPlainTextEntry(dumpPath, enPath, targetPath),
            _ => new List<TranslationEntry>()
        };
    }

    public void SaveTable(string localeCode, TableDescriptor table, IReadOnlyList<TranslationEntry> entries)
    {
        var enPath = Path.Combine(LocalizationRoot, "en", table.RelativePath.Replace('/', Path.DirectorySeparatorChar));
        var targetPath = ResolveLocaleTablePath(localeCode, table);
        var enTypePath = table.Kind switch
        {
            TableKind.AlmanacPlants => Path.Combine(LocalizationRoot, "en", "Almanac", "PlantType.json"),
            TableKind.AlmanacZombies => Path.Combine(LocalizationRoot, "en", "Almanac", "ZombieType.json"),
            _ => null
        };
        var tgtTypePath = table.Kind switch
        {
            TableKind.AlmanacPlants => Path.Combine(LocalizationRoot, localeCode, "Almanac", "PlantType.json"),
            TableKind.AlmanacZombies => Path.Combine(LocalizationRoot, localeCode, "Almanac", "ZombieType.json"),
            _ => null
        };
        switch (table.Kind)
        {
            case TableKind.FlatDict:
            case TableKind.RegexDict:
            case TableKind.DetailStrings:
                SaveFlatDictEntries(targetPath, entries);
                break;
            case TableKind.AlmanacPlants:
                SaveAlmanacEntries(enPath, targetPath, enTypePath, tgtTypePath, entries, "plants", "seedType");
                break;
            case TableKind.AlmanacZombies:
                SaveAlmanacEntries(enPath, targetPath, enTypePath, tgtTypePath, entries, "zombies", "theZombieType");
                break;
            case TableKind.TravelBuffs:
                SaveTravelBuffEntries(enPath, targetPath, entries);
                break;
            case TableKind.RuntimeText:
                SaveRuntimeTextEntries(enPath, targetPath, localeCode, entries);
                break;
            case TableKind.PlainText:
                if (entries.Count > 0)
                {
                    WriteTextAtomic(targetPath, entries[0].TargetText);
                }
                break;
        }

        foreach (var entry in entries)
        {
            entry.MarkSaved();
        }
    }

    public List<TextureItem> ListTextureItems(string localeCode)
    {
        var enTexDir = Path.Combine(LocalizationRoot, "en", "Textures");
        var locTexDir = Path.Combine(LocalizationRoot, localeCode, "Textures");

        var allRel = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var locRel = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (Directory.Exists(enTexDir))
        {
            foreach (var f in EnumerateImages(enTexDir))
            {
                allRel.Add(Path.GetRelativePath(enTexDir, f).Replace('\\', '/'));
            }
        }
        if (Directory.Exists(locTexDir))
        {
            foreach (var f in EnumerateImages(locTexDir))
            {
                var rel = Path.GetRelativePath(locTexDir, f).Replace('\\', '/');
                allRel.Add(rel);
                locRel.Add(rel);
            }
        }

        bool isEn = localeCode.Equals("en", StringComparison.OrdinalIgnoreCase);
        return allRel.Select(rel =>
        {
            var relOs = rel.Replace('/', Path.DirectorySeparatorChar);
            var enFile = Path.Combine(enTexDir, relOs);
            var locFile = Path.Combine(locTexDir, relOs);
            bool customized = locRel.Contains(rel);
            bool sizeMismatch = false;
            if (!isEn && customized && File.Exists(enFile) && File.Exists(locFile))
            {
                var enSize = TryReadImageDimensions(enFile);
                var locSize = TryReadImageDimensions(locFile);
                if (enSize.HasValue && locSize.HasValue && enSize.Value != locSize.Value)
                {
                    sizeMismatch = true;
                }
            }

            return new TextureItem
            {
                RelativePath = rel,
                IsEnglishLocale = isEn,
                IsCustomized = customized,
                HasSizeMismatch = sizeMismatch,
                ThumbnailPath = customized && File.Exists(locFile) ? locFile : (File.Exists(enFile) ? enFile : null)
            };
        }).ToList();
    }

    private static (int Width, int Height)? TryReadImageDimensions(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var decoder = System.Windows.Media.Imaging.BitmapDecoder.Create(
                fs,
                System.Windows.Media.Imaging.BitmapCreateOptions.DelayCreation,
                System.Windows.Media.Imaging.BitmapCacheOption.None);
            if (decoder.Frames.Count > 0)
            {
                var frame = decoder.Frames[0];
                return (frame.PixelWidth, frame.PixelHeight);
            }
        }
        catch
        {
            // Ignore unreadable headers
        }
        return null;
    }

    private static IEnumerable<string> EnumerateImages(string dir) =>
        Directory.GetFiles(dir, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                     || f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase));

    private static List<TranslationEntry> LoadFlatDictEntries(
        string? dumpPath,
        string? izAliasMapPath,
        string enPath,
        string targetPath,
        HashSet<string> protectedKeys,
        TableKind kind,
        string localeCode)
    {
        var dumpDict = dumpPath != null && File.Exists(dumpPath) ? ReadFlatDict(dumpPath) : null;
        Dictionary<string, string>? reverseAlias = null;
        if (izAliasMapPath != null && File.Exists(izAliasMapPath))
        {
            reverseAlias = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var pair in ReadFlatDict(izAliasMapPath))
            {
                if (!string.IsNullOrEmpty(pair.Value) && !reverseAlias.ContainsKey(pair.Value))
                {
                    reverseAlias[pair.Value] = pair.Key;
                }
            }
        }

        var enDict = ReadFlatDict(enPath);
        var targetDict = File.Exists(targetPath) ? ReadFlatDict(targetPath) : new Dictionary<string, string>();
        var keys = targetDict.Count > 0 ? targetDict.Keys.Union(enDict.Keys) : enDict.Keys;

        var list = new List<TranslationEntry>(Math.Max(enDict.Count, targetDict.Count));
        int rowNum = 0;
        foreach (var key in keys)
        {
            enDict.TryGetValue(key, out var enVal);
            targetDict.TryGetValue(key, out var tgtVal);

            string sourceVal = key;
            bool keyIsChineseSource = true;
            if (dumpDict != null)
            {
                keyIsChineseSource = false;
                if (dumpDict.TryGetValue(key, out var dumpVal))
                {
                    sourceVal = dumpVal;
                }
                else if (reverseAlias != null
                         && reverseAlias.TryGetValue(key, out var origKey)
                         && dumpDict.TryGetValue(origKey, out var mappedDumpVal))
                {
                    sourceVal = mappedDumpVal;
                }
            }

            // Skip bare numeric entries (e.g. "950") that do not require translation
            if (IsPureNumericText(key) && IsPureNumericText(sourceVal))
            {
                continue;
            }

            rowNum++;

            var entry = new TranslationEntry
            {
                Key = key,
                DisplayKey = keyIsChineseSource ? $"#{rowNum}" : key,
                SourceChinese = sourceVal,
                EnglishReference = enVal ?? string.Empty,
                IsProtected = protectedKeys.Contains(key)
            };
            entry.SetTargetSilently(tgtVal ?? string.Empty);
            entry.Warning = TranslationLinter.Validate(entry, kind, localeCode);
            list.Add(entry);
        }
        return list;
    }

    private static void SaveFlatDictEntries(string targetPath, IReadOnlyList<TranslationEntry> entries)
    {
        var changed = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (entry.IsModified)
            {
                changed[entry.Key] = entry.TargetText;
            }
        }

        if (File.Exists(targetPath))
        {
            // Never rewrite untouched files when nothing was modified
            if (changed.Count == 0) return;

            var rawDisk = File.ReadAllText(targetPath, Encoding.UTF8);
            var (ok, didChange, patched) = MinimalJsonPatcher.PatchFlatObject(rawDisk, changed);
            if (ok)
            {
                if (didChange)
                {
                    WriteTextAtomic(targetPath, patched);
                }
                return;
            }
        }

        // Fallback for new/non-flat files: write with lowercase control escapes & ensure_ascii=False
        var dict = new Dictionary<string, string>(entries.Count, StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            dict[entry.Key] = entry.TargetText;
        }
        WriteTextAtomic(targetPath, SerializeFlatDictMinimal(dict));
    }

    public bool SaveFlatDictPatch(string localeCode, TableDescriptor table, IReadOnlyDictionary<string, string> changedKeyValues)
    {
        if (changedKeyValues.Count == 0) return false;
        var targetPath = ResolveLocaleTablePath(localeCode, table);
        if (File.Exists(targetPath))
        {
            var rawDisk = File.ReadAllText(targetPath, Encoding.UTF8);
            var (ok, didChange, patched) = MinimalJsonPatcher.PatchFlatObject(rawDisk, changedKeyValues);
            if (ok)
            {
                if (didChange)
                {
                    WriteTextAtomic(targetPath, patched);
                }
                return didChange;
            }
        }

        var dict = File.Exists(targetPath) ? ReadFlatDictSafe(targetPath) : new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (k, v) in changedKeyValues)
        {
            dict[k] = v;
        }
        WriteTextAtomic(targetPath, SerializeFlatDictMinimal(dict));
        return true;
    }

    private static string SerializeFlatDictMinimal(IReadOnlyDictionary<string, string> dict)
    {
        var sb = new StringBuilder();
        sb.Append("{\n");
        int i = 0;
        foreach (var (k, v) in dict)
        {
            if (i > 0) sb.Append(",\n");
            sb.Append("  ")
              .Append(MinimalJsonPatcher.EncodeJsonString(k))
              .Append(": ")
              .Append(MinimalJsonPatcher.EncodeJsonString(v));
            i++;
        }
        if (i > 0) sb.Append('\n');
        sb.Append("}\n");
        return sb.ToString();
    }

    public string GetTableFilePath(string localeCode, TableDescriptor table) =>
        ResolveLocaleTablePath(localeCode, table);

    public Dictionary<string, string> ReadFlatDictSafe(string path)
    {
        try
        {
            return File.Exists(path) ? ReadFlatDict(path) : new Dictionary<string, string>(StringComparer.Ordinal);
        }
        catch
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }

    public static FileStateSnapshot? ComputeFileState(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        try
        {
            var full = Path.GetFullPath(path);
            var mtime = File.GetLastWriteTimeUtc(full);
            using var fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var hash = Convert.ToHexString(SHA256.HashData(fs));
            return new FileStateSnapshot(full, mtime, hash);
        }
        catch
        {
            return null;
        }
    }

    private static bool IsPureNumericText(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var span = value.AsSpan().Trim();
        bool hasDigit = false;
        foreach (char c in span)
        {
            if (char.IsDigit(c))
            {
                hasDigit = true;
            }
            else if (c is not ('.' or ',' or '+' or '-' or '%' or ' '))
            {
                return false;
            }
        }
        return hasDigit;
    }

    private static List<TranslationEntry> LoadAlmanacEntries(
        string? dumpPath,
        string enPath,
        string targetPath,
        string? enTypePath,
        string? tgtTypePath,
        string arrayKey,
        string idKey,
        string localeCode)
    {
        var dumpMap = ReadAlmanacMap(dumpPath, arrayKey, idKey);
        var enMap = ReadAlmanacMap(enPath, arrayKey, idKey);
        var tgtMap = File.Exists(targetPath) ? ReadAlmanacMap(targetPath, arrayKey, idKey) : new Dictionary<string, JsonObject>();
        var enTypes = enTypePath != null ? ReadFlatDict(enTypePath) : new Dictionary<string, string>();
        var tgtTypes = tgtTypePath != null && File.Exists(tgtTypePath) ? ReadFlatDict(tgtTypePath) : new Dictionary<string, string>();

        var seenTypeIds = new HashSet<string>(StringComparer.Ordinal);
        var list = new List<TranslationEntry>(enMap.Count + 16);
        foreach (var id in enMap.Keys)
        {
            dumpMap.TryGetValue(id, out var srcObj);
            enMap.TryGetValue(id, out var enObj);
            tgtMap.TryGetValue(id, out var tgtObj);

            var srcName = srcObj?["name"]?.GetValue<string>() ?? string.Empty;
            var srcInfo = srcObj?["info"]?.GetValue<string>() ?? string.Empty;
            var srcIntro = srcObj?["introduce"]?.GetValue<string>() ?? string.Empty;

            var enName = enObj?["name"]?.GetValue<string>() ?? string.Empty;
            var enInfo = enObj?["info"]?.GetValue<string>() ?? string.Empty;
            var enIntro = enObj?["introduce"]?.GetValue<string>() ?? string.Empty;

            var tgtName = tgtObj?["name"]?.GetValue<string>() ?? string.Empty;
            var tgtInfo = tgtObj?["info"]?.GetValue<string>() ?? string.Empty;
            var tgtIntro = tgtObj?["introduce"]?.GetValue<string>() ?? string.Empty;

            bool hasTypeEntry = enTypes.TryGetValue(id, out var enTypeVal) || tgtTypes.ContainsKey(id);
            string? tgtTypeVal = null;
            if (hasTypeEntry)
            {
                seenTypeIds.Add(id);
                tgtTypes.TryGetValue(id, out tgtTypeVal);
            }

            // Combine name + type when identical; only keep a separate .type entry if they differ
            bool typeMatchesName = !hasTypeEntry
                || (string.Equals(enTypeVal ?? string.Empty, enName, StringComparison.Ordinal)
                    && string.Equals(tgtTypeVal ?? string.Empty, tgtName, StringComparison.Ordinal));

            if (hasTypeEntry && !typeMatchesName)
            {
                var srcTypeVal = !string.IsNullOrEmpty(srcName) ? srcName : (enTypeVal ?? id);
                var typeEntry = new TranslationEntry
                {
                    Key = $"{id}.type",
                    SourceChinese = srcTypeVal,
                    EnglishReference = enTypeVal ?? string.Empty
                };
                typeEntry.SetTargetSilently(tgtTypeVal ?? string.Empty);
                typeEntry.Warning = TranslationLinter.Validate(typeEntry, TableKind.FlatDict, localeCode);
                list.Add(typeEntry);
            }

            if (string.IsNullOrEmpty(srcName) && string.IsNullOrEmpty(srcInfo) && string.IsNullOrEmpty(srcIntro)
                && string.IsNullOrEmpty(enName) && string.IsNullOrEmpty(enInfo) && string.IsNullOrEmpty(enIntro)
                && string.IsNullOrEmpty(tgtName) && string.IsNullOrEmpty(tgtInfo) && string.IsNullOrEmpty(tgtIntro))
            {
                continue;
            }

            var combinedEntry = new TranslationEntry
            {
                Key = id,
                IsCombinedAlmanac = true,
                HasSeparateType = hasTypeEntry && !typeMatchesName,
                AlmanacSourceName = srcName,
                AlmanacSourceInfo = srcInfo,
                AlmanacSourceIntroduce = srcIntro,
                AlmanacEnglishName = enName,
                AlmanacEnglishInfo = enInfo,
                AlmanacEnglishIntroduce = enIntro,
                SourceChinese = TranslationEntry.FormatCombinedAlmanac(srcName, srcInfo, srcIntro),
                EnglishReference = TranslationEntry.FormatCombinedAlmanac(enName, enInfo, enIntro)
            };
            combinedEntry.SetCombinedAlmanacSilently(tgtName, tgtInfo, tgtIntro);
            combinedEntry.Warning = TranslationLinter.Validate(combinedEntry, TableKind.AlmanacPlants, localeCode);
            list.Add(combinedEntry);
        }

        foreach (var id in enTypes.Keys.Concat(tgtTypes.Keys).Distinct(StringComparer.Ordinal))
        {
            if (!seenTypeIds.Add(id)) continue;
            enTypes.TryGetValue(id, out var enTypeVal);
            tgtTypes.TryGetValue(id, out var tgtTypeVal);
            var typeEntry = new TranslationEntry
            {
                Key = $"{id}.type",
                SourceChinese = enTypeVal ?? id,
                EnglishReference = enTypeVal ?? string.Empty
            };
            typeEntry.SetTargetSilently(tgtTypeVal ?? string.Empty);
            typeEntry.Warning = TranslationLinter.Validate(typeEntry, TableKind.FlatDict, localeCode);
            list.Add(typeEntry);
        }

        return list;
    }

    private static void SaveAlmanacEntries(
        string enPath,
        string targetPath,
        string? enTypePath,
        string? tgtTypePath,
        IReadOnlyList<TranslationEntry> entries,
        string arrayKey,
        string idKey)
    {
        var templatePath = File.Exists(targetPath) ? targetPath : enPath;
        if (File.Exists(templatePath))
        {
            var root = JsonNode.Parse(File.ReadAllText(templatePath, Encoding.UTF8))?.AsObject();
            var arr = root?[arrayKey]?.AsArray();
            if (root != null && arr != null)
            {
                var lookup = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
                foreach (var item in arr)
                {
                    if (item is JsonObject obj && obj[idKey] != null)
                    {
                        lookup[obj[idKey]!.ToString()] = obj;
                    }
                }

                foreach (var entry in entries)
                {
                    if (entry.IsCombinedAlmanac)
                    {
                        if (lookup.TryGetValue(entry.Key, out var obj))
                        {
                            obj["name"] = entry.AlmanacName;
                            obj["info"] = entry.AlmanacInfo;
                            obj["introduce"] = entry.AlmanacIntroduce;
                        }
                        continue;
                    }

                    var dot = entry.Key.LastIndexOf('.');
                    if (dot <= 0) continue;
                    var id = entry.Key[..dot];
                    var field = entry.Key[(dot + 1)..];
                    if (field == "type") continue;
                    if (lookup.TryGetValue(id, out var legacyObj))
                    {
                        legacyObj[field] = entry.TargetText;
                    }
                }

                WriteTextAtomic(targetPath, root.ToJsonString(JsonWriteOptions));
            }
        }

        if (tgtTypePath != null)
        {
            var typeDict = File.Exists(tgtTypePath)
                ? ReadFlatDict(tgtTypePath)
                : (enTypePath != null ? ReadFlatDict(enTypePath) : new Dictionary<string, string>());
            bool anyTypeWritten = false;
            foreach (var entry in entries)
            {
                if (entry.IsCombinedAlmanac && !entry.HasSeparateType)
                {
                    if (typeDict.ContainsKey(entry.Key) || !string.IsNullOrEmpty(entry.AlmanacName))
                    {
                        typeDict[entry.Key] = entry.AlmanacName;
                        anyTypeWritten = true;
                    }
                    continue;
                }

                if (!entry.Key.EndsWith(".type", StringComparison.Ordinal)) continue;
                var id = entry.Key[..^5];
                typeDict[id] = entry.TargetText;
                anyTypeWritten = true;
            }
            if (anyTypeWritten)
            {
                WriteTextAtomic(tgtTypePath, JsonSerializer.Serialize(typeDict, JsonWriteOptions));
            }
        }
    }

    private static List<TranslationEntry> LoadDetailStringsEntries(
        string? dumpPath,
        string enPath,
        string targetPath,
        HashSet<string> protectedKeys,
        string localeCode)
    {
        var dumpMap = new Dictionary<string, (string Type, string Text)>(StringComparer.Ordinal);
        var dumpOrder = new List<string>();
        if (dumpPath != null && File.Exists(dumpPath))
        {
            var root = JsonNode.Parse(File.ReadAllText(dumpPath, Encoding.UTF8))?.AsObject();
            if (root?["details"] is JsonArray details)
            {
                foreach (var node in details)
                {
                    if (node is not JsonObject obj) continue;
                    var title = obj["title"]?.GetValue<string>();
                    if (string.IsNullOrEmpty(title)) continue;
                    var type = obj["type"]?.GetValue<string>() ?? string.Empty;
                    var text = obj["text"]?.GetValue<string>() ?? string.Empty;
                    if (!dumpMap.ContainsKey(title))
                    {
                        dumpOrder.Add(title);
                    }
                    dumpMap[title] = (type, text);
                }
            }
        }

        var enDict = ReadFlatDict(enPath);
        var targetDict = File.Exists(targetPath) ? ReadFlatDict(targetPath) : new Dictionary<string, string>(StringComparer.Ordinal);

        // Preserve dump order, then append any extra keys present only in target or English files.
        var orderedKeys = new List<string>(Math.Max(dumpOrder.Count, Math.Max(enDict.Count, targetDict.Count)));
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var k in dumpOrder)
        {
            if (seen.Add(k)) orderedKeys.Add(k);
        }
        foreach (var k in targetDict.Keys)
        {
            if (seen.Add(k)) orderedKeys.Add(k);
        }
        foreach (var k in enDict.Keys)
        {
            if (seen.Add(k)) orderedKeys.Add(k);
        }

        var list = new List<TranslationEntry>(orderedKeys.Count);
        foreach (var key in orderedKeys)
        {
            enDict.TryGetValue(key, out var enVal);
            targetDict.TryGetValue(key, out var tgtVal);

            bool hasDump = dumpMap.TryGetValue(key, out var dumpItem);
            string sourceVal = hasDump && !string.IsNullOrEmpty(dumpItem.Text) ? dumpItem.Text : key;
            string displayKey = hasDump && !string.IsNullOrEmpty(dumpItem.Type)
                ? $"{key} [{dumpItem.Type}]"
                : key;

            var entry = new TranslationEntry
            {
                Key = key,
                DisplayKey = displayKey,
                SourceChinese = sourceVal,
                EnglishReference = enVal ?? string.Empty,
                IsProtected = protectedKeys.Contains(key)
            };
            entry.SetTargetSilently(tgtVal ?? string.Empty);
            entry.Warning = TranslationLinter.Validate(entry, TableKind.FlatDict, localeCode);
            list.Add(entry);
        }
        return list;
    }

    private static List<TranslationEntry> LoadRuntimeTextEntries(string enPath, string targetPath, string localeCode)
    {
        var enRoot = File.Exists(enPath) ? JsonNode.Parse(File.ReadAllText(enPath, Encoding.UTF8))?.AsObject() : null;
        var tgtRoot = File.Exists(targetPath) ? JsonNode.Parse(File.ReadAllText(targetPath, Encoding.UTF8))?.AsObject() : null;

        var list = new List<TranslationEntry>();
        if (enRoot == null && tgtRoot == null) return list;

        // 1. exact / replace flat dictionaries
        foreach (var section in new[] { "exact", "replace" })
        {
            var enObj = enRoot?[section] as JsonObject;
            var tgtObj = tgtRoot?[section] as JsonObject;
            var seen = new HashSet<string>(StringComparer.Ordinal);

            var keys = new List<string>();
            if (tgtObj != null) foreach (var kv in tgtObj) if (seen.Add(kv.Key)) keys.Add(kv.Key);
            if (enObj != null) foreach (var kv in enObj) if (seen.Add(kv.Key)) keys.Add(kv.Key);

            foreach (var k in keys)
            {
                var enVal = enObj?[k]?.GetValue<string>() ?? string.Empty;
                var tgtVal = tgtObj?[k]?.GetValue<string>() ?? string.Empty;
                var entry = new TranslationEntry
                {
                    Key = $"{section}.{k}",
                    DisplayKey = $"[{section}] {k}",
                    SourceChinese = k,
                    EnglishReference = enVal
                };
                entry.SetTargetSilently(tgtVal);
                entry.Warning = TranslationLinter.Validate(entry, TableKind.FlatDict, localeCode);
                list.Add(entry);
            }
        }

        // 2. regex array: [{ "pattern": "...", "replacement": "..." }]
        var enRegex = ReadRuntimeRegexMap(enRoot?["regex"] as JsonArray);
        var tgtRegex = ReadRuntimeRegexMap(tgtRoot?["regex"] as JsonArray);
        var seenPatterns = new HashSet<string>(StringComparer.Ordinal);
        var patterns = new List<string>();
        foreach (var p in tgtRegex.Keys) if (seenPatterns.Add(p)) patterns.Add(p);
        foreach (var p in enRegex.Keys) if (seenPatterns.Add(p)) patterns.Add(p);

        foreach (var pattern in patterns)
        {
            enRegex.TryGetValue(pattern, out var enRep);
            tgtRegex.TryGetValue(pattern, out var tgtRep);
            var entry = new TranslationEntry
            {
                Key = $"regex.{pattern}",
                DisplayKey = $"[regex] {pattern}",
                SourceChinese = pattern,
                EnglishReference = enRep ?? string.Empty
            };
            entry.SetTargetSilently(tgtRep ?? string.Empty);
            entry.Warning = ValidateRuntimeRegexEntry(pattern, entry.TargetText, localeCode);
            list.Add(entry);
        }

        // 3. exclude_objects string array
        var enExcludes = ReadStringArray(enRoot?["exclude_objects"] as JsonArray);
        var tgtExcludes = ReadStringArray(tgtRoot?["exclude_objects"] as JsonArray);
        var activeExcludes = tgtRoot?["exclude_objects"] is JsonArray ? tgtExcludes : enExcludes;
        for (int i = 0; i < activeExcludes.Count; i++)
        {
            var val = activeExcludes[i];
            var entry = new TranslationEntry
            {
                Key = $"exclude_objects.{i}",
                DisplayKey = $"[exclude] #{i + 1}",
                SourceChinese = i < enExcludes.Count ? enExcludes[i] : val,
                EnglishReference = i < enExcludes.Count ? enExcludes[i] : val
            };
            entry.SetTargetSilently(val);
            list.Add(entry);
        }

        return list;
    }

    public static string ValidateRuntimeRegexEntry(string pattern, string replacement, string localeCode)
    {
        var tmp = new TranslationEntry
        {
            Key = pattern,
            SourceChinese = pattern,
            EnglishReference = string.Empty
        };
        tmp.SetTargetSilently(replacement);
        return TranslationLinter.Validate(tmp, TableKind.RegexDict, localeCode);
    }

    private static Dictionary<string, string> ReadRuntimeRegexMap(JsonArray? arr)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (arr == null) return map;
        foreach (var node in arr)
        {
            if (node is not JsonObject obj) continue;
            var pat = obj["pattern"]?.GetValue<string>();
            if (string.IsNullOrEmpty(pat)) continue;
            map[pat] = obj["replacement"]?.GetValue<string>() ?? string.Empty;
        }
        return map;
    }

    private static List<string> ReadStringArray(JsonArray? arr)
    {
        var list = new List<string>();
        if (arr == null) return list;
        foreach (var node in arr)
        {
            var s = node?.GetValue<string>();
            if (s != null) list.Add(s);
        }
        return list;
    }

    private static void SaveRuntimeTextEntries(string enPath, string targetPath, string localeCode, IReadOnlyList<TranslationEntry> entries)
    {
        // Never rewrite untouched file when nothing was modified
        if (File.Exists(targetPath) && entries.All(e => !e.IsModified)) return;

        var templatePath = File.Exists(targetPath) ? targetPath : enPath;
        JsonObject root = File.Exists(templatePath)
            ? (JsonNode.Parse(File.ReadAllText(templatePath, Encoding.UTF8))?.AsObject() ?? new JsonObject())
            : new JsonObject();

        // Preserve schema_version (default 1) and set locale
        if (root["schema_version"] == null) root["schema_version"] = 1;
        root["locale"] = localeCode;

        var exactObj = new JsonObject();
        var replaceObj = new JsonObject();
        var regexArr = new JsonArray();
        var excludeArr = new JsonArray();

        foreach (var entry in entries)
        {
            if (entry.Key.StartsWith("exact.", StringComparison.Ordinal))
            {
                exactObj[entry.Key["exact.".Length..]] = entry.TargetText;
            }
            else if (entry.Key.StartsWith("replace.", StringComparison.Ordinal))
            {
                replaceObj[entry.Key["replace.".Length..]] = entry.TargetText;
            }
            else if (entry.Key.StartsWith("regex.", StringComparison.Ordinal))
            {
                regexArr.Add(new JsonObject
                {
                    ["pattern"] = entry.Key["regex.".Length..],
                    ["replacement"] = entry.TargetText
                });
            }
            else if (entry.Key.StartsWith("exclude_objects.", StringComparison.Ordinal))
            {
                if (!string.IsNullOrWhiteSpace(entry.TargetText))
                {
                    excludeArr.Add(entry.TargetText);
                }
            }
        }

        root["exact"] = exactObj;
        root["replace"] = replaceObj;
        root["regex"] = regexArr;
        root["exclude_objects"] = excludeArr;

        var json = root.ToJsonString(JsonWriteOptions).Replace("\r\n", "\n");
        if (!json.EndsWith('\n')) json += "\n";
        WriteTextAtomic(targetPath, json);
    }

    private static List<TranslationEntry> LoadTravelBuffEntries(string? dumpPath, string enPath, string targetPath, string localeCode)
    {
        var dumpRoot = dumpPath != null && File.Exists(dumpPath) ? JsonNode.Parse(File.ReadAllText(dumpPath, Encoding.UTF8))?.AsObject() : null;
        var enRoot = File.Exists(enPath) ? JsonNode.Parse(File.ReadAllText(enPath, Encoding.UTF8))?.AsObject() : null;
        var tgtRoot = File.Exists(targetPath) ? JsonNode.Parse(File.ReadAllText(targetPath, Encoding.UTF8))?.AsObject() : enRoot;

        var list = new List<TranslationEntry>();
        if (enRoot == null) return list;

        foreach (var cat in enRoot)
        {
            if (cat.Value is not JsonObject enCat) continue;
            var dumpCat = dumpRoot?[cat.Key] as JsonObject;
            var tgtCat = tgtRoot?[cat.Key] as JsonObject;

            foreach (var item in enCat)
            {
                if (item.Value is not JsonObject enItem) continue;
                var dumpItem = dumpCat?[item.Key] as JsonObject;
                var tgtItem = tgtCat?[item.Key] as JsonObject;

                foreach (var field in new[] { "name", "desc" })
                {
                    var srcVal = dumpItem?[field]?.GetValue<string>()
                                 ?? enItem["source"]?[field]?.GetValue<string>()
                                 ?? string.Empty;
                    var enVal = enItem[field]?.GetValue<string>() ?? string.Empty;
                    var tgtVal = tgtItem?[field]?.GetValue<string>() ?? string.Empty;
                    if (string.IsNullOrEmpty(srcVal) && string.IsNullOrEmpty(enVal)) continue;

                    var entry = new TranslationEntry
                    {
                        Key = $"{cat.Key}.{item.Key}.{field}",
                        SourceChinese = srcVal,
                        EnglishReference = enVal
                    };
                    entry.SetTargetSilently(tgtVal);
                    entry.Warning = TranslationLinter.Validate(entry, TableKind.TravelBuffs, localeCode);
                    list.Add(entry);
                }
            }
        }
        return list;
    }

    private static void SaveTravelBuffEntries(string enPath, string targetPath, IReadOnlyList<TranslationEntry> entries)
    {
        var templatePath = File.Exists(targetPath) ? targetPath : enPath;
        if (!File.Exists(templatePath)) return;
        var root = JsonNode.Parse(File.ReadAllText(templatePath, Encoding.UTF8))?.AsObject();
        if (root == null) return;

        foreach (var entry in entries)
        {
            var parts = entry.Key.Split('.', 3);
            if (parts.Length != 3) continue;
            if (root[parts[0]] is JsonObject cat && cat[parts[1]] is JsonObject item)
            {
                item[parts[2]] = entry.TargetText;
            }
        }

        WriteTextAtomic(targetPath, root.ToJsonString(JsonWriteOptions));
    }

    private static List<TranslationEntry> LoadPlainTextEntry(string? dumpPath, string enPath, string targetPath)
    {
        var src = dumpPath != null && File.Exists(dumpPath) ? File.ReadAllText(dumpPath, Encoding.UTF8) : string.Empty;
        var en = File.Exists(enPath) ? File.ReadAllText(enPath, Encoding.UTF8) : string.Empty;
        var tgt = File.Exists(targetPath) ? File.ReadAllText(targetPath, Encoding.UTF8) : string.Empty;

        var entry = new TranslationEntry
        {
            Key = Path.GetFileName(enPath),
            SourceChinese = src,
            EnglishReference = en
        };
        entry.SetTargetSilently(tgt);
        return new List<TranslationEntry> { entry };
    }

    private static Dictionary<string, string> ReadFlatDict(string path)
    {
        if (!File.Exists(path)) return new Dictionary<string, string>();
        return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path, Encoding.UTF8))
               ?? new Dictionary<string, string>();
    }

    private static Dictionary<string, JsonObject> ReadAlmanacMap(string? path, string arrayKey, string idKey)
    {
        var map = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        if (path == null || !File.Exists(path)) return map;
        var root = JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8))?.AsObject();
        var arr = root?[arrayKey]?.AsArray();
        if (arr == null) return map;

        foreach (var item in arr)
        {
            if (item is JsonObject obj && obj[idKey] != null)
            {
                map[obj[idKey]!.ToString()] = obj;
            }
        }
        return map;
    }

    private static bool IsStructuralFile(string fileName) =>
        fileName is "shooting_group_names.json"
            or "android_required_overrides.json"
            or "almanac_type_map.json"
            or "Texture_TOC.json"
            or "Rule.md";

    private static void SeedBlankJsonOrText(string srcFile, string dstFile)
    {
        if (srcFile.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
        {
            WriteTextAtomic(dstFile, string.Empty);
            return;
        }
        if (!srcFile.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(srcFile, dstFile, overwrite: true);
            return;
        }

        var node = JsonNode.Parse(File.ReadAllText(srcFile, Encoding.UTF8));
        if (node is JsonObject obj)
        {
            bool allStrings = obj.All(kv => kv.Value is JsonValue v && v.TryGetValue<string>(out _));
            if (allStrings)
            {
                var blank = new Dictionary<string, string>(obj.Count, StringComparer.Ordinal);
                foreach (var kv in obj)
                {
                    blank[kv.Key] = string.Empty;
                }
                WriteTextAtomic(dstFile, JsonSerializer.Serialize(blank, JsonWriteOptions));
                return;
            }

            var fileName = Path.GetFileName(srcFile);
            if (fileName.Equals("LawnStringsTranslate.json", StringComparison.OrdinalIgnoreCase) && obj["plants"] is JsonArray plants)
            {
                foreach (var item in plants.OfType<JsonObject>())
                {
                    foreach (var f in new[] { "name", "info", "introduce" })
                    {
                        if (item[f] != null) item[f] = string.Empty;
                    }
                }
                WriteTextAtomic(dstFile, obj.ToJsonString(JsonWriteOptions));
                return;
            }

            if (fileName.Equals("ZombieStringsTranslate.json", StringComparison.OrdinalIgnoreCase) && obj["zombies"] is JsonArray zombies)
            {
                foreach (var item in zombies.OfType<JsonObject>())
                {
                    foreach (var f in new[] { "name", "info", "introduce" })
                    {
                        if (item[f] != null) item[f] = string.Empty;
                    }
                }
                WriteTextAtomic(dstFile, obj.ToJsonString(JsonWriteOptions));
                return;
            }

            if (fileName.Equals("travel_buffs.json", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var cat in obj)
                {
                    if (cat.Value is not JsonObject catObj) continue;
                    foreach (var buff in catObj)
                    {
                        if (buff.Value is not JsonObject buffObj) continue;
                        if (buffObj["name"] != null) buffObj["name"] = string.Empty;
                        if (buffObj["desc"] != null) buffObj["desc"] = string.Empty;
                    }
                }
                WriteTextAtomic(dstFile, obj.ToJsonString(JsonWriteOptions));
                return;
            }
        }

        File.Copy(srcFile, dstFile, overwrite: true);
    }

    private static void CopyDirectoryRecursive(string srcDir, string dstDir)
    {
        if (!Directory.Exists(srcDir)) return;
        Directory.CreateDirectory(dstDir);
        foreach (var file in Directory.GetFiles(srcDir))
        {
            File.Copy(file, Path.Combine(dstDir, Path.GetFileName(file)), overwrite: true);
        }
        foreach (var sub in Directory.GetDirectories(srcDir))
        {
            CopyDirectoryRecursive(sub, Path.Combine(dstDir, Path.GetFileName(sub)));
        }
    }

    private string ResolveLocaleTablePath(string localeCode, TableDescriptor table)
    {
        var canonical = Path.Combine(LocalizationRoot, localeCode, table.RelativePath.Replace('/', Path.DirectorySeparatorChar));
        if (File.Exists(canonical))
        {
            return canonical;
        }

        if (table.RelativePath.StartsWith("Strings/", StringComparison.OrdinalIgnoreCase))
        {
            var flatStrings = Path.Combine(LocalizationRoot, localeCode, "Strings", Path.GetFileName(table.RelativePath));
            if (File.Exists(flatStrings))
            {
                return flatStrings;
            }
        }

        return canonical;
    }

    private static void WriteTextAtomic(string path, string content)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, content, Utf8NoBom);
        File.Move(tmp, path, overwrite: true);
    }
}
