using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using PvzFusionLocalizer.Models;

namespace PvzFusionLocalizer.Services;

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

    public LocaleManifest CreateLocale(string code, string name, string nativeName, bool seedFromEnglish)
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

        // Copy starter font & protected/structural files
        CopyDirectoryRecursive(Path.Combine(enDir, "Fonts"), Path.Combine(targetDir, "Fonts"));
        if (seedFromEnglish)
        {
            CopyDirectoryRecursive(Path.Combine(enDir, "Textures"), Path.Combine(targetDir, "Textures"));
        }

        foreach (var sub in new[] { "Strings", "Almanac", "Enums" })
        {
            var srcSub = Path.Combine(enDir, sub);
            var dstSub = Path.Combine(targetDir, sub);
            if (!Directory.Exists(srcSub)) continue;

            foreach (var file in Directory.GetFiles(srcSub))
            {
                var fileName = Path.GetFileName(file);
                var dstFile = Path.Combine(dstSub, fileName);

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

        var manifest = new LocaleManifest
        {
            Code = code,
            Name = string.IsNullOrWhiteSpace(name) ? code : name.Trim(),
            NativeName = string.IsNullOrWhiteSpace(nativeName) ? name.Trim() : nativeName.Trim(),
            Font = "Fonts/English.ttf",
            GameVersion = "4.2"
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
            new() { Id = "strings_main", DisplayName = "Main UI & Metadata (translation_strings.json)", Category = "Strings", RelativePath = "Strings/translation_strings.json", Kind = TableKind.FlatDict },
            new() { Id = "strings_regex", DisplayName = "Regex Rules (translation_regexs.json)", Category = "Strings", RelativePath = "Strings/translation_regexs.json", Kind = TableKind.RegexDict },
            new() { Id = "strings_odyssey", DisplayName = "Odyssey Evolutions (odyssey_evolution.json)", Category = "Strings", RelativePath = "Strings/odyssey_evolution.json", Kind = TableKind.FlatDict },
            new() { Id = "strings_abyss", DisplayName = "Abyss Buffs (abyss_buffs.json)", Category = "Strings", RelativePath = "Strings/abyss_buffs.json", Kind = TableKind.FlatDict },
            new() { Id = "strings_travel", DisplayName = "Travel Buffs (travel_buffs.json)", Category = "Strings", RelativePath = "Strings/travel_buffs.json", Kind = TableKind.TravelBuffs, DumpRelativePath = "travel_buffs.json" },
            new() { Id = "strings_tips_fs", DisplayName = "Tips - Fusion (tips_fs.json)", Category = "Strings", RelativePath = "Strings/tips_fs.json", Kind = TableKind.FlatDict },
            new() { Id = "strings_tips_iz", DisplayName = "Tips - I, Zombie (tips_iz.json)", Category = "Strings", RelativePath = "Strings/tips_iz.json", Kind = TableKind.FlatDict },
            new() { Id = "strings_inlevel", DisplayName = "In-Level Overrides (in_level_overrides.json)", Category = "Strings", RelativePath = "Strings/in_level_overrides.json", Kind = TableKind.FlatDict },
            new() { Id = "strings_android", DisplayName = "Android Metadata (android_metadata_strings.json)", Category = "Strings", RelativePath = "Strings/android_metadata_strings.json", Kind = TableKind.FlatDict },
            new() { Id = "strings_changelog", DisplayName = "Changelog (changelog.txt)", Category = "Strings", RelativePath = "Strings/changelog.txt", Kind = TableKind.PlainText, DumpRelativePath = "changelog.txt" },
            new() { Id = "almanac_plants", DisplayName = "Plants Almanac (LawnStringsTranslate.json)", Category = "Almanac", RelativePath = "Almanac/LawnStringsTranslate.json", Kind = TableKind.AlmanacPlants, DumpRelativePath = "LawnStrings.json" },
            new() { Id = "almanac_zombies", DisplayName = "Zombies Almanac (ZombieStringsTranslate.json)", Category = "Almanac", RelativePath = "Almanac/ZombieStringsTranslate.json", Kind = TableKind.AlmanacZombies, DumpRelativePath = "ZombieStrings.json" },
            new() { Id = "almanac_details", DisplayName = "Detail Strings (DetailStringsTranslate.json)", Category = "Almanac", RelativePath = "Almanac/DetailStringsTranslate.json", Kind = TableKind.FlatDict },
            new() { Id = "almanac_plant_types", DisplayName = "Plant Names (PlantType.json)", Category = "Almanac", RelativePath = "Almanac/PlantType.json", Kind = TableKind.FlatDict },
            new() { Id = "almanac_zombie_types", DisplayName = "Zombie Names (ZombieType.json)", Category = "Almanac", RelativePath = "Almanac/ZombieType.json", Kind = TableKind.FlatDict },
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
                tables.Add(new TableDescriptor
                {
                    Id = $"enum_{Path.GetFileNameWithoutExtension(name)}",
                    DisplayName = $"Enum: {name}",
                    Category = "Enums",
                    RelativePath = $"Enums/{name}",
                    Kind = TableKind.FlatDict
                });
            }
        }

        return tables;
    }

    public HashSet<string> LoadProtectedKeys(string localeCode)
    {
        var path = Path.Combine(LocalizationRoot, localeCode, "Strings", "shooting_group_names.json");
        if (!File.Exists(path))
        {
            path = Path.Combine(LocalizationRoot, "en", "Strings", "shooting_group_names.json");
        }
        if (!File.Exists(path))
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }

        var list = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(path, Encoding.UTF8));
        return list != null ? new HashSet<string>(list, StringComparer.Ordinal) : new HashSet<string>(StringComparer.Ordinal);
    }

    public List<TranslationEntry> LoadTable(string localeCode, TableDescriptor table)
    {
        var protectedKeys = LoadProtectedKeys(localeCode);
        var enPath = Path.Combine(LocalizationRoot, "en", table.RelativePath.Replace('/', Path.DirectorySeparatorChar));
        var targetPath = Path.Combine(LocalizationRoot, localeCode, table.RelativePath.Replace('/', Path.DirectorySeparatorChar));
        var dumpPath = table.DumpRelativePath != null
            ? Path.Combine(DumpsDir, table.DumpRelativePath.Replace('/', Path.DirectorySeparatorChar))
            : null;

        return table.Kind switch
        {
            TableKind.FlatDict or TableKind.RegexDict => LoadFlatDictEntries(enPath, targetPath, protectedKeys, table.Kind),
            TableKind.AlmanacPlants => LoadAlmanacEntries(dumpPath, enPath, targetPath, "plants", "seedType"),
            TableKind.AlmanacZombies => LoadAlmanacEntries(dumpPath, enPath, targetPath, "zombies", "theZombieType"),
            TableKind.TravelBuffs => LoadTravelBuffEntries(dumpPath, enPath, targetPath),
            TableKind.PlainText => LoadPlainTextEntry(dumpPath, enPath, targetPath),
            _ => new List<TranslationEntry>()
        };
    }

    public void SaveTable(string localeCode, TableDescriptor table, IReadOnlyList<TranslationEntry> entries)
    {
        var targetPath = Path.Combine(LocalizationRoot, localeCode, table.RelativePath.Replace('/', Path.DirectorySeparatorChar));
        switch (table.Kind)
        {
            case TableKind.FlatDict:
            case TableKind.RegexDict:
                SaveFlatDictEntries(targetPath, entries);
                break;
            case TableKind.AlmanacPlants:
                SaveAlmanacEntries(targetPath, entries, "plants", "seedType");
                break;
            case TableKind.AlmanacZombies:
                SaveAlmanacEntries(targetPath, entries, "zombies", "theZombieType");
                break;
            case TableKind.TravelBuffs:
                SaveTravelBuffEntries(targetPath, entries);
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
            entry.IsModified = false;
        }
    }

    public List<string> ListTextures(string localeCode)
    {
        var texDir = Path.Combine(LocalizationRoot, localeCode, "Textures");
        if (!Directory.Exists(texDir))
        {
            texDir = Path.Combine(LocalizationRoot, "en", "Textures");
        }
        if (!Directory.Exists(texDir))
        {
            return new List<string>();
        }

        return Directory.GetFiles(texDir, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase))
            .Select(f => Path.GetRelativePath(texDir, f).Replace('\\', '/'))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static List<TranslationEntry> LoadFlatDictEntries(string enPath, string targetPath, HashSet<string> protectedKeys, TableKind kind)
    {
        var enDict = ReadFlatDict(enPath);
        var targetDict = File.Exists(targetPath) ? ReadFlatDict(targetPath) : new Dictionary<string, string>();
        var keys = targetDict.Count > 0 ? targetDict.Keys.Union(enDict.Keys) : enDict.Keys;

        var list = new List<TranslationEntry>();
        foreach (var key in keys)
        {
            enDict.TryGetValue(key, out var enVal);
            targetDict.TryGetValue(key, out var tgtVal);
            var entry = new TranslationEntry
            {
                Key = key,
                SourceChinese = key,
                EnglishReference = enVal ?? string.Empty,
                IsProtected = protectedKeys.Contains(key)
            };
            entry.SetTargetSilently(tgtVal ?? string.Empty);
            entry.Warning = TranslationLinter.Validate(entry, kind);
            list.Add(entry);
        }
        return list;
    }

    private static void SaveFlatDictEntries(string targetPath, IReadOnlyList<TranslationEntry> entries)
    {
        var dict = new Dictionary<string, string>(entries.Count, StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            dict[entry.Key] = entry.TargetText;
        }
        WriteTextAtomic(targetPath, JsonSerializer.Serialize(dict, JsonWriteOptions));
    }

    private static List<TranslationEntry> LoadAlmanacEntries(string? dumpPath, string enPath, string targetPath, string arrayKey, string idKey)
    {
        var dumpMap = ReadAlmanacMap(dumpPath, arrayKey, idKey);
        var enMap = ReadAlmanacMap(enPath, arrayKey, idKey);
        var tgtMap = ReadAlmanacMap(File.Exists(targetPath) ? targetPath : enPath, arrayKey, idKey);

        var list = new List<TranslationEntry>();
        foreach (var id in enMap.Keys)
        {
            dumpMap.TryGetValue(id, out var srcObj);
            enMap.TryGetValue(id, out var enObj);
            tgtMap.TryGetValue(id, out var tgtObj);

            foreach (var field in new[] { "name", "info", "introduce" })
            {
                var srcVal = srcObj?[field]?.GetValue<string>() ?? string.Empty;
                var enVal = enObj?[field]?.GetValue<string>() ?? string.Empty;
                var tgtVal = tgtObj?[field]?.GetValue<string>() ?? string.Empty;
                if (string.IsNullOrEmpty(srcVal) && string.IsNullOrEmpty(enVal) && string.IsNullOrEmpty(tgtVal))
                {
                    continue;
                }

                var entry = new TranslationEntry
                {
                    Key = $"{id}.{field}",
                    SourceChinese = srcVal,
                    EnglishReference = enVal
                };
                entry.SetTargetSilently(tgtVal);
                entry.Warning = TranslationLinter.Validate(entry, TableKind.AlmanacPlants);
                list.Add(entry);
            }
        }
        return list;
    }

    private static void SaveAlmanacEntries(string targetPath, IReadOnlyList<TranslationEntry> entries, string arrayKey, string idKey)
    {
        if (!File.Exists(targetPath)) return;
        var root = JsonNode.Parse(File.ReadAllText(targetPath, Encoding.UTF8))?.AsObject();
        var arr = root?[arrayKey]?.AsArray();
        if (root == null || arr == null) return;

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
            var dot = entry.Key.LastIndexOf('.');
            if (dot <= 0) continue;
            var id = entry.Key[..dot];
            var field = entry.Key[(dot + 1)..];
            if (lookup.TryGetValue(id, out var obj))
            {
                obj[field] = entry.TargetText;
            }
        }

        WriteTextAtomic(targetPath, root.ToJsonString(JsonWriteOptions));
    }

    private static List<TranslationEntry> LoadTravelBuffEntries(string? dumpPath, string enPath, string targetPath)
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
                    entry.Warning = TranslationLinter.Validate(entry, TableKind.TravelBuffs);
                    list.Add(entry);
                }
            }
        }
        return list;
    }

    private static void SaveTravelBuffEntries(string targetPath, IReadOnlyList<TranslationEntry> entries)
    {
        if (!File.Exists(targetPath)) return;
        var root = JsonNode.Parse(File.ReadAllText(targetPath, Encoding.UTF8))?.AsObject();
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
        }
        // Fallback for structured JSONs (LawnStringsTranslate, travel_buffs, etc.)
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
