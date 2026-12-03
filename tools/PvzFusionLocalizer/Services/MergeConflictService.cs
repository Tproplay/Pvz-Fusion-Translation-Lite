using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PvzFusionLocalizer.Services;

public enum ConflictChoice
{
    Unresolved,
    Mine,
    Theirs,
    Custom
}

public sealed class MergeConflictItem : INotifyPropertyChanged
{
    private ConflictChoice _choice = ConflictChoice.Unresolved;
    private string _resolvedText = string.Empty;

    public required string FilePath { get; init; }
    public required string KeyPath { get; init; }
    public required string BaseText { get; init; }
    public required string MineText { get; init; }
    public required string TheirText { get; init; }
    public bool IsWholeFile { get; init; }
    public bool IsBinary { get; init; }

    public ConflictChoice Choice
    {
        get => _choice;
        private set
        {
            if (_choice == value) return;
            _choice = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsResolved));
            OnPropertyChanged(nameof(StatusBadge));
        }
    }

    public string ResolvedText
    {
        get => _resolvedText;
        set
        {
            if (_resolvedText == value) return;
            _resolvedText = value;
            OnPropertyChanged();
            if (!IsBinary)
            {
                if (string.Equals(value, MineText, StringComparison.Ordinal))
                    Choice = ConflictChoice.Mine;
                else if (string.Equals(value, TheirText, StringComparison.Ordinal))
                    Choice = ConflictChoice.Theirs;
                else
                    Choice = ConflictChoice.Custom;
            }
        }
    }

    public bool IsResolved => Choice != ConflictChoice.Unresolved;

    public string StatusBadge => Choice switch
    {
        ConflictChoice.Mine => "Mine",
        ConflictChoice.Theirs => "Upstream",
        ConflictChoice.Custom => "Custom",
        _ => "Pending"
    };

    public void SelectMine()
    {
        _resolvedText = MineText;
        OnPropertyChanged(nameof(ResolvedText));
        Choice = ConflictChoice.Mine;
    }

    public void SelectTheirs()
    {
        _resolvedText = TheirText;
        OnPropertyChanged(nameof(ResolvedText));
        Choice = ConflictChoice.Theirs;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed record ConflictInspectionReport(
    int AutoResolvedFileCount,
    IReadOnlyList<string> AutoResolvedFiles,
    IReadOnlyList<MergeConflictItem> Conflicts);

public sealed class MergeConflictService
{
    private static readonly JsonSerializerOptions JsonWriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public async Task<ConflictInspectionReport> InspectConflictsAsync(
        string repoRoot,
        IReadOnlyList<string> conflictedFiles,
        bool isStashPop)
    {
        var conflicts = new List<MergeConflictItem>();
        var autoResolved = new List<string>();

        foreach (var relPath in conflictedFiles)
        {
            var baseStage = ":1:";
            var mineStage = isStashPop ? ":3:" : ":2:";
            var theirStage = isStashPop ? ":2:" : ":3:";

            if (relPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                var baseJson = await GitShowTextAsync(repoRoot, $"{baseStage}{relPath}");
                var mineJson = await GitShowTextAsync(repoRoot, $"{mineStage}{relPath}");
                var theirJson = await GitShowTextAsync(repoRoot, $"{theirStage}{relPath}");

                if (TryExtractJsonConflicts(relPath, baseJson, mineJson, theirJson, out var fileConflicts, out var autoMergedJson))
                {
                    if (fileConflicts.Count == 0 && autoMergedJson != null)
                    {
                        var abs = Path.Combine(repoRoot, relPath.Replace('/', Path.DirectorySeparatorChar));
                        await File.WriteAllTextAsync(abs, autoMergedJson, new UTF8Encoding(false));
                        await RunProcessAsync("git", $"add -- \"{relPath.Replace("\"", "\\\"")}\"", repoRoot);
                        autoResolved.Add(relPath);
                    }
                    else
                    {
                        conflicts.AddRange(fileConflicts);
                    }
                    continue;
                }
            }

            bool isBinary = relPath.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                         || relPath.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                         || relPath.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase);

            var baseText = isBinary ? "(binary file)" : await GitShowTextAsync(repoRoot, $"{baseStage}{relPath}") ?? string.Empty;
            var mineText = isBinary ? "(your local binary file)" : await GitShowTextAsync(repoRoot, $"{mineStage}{relPath}") ?? string.Empty;
            var theirText = isBinary ? "(upstream binary file)" : await GitShowTextAsync(repoRoot, $"{theirStage}{relPath}") ?? string.Empty;

            conflicts.Add(new MergeConflictItem
            {
                FilePath = relPath,
                KeyPath = "[Entire File]",
                BaseText = baseText,
                MineText = mineText,
                TheirText = theirText,
                IsWholeFile = true,
                IsBinary = isBinary
            });
        }

        return new ConflictInspectionReport(autoResolved.Count, autoResolved, conflicts);
    }

    public async Task<RepoSyncResult> ApplyResolutionsAsync(
        string repoRoot,
        IReadOnlyList<string> conflictedFiles,
        IReadOnlyList<MergeConflictItem> resolvedItems,
        bool isStashPop)
    {
        if (resolvedItems.Any(i => !i.IsResolved))
        {
            return new RepoSyncResult(false, "Please resolve every conflict item before applying.");
        }

        var byFile = resolvedItems
            .GroupBy(i => i.FilePath, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        foreach (var relPath in conflictedFiles)
        {
            if (!byFile.TryGetValue(relPath, out var fileItems))
            {
                // Already auto-merged and staged during InspectConflictsAsync
                continue;
            }

            var absPath = Path.Combine(repoRoot, relPath.Replace('/', Path.DirectorySeparatorChar));
            var mineStage = isStashPop ? ":3:" : ":2:";
            var theirStage = isStashPop ? ":2:" : ":3:";

            if (fileItems.Count == 1 && fileItems[0].IsWholeFile)
            {
                var item = fileItems[0];
                if (item.IsBinary)
                {
                    var stage = item.Choice == ConflictChoice.Mine ? mineStage : theirStage;
                    var flag = isStashPop
                        ? (item.Choice == ConflictChoice.Mine ? "--theirs" : "--ours")
                        : (item.Choice == ConflictChoice.Mine ? "--ours" : "--theirs");
                    var chk = await RunProcessAsync("git", $"checkout {flag} -- \"{relPath.Replace("\"", "\\\"")}\"", repoRoot);
                    if (chk.ExitCode != 0)
                    {
                        return new RepoSyncResult(false, $"Failed to checkout binary conflict '{relPath}' ({stage}): {chk.Stderr}");
                    }
                }
                else
                {
                    var parent = Path.GetDirectoryName(absPath);
                    if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                    await File.WriteAllTextAsync(absPath, item.ResolvedText, new UTF8Encoding(false));
                }
            }
            else if (relPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                var baseJson = await GitShowTextAsync(repoRoot, $":1:{relPath}");
                var mineJson = await GitShowTextAsync(repoRoot, $"{mineStage}{relPath}");
                var theirJson = await GitShowTextAsync(repoRoot, $"{theirStage}{relPath}");
                var merged = BuildResolvedJson(relPath, baseJson, mineJson, theirJson, fileItems);
                if (merged == null)
                {
                    return new RepoSyncResult(false, $"Could not reconstruct JSON for '{relPath}'.");
                }
                var parent = Path.GetDirectoryName(absPath);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                await File.WriteAllTextAsync(absPath, merged, new UTF8Encoding(false));
            }

            var addRes = await RunProcessAsync("git", $"add -- \"{relPath.Replace("\"", "\\\"")}\"", repoRoot);
            if (addRes.ExitCode != 0)
            {
                return new RepoSyncResult(false, $"git add failed for '{relPath}': {addRes.Stderr}");
            }
        }

        if (isStashPop)
        {
            await RunProcessAsync("git", "reset HEAD --", repoRoot);
            await RunProcessAsync("git", "stash drop", repoRoot);
            return new RepoSyncResult(true, "Resolved conflicts and re-applied your local edits cleanly.", repoRoot);
        }

        var mergeHeadPath = Path.Combine(repoRoot, ".git", "MERGE_HEAD");
        if (File.Exists(mergeHeadPath))
        {
            var commitRes = await RunProcessAsync("git", "commit --no-edit", repoRoot);
            if (commitRes.ExitCode != 0)
            {
                return new RepoSyncResult(false, $"git commit failed: {commitRes.Stderr}\n{commitRes.Stdout}".Trim());
            }
        }

        return new RepoSyncResult(true, "All merge conflicts resolved and committed!", repoRoot);
    }

    public async Task AbortConflictAsync(string repoRoot, bool isStashPop)
    {
        if (isStashPop)
        {
            await RunProcessAsync("git", "reset --merge", repoRoot);
        }
        else
        {
            await RunProcessAsync("git", "merge --abort", repoRoot);
        }
    }

    public static IReadOnlyList<MergeConflictItem> CreateSimulatedConflicts() => new List<MergeConflictItem>
    {
        new()
        {
            FilePath = "localization/en/Strings/core/translation_strings.json",
            KeyPath = "游戏开始",
            BaseText = "Start Game",
            MineText = "Begin Adventure",
            TheirText = "Play Now",
            IsWholeFile = false
        },
        new()
        {
            FilePath = "localization/en/Almanac/LawnStringsTranslate.json",
            KeyPath = "plants[0].info",
            BaseText = "Shoots peas at zombies.",
            MineText = "Fires single peas down its lane.",
            TheirText = "Peashooters are your first line of defense. They shoot peas at attacking zombies.",
            IsWholeFile = false
        }
    };

    private static bool TryExtractJsonConflicts(
        string relPath,
        string? baseText,
        string? mineText,
        string? theirText,
        out List<MergeConflictItem> conflicts,
        out string? autoMergedJson)
    {
        conflicts = new List<MergeConflictItem>();
        autoMergedJson = null;
        try
        {
            var baseNode = string.IsNullOrWhiteSpace(baseText) ? null : JsonNode.Parse(baseText);
            var mineNode = string.IsNullOrWhiteSpace(mineText) ? null : JsonNode.Parse(mineText);
            var theirNode = string.IsNullOrWhiteSpace(theirText) ? null : JsonNode.Parse(theirText);

            if (mineNode == null || theirNode == null) return false;

            var merged = ThreeWayMergeNode(relPath, string.Empty, baseNode, mineNode, theirNode, conflicts);
            if (conflicts.Count == 0 && merged != null)
            {
                autoMergedJson = merged.ToJsonString(JsonWriteOptions) + "\n";
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string? BuildResolvedJson(
        string relPath,
        string? baseText,
        string? mineText,
        string? theirText,
        IReadOnlyList<MergeConflictItem> resolvedItems)
    {
        try
        {
            var baseNode = string.IsNullOrWhiteSpace(baseText) ? null : JsonNode.Parse(baseText);
            var mineNode = string.IsNullOrWhiteSpace(mineText) ? null : JsonNode.Parse(mineText);
            var theirNode = string.IsNullOrWhiteSpace(theirText) ? null : JsonNode.Parse(theirText);
            if (mineNode == null || theirNode == null) return null;

            var dummy = new List<MergeConflictItem>();
            var merged = ThreeWayMergeNode(relPath, string.Empty, baseNode, mineNode, theirNode, dummy);
            if (merged == null) return null;

            var map = resolvedItems.ToDictionary(i => i.KeyPath, i => i.ResolvedText, StringComparer.Ordinal);
            ApplyKeyOverrides(merged, string.Empty, map);
            return merged.ToJsonString(JsonWriteOptions) + "\n";
        }
        catch
        {
            return null;
        }
    }

    private static JsonNode? ThreeWayMergeNode(
        string filePath,
        string prefix,
        JsonNode? baseNode,
        JsonNode? mineNode,
        JsonNode? theirNode,
        List<MergeConflictItem> conflicts)
    {
        if (mineNode is JsonObject mineObj && theirNode is JsonObject theirObj)
        {
            // Special handling for Almanac plants/zombies arrays keyed by seedType / theZombieType
            var baseObj = baseNode as JsonObject;
            var result = new JsonObject();
            var allKeys = new HashSet<string>(StringComparer.Ordinal);
            if (baseObj != null) foreach (var kv in baseObj) allKeys.Add(kv.Key);
            foreach (var kv in theirObj) allKeys.Add(kv.Key);
            foreach (var kv in mineObj) allKeys.Add(kv.Key);

            // Preserve preferred ordering (mine keys then new their keys)
            var ordered = mineObj.Select(kv => kv.Key)
                .Concat(theirObj.Select(kv => kv.Key).Where(k => !mineObj.ContainsKey(k)))
                .ToList();

            foreach (var key in ordered)
            {
                var path = string.IsNullOrEmpty(prefix) ? key : $"{prefix}.{key}";
                var bVal = baseObj?[key];
                var mVal = mineObj[key];
                var tVal = theirObj[key];

                if ((key == "plants" || key == "zombies") && mVal is JsonArray mArr && tVal is JsonArray tArr)
                {
                    var idKey = key == "plants" ? "seedType" : "theZombieType";
                    var bArr = bVal as JsonArray;
                    result[key] = MergeKeyedArray(filePath, key, idKey, bArr, mArr, tArr, conflicts);
                    continue;
                }

                result[key] = ThreeWayMergeNode(filePath, path, bVal, mVal, tVal, conflicts);
            }
            return result;
        }

        var bStr = NodeScalarString(baseNode);
        var mStr = NodeScalarString(mineNode);
        var tStr = NodeScalarString(theirNode);

        if (string.Equals(mStr, tStr, StringComparison.Ordinal))
        {
            return mineNode?.DeepClone();
        }
        if (string.Equals(mStr, bStr, StringComparison.Ordinal))
        {
            return theirNode?.DeepClone();
        }
        if (string.Equals(tStr, bStr, StringComparison.Ordinal))
        {
            return mineNode?.DeepClone();
        }

        if (mineNode is JsonValue && theirNode is JsonValue)
        {
            conflicts.Add(new MergeConflictItem
            {
                FilePath = filePath,
                KeyPath = string.IsNullOrEmpty(prefix) ? "(root)" : prefix,
                BaseText = bStr,
                MineText = mStr,
                TheirText = tStr,
                IsWholeFile = false
            });
            return mineNode.DeepClone();
        }

        // Complex differing non-object node fallback
        conflicts.Add(new MergeConflictItem
        {
            FilePath = filePath,
            KeyPath = string.IsNullOrEmpty(prefix) ? "(root)" : prefix,
            BaseText = baseNode?.ToJsonString(JsonWriteOptions) ?? string.Empty,
            MineText = mineNode?.ToJsonString(JsonWriteOptions) ?? string.Empty,
            TheirText = theirNode?.ToJsonString(JsonWriteOptions) ?? string.Empty,
            IsWholeFile = false
        });
        return mineNode?.DeepClone() ?? theirNode?.DeepClone();
    }

    private static JsonArray MergeKeyedArray(
        string filePath,
        string arrayName,
        string idKey,
        JsonArray? baseArr,
        JsonArray mineArr,
        JsonArray theirArr,
        List<MergeConflictItem> conflicts)
    {
        var bMap = ToIdMap(baseArr, idKey);
        var mMap = ToIdMap(mineArr, idKey);
        var tMap = ToIdMap(theirArr, idKey);

        var orderedIds = mMap.Keys.Concat(tMap.Keys.Where(id => !mMap.ContainsKey(id))).ToList();
        var mergedArr = new JsonArray();
        foreach (var id in orderedIds)
        {
            bMap.TryGetValue(id, out var bObj);
            mMap.TryGetValue(id, out var mObj);
            tMap.TryGetValue(id, out var tObj);
            var itemNode = ThreeWayMergeNode(filePath, $"{arrayName}[{id}]", bObj, mObj, tObj, conflicts);
            if (itemNode != null) mergedArr.Add(itemNode);
        }
        return mergedArr;
    }

    private static Dictionary<string, JsonObject> ToIdMap(JsonArray? arr, string idKey)
    {
        var dict = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        if (arr == null) return dict;
        foreach (var node in arr)
        {
            if (node is JsonObject obj && obj[idKey] != null)
            {
                dict[obj[idKey]!.ToString()] = obj;
            }
        }
        return dict;
    }

    private static void ApplyKeyOverrides(JsonNode node, string prefix, Dictionary<string, string> overrides)
    {
        if (node is not JsonObject obj) return;

        foreach (var key in obj.Select(k => k.Key).ToList())
        {
            var path = string.IsNullOrEmpty(prefix) ? key : $"{prefix}.{key}";
            var val = obj[key];
            if ((key == "plants" || key == "zombies") && val is JsonArray arr)
            {
                var idKey = key == "plants" ? "seedType" : "theZombieType";
                foreach (var item in arr.OfType<JsonObject>())
                {
                    var id = item[idKey]?.ToString();
                    if (id != null) ApplyKeyOverrides(item, $"{key}[{id}]", overrides);
                }
                continue;
            }

            if (val is JsonObject childObj)
            {
                ApplyKeyOverrides(childObj, path, overrides);
                continue;
            }

            if (overrides.TryGetValue(path, out var newText))
            {
                obj[key] = JsonValue.Create(newText);
            }
        }
    }

    private static string NodeScalarString(JsonNode? node)
    {
        if (node == null) return string.Empty;
        if (node is JsonValue v && v.TryGetValue<string>(out var s)) return s;
        return node.ToJsonString();
    }

    private static async Task<string?> GitShowTextAsync(string repoRoot, string spec)
    {
        var res = await RunProcessAsync("git", $"show \"{spec.Replace("\"", "\\\"")}\"", repoRoot);
        return res.ExitCode == 0 ? res.Stdout : null;
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunProcessAsync(string exe, string args, string workDir)
    {
        var psi = new ProcessStartInfo(exe, args)
        {
            WorkingDirectory = workDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true
        };
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start {exe}");
        var outTask = proc.StandardOutput.ReadToEndAsync();
        var errTask = proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync();
        return (proc.ExitCode, await outTask, await errTask);
    }
}
