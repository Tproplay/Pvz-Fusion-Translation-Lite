using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace PvzFusionLocalizer.Services;

public sealed record RemoteCommitInfo(
    string Sha,
    string ShortMessage,
    DateTimeOffset? CommittedAt,
    string? ErrorMessage);

public sealed record TranslationUpdateStatus(
    bool Checked,
    bool UpdateAvailable,
    bool IsGitRepo,
    bool HasDirtyLocalFiles,
    string LocalSha,
    string RemoteSha,
    int CommitsBehind,
    string Summary,
    string? ErrorMessage);

public sealed record RepoSyncResult(
    bool Success,
    string Message,
    string? RepoRoot = null,
    bool HasMergeConflicts = false,
    bool IsStashPopConflict = false,
    IReadOnlyList<string>? ConflictedFiles = null);

public sealed class RepoSyncService
{
    public const string DefaultRepoUrl = "https://github.com/Tproplay/Pvz-Fusion-Translation-Lite.git";
    public const string DefaultRepoSlug = "Tproplay/Pvz-Fusion-Translation-Lite";
    public const string DefaultBranch = "main";
    private const string ZipDownloadUrl = "https://github.com/Tproplay/Pvz-Fusion-Translation-Lite/archive/refs/heads/main.zip";
    private const string SyncManifestFileName = ".pvz-localizer-sync.json";

    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("PvzFusionLocalizer", "2.0"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    public async Task<bool> IsGitAvailableAsync()
    {
        try
        {
            var res = await RunProcessAsync("git", "--version", AppContext.BaseDirectory);
            return res.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public async Task<bool> IsPythonAvailableAsync()
    {
        foreach (var candidate in new[] { "python", "py" })
        {
            try
            {
                var res = await RunProcessAsync(candidate, "--version", AppContext.BaseDirectory);
                if (res.ExitCode == 0) return true;
            }
            catch
            {
            }
        }
        return false;
    }

    public async Task<RemoteCommitInfo> GetLatestRemoteCommitAsync(CancellationToken ct = default)
    {
        try
        {
            using var resp = await Http.GetAsync(
                $"https://api.github.com/repos/{DefaultRepoSlug}/commits/{DefaultBranch}", ct);
            if (!resp.IsSuccessStatusCode)
            {
                return new RemoteCommitInfo(string.Empty, string.Empty, null,
                    $"GitHub API returned {(int)resp.StatusCode} ({resp.ReasonPhrase}).");
            }

            var json = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var sha = root.TryGetProperty("sha", out var sProp) ? sProp.GetString() ?? string.Empty : string.Empty;

            string msg = string.Empty;
            DateTimeOffset? date = null;
            if (root.TryGetProperty("commit", out var commitObj))
            {
                if (commitObj.TryGetProperty("message", out var msgProp))
                {
                    var full = msgProp.GetString() ?? string.Empty;
                    var newline = full.IndexOfAny(new[] { '\r', '\n' });
                    msg = newline >= 0 ? full[..newline].Trim() : full.Trim();
                }
                if (commitObj.TryGetProperty("committer", out var committer) &&
                    committer.TryGetProperty("date", out var dProp) &&
                    DateTimeOffset.TryParse(dProp.GetString(), out var parsedDate))
                {
                    date = parsedDate;
                }
            }

            return new RemoteCommitInfo(sha, msg, date, null);
        }
        catch (Exception ex)
        {
            return new RemoteCommitInfo(string.Empty, string.Empty, null, ex.Message);
        }
    }

    public async Task<TranslationUpdateStatus> CheckForUpdatesAsync(string repoRoot)
    {
        if (string.IsNullOrWhiteSpace(repoRoot) || !Directory.Exists(repoRoot))
        {
            return new TranslationUpdateStatus(false, false, false, false, string.Empty, string.Empty, 0,
                "No repository loaded.", "Repository directory not found.");
        }

        bool isGit = IsGitRepoDir(repoRoot);
        bool dirty = false;
        string localSha = string.Empty;

        if (isGit)
        {
            try
            {
                var headRes = await RunProcessAsync("git", "rev-parse HEAD", repoRoot);
                if (headRes.ExitCode == 0) localSha = headRes.Stdout.Trim();

                var statusRes = await RunProcessAsync("git", "-c core.quotepath=false status --porcelain -- \"localization/\"", repoRoot);
                dirty = statusRes.ExitCode == 0 && !string.IsNullOrWhiteSpace(statusRes.Stdout);
            }
            catch
            {
                isGit = false;
            }
        }
        else
        {
            localSha = ReadSyncManifestSha(repoRoot);
        }

        var remote = await GetLatestRemoteCommitAsync();
        if (!string.IsNullOrEmpty(remote.ErrorMessage) || string.IsNullOrEmpty(remote.Sha))
        {
            return new TranslationUpdateStatus(false, false, isGit, dirty, localSha, string.Empty, 0,
                "Could not reach GitHub to check updates.", remote.ErrorMessage);
        }

        var shortRemote = remote.Sha.Length >= 7 ? remote.Sha[..7] : remote.Sha;
        var dateLabel = remote.CommittedAt.HasValue ? remote.CommittedAt.Value.LocalDateTime.ToString("MMM d, HH:mm") : string.Empty;

        if (isGit)
        {
            // Fetch upstream main cleanly without mutating working tree
            var fetchTarget = await ResolveFetchTargetAsync(repoRoot);
            var fetchRes = await RunProcessAsync("git", $"fetch --quiet {fetchTarget} {DefaultBranch}", repoRoot);
            if (fetchRes.ExitCode == 0)
            {
                var behindRes = await RunProcessAsync("git", "rev-list --count HEAD..FETCH_HEAD", repoRoot);
                if (behindRes.ExitCode == 0 && int.TryParse(behindRes.Stdout.Trim(), out int behind))
                {
                    if (behind == 0)
                    {
                        return new TranslationUpdateStatus(true, false, true, dirty, localSha, remote.Sha, 0,
                            $"Translations are up to date ({shortRemote}).", null);
                    }

                    var commitWord = behind == 1 ? "commit" : "commits";
                    return new TranslationUpdateStatus(true, true, true, dirty, localSha, remote.Sha, behind,
                        $"{behind} new {commitWord} available ({shortRemote}): {remote.ShortMessage}", null);
                }
            }
        }

        if (!string.IsNullOrEmpty(localSha) && string.Equals(localSha, remote.Sha, StringComparison.OrdinalIgnoreCase))
        {
            return new TranslationUpdateStatus(true, false, isGit, dirty, localSha, remote.Sha, 0,
                $"Translations are up to date ({shortRemote}).", null);
        }

        var detail = string.IsNullOrEmpty(dateLabel) ? remote.ShortMessage : $"{remote.ShortMessage} ({dateLabel})";
        var summary = string.IsNullOrEmpty(localSha)
            ? $"Latest GitHub snapshot ({shortRemote}): {detail}"
            : $"Update available ({shortRemote}): {detail}";

        return new TranslationUpdateStatus(true, true, isGit, dirty, localSha, remote.Sha, 1, summary, null);
    }

    private static bool IsGitRepoDir(string repoRoot)
    {
        var gitPath = Path.Combine(repoRoot, ".git");
        return Directory.Exists(gitPath) || File.Exists(gitPath);
    }

    private static bool IsAllowedSyncRelativePath(string relPath)
    {
        var norm = relPath.Replace('\\', '/').TrimStart('/');
        if (norm.StartsWith("localization/", StringComparison.OrdinalIgnoreCase) ||
            norm.StartsWith("scripts/", StringComparison.OrdinalIgnoreCase) ||
            norm.StartsWith("tests/", StringComparison.OrdinalIgnoreCase) ||
            norm.StartsWith("docs/", StringComparison.OrdinalIgnoreCase) ||
            norm.StartsWith(".github/", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        return norm.Equals("README.md", StringComparison.OrdinalIgnoreCase) ||
               norm.Equals("CONTRIBUTING.md", StringComparison.OrdinalIgnoreCase) ||
               norm.Equals("requirements.txt", StringComparison.OrdinalIgnoreCase) ||
               norm.Equals("GEMINI.md", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<RepoSyncResult> DownloadUpdatesAsync(
        string repoRoot,
        bool stashIfDirty,
        Action<string>? onProgress = null)
    {
        if (string.IsNullOrWhiteSpace(repoRoot) || !Directory.Exists(repoRoot))
        {
            return new RepoSyncResult(false, "Repository directory not found.");
        }

        if (IsGitRepoDir(repoRoot) && await IsGitAvailableAsync())
        {
            return await PullGitUpdatesAsync(repoRoot, stashIfDirty, onProgress);
        }

        var localSha = ReadSyncManifestSha(repoRoot);
        if (!string.IsNullOrEmpty(localSha))
        {
            onProgress?.Invoke("Checking changed files since last sync...");
            var remote = await GetLatestRemoteCommitAsync();
            if (!string.IsNullOrEmpty(remote.Sha))
            {
                if (string.Equals(localSha, remote.Sha, StringComparison.OrdinalIgnoreCase))
                {
                    var shortSha = remote.Sha.Length >= 7 ? remote.Sha[..7] : remote.Sha;
                    return new RepoSyncResult(true, $"Translations are already up to date ({shortSha}).", repoRoot);
                }

                var incremental = await TrySyncIncrementalViaCompareAsync(repoRoot, localSha, remote, onProgress);
                if (incremental != null)
                {
                    return incremental;
                }
            }
        }

        return await SyncZipSnapshotAsync(repoRoot, onProgress);
    }

    private async Task<RepoSyncResult?> TrySyncIncrementalViaCompareAsync(
        string repoRoot,
        string localSha,
        RemoteCommitInfo remote,
        Action<string>? onProgress)
    {
        try
        {
            using var resp = await Http.GetAsync(
                $"https://api.github.com/repos/{DefaultRepoSlug}/compare/{Uri.EscapeDataString(localSha)}...{Uri.EscapeDataString(remote.Sha)}");
            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }

            var json = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (!root.TryGetProperty("files", out var filesProp) || filesProp.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            // GitHub Compare API truncates at 300 files; fall back to full archive if diff is huge
            if (filesProp.GetArrayLength() >= 250)
            {
                return null;
            }

            var entries = filesProp.EnumerateArray().ToList();
            var relevant = entries
                .Where(f => f.TryGetProperty("filename", out var fn) && IsAllowedSyncRelativePath(fn.GetString() ?? ""))
                .ToList();

            int total = relevant.Count;
            int processed = 0;
            int updatedCount = 0;
            var repoRootFull = Path.GetFullPath(repoRoot);

            foreach (var fileObj in relevant)
            {
                processed++;
                var relPath = fileObj.GetProperty("filename").GetString() ?? string.Empty;
                var status = fileObj.TryGetProperty("status", out var st) ? st.GetString() ?? "modified" : "modified";
                var destPath = Path.GetFullPath(Path.Combine(repoRootFull, relPath.Replace('/', Path.DirectorySeparatorChar)));

                // Path-traversal guard
                if (!destPath.StartsWith(repoRootFull, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (status.Equals("removed", StringComparison.OrdinalIgnoreCase))
                {
                    if (File.Exists(destPath))
                    {
                        File.Delete(destPath);
                        updatedCount++;
                    }
                    continue;
                }

                if (status.Equals("renamed", StringComparison.OrdinalIgnoreCase) &&
                    fileObj.TryGetProperty("previous_filename", out var prevProp))
                {
                    var prevRel = prevProp.GetString() ?? string.Empty;
                    if (IsAllowedSyncRelativePath(prevRel))
                    {
                        var prevPath = Path.GetFullPath(Path.Combine(repoRootFull, prevRel.Replace('/', Path.DirectorySeparatorChar)));
                        if (prevPath.StartsWith(repoRootFull, StringComparison.OrdinalIgnoreCase) && File.Exists(prevPath))
                        {
                            File.Delete(prevPath);
                        }
                    }
                }

                onProgress?.Invoke($"Downloading changed file {processed}/{total}: {Path.GetFileName(relPath)}");
                var escapedPath = string.Join("/", relPath.Split('/').Select(Uri.EscapeDataString));
                var rawUrl = $"https://raw.githubusercontent.com/{DefaultRepoSlug}/{remote.Sha}/{escapedPath}";

                using var fileResp = await Http.GetAsync(rawUrl);
                if (!fileResp.IsSuccessStatusCode)
                {
                    return null;
                }

                var parent = Path.GetDirectoryName(destPath);
                if (!string.IsNullOrEmpty(parent))
                {
                    Directory.CreateDirectory(parent);
                }
                await using var netStream = await fileResp.Content.ReadAsStreamAsync();
                await using var fs = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None);
                await netStream.CopyToAsync(fs);
                updatedCount++;
            }

            WriteSyncManifestSha(repoRoot, remote.Sha, remote.ShortMessage);
            var shortSha = remote.Sha.Length >= 7 ? remote.Sha[..7] : remote.Sha;
            return new RepoSyncResult(
                true,
                updatedCount == 0
                    ? $"Already up to date ({shortSha}; no translation files changed)."
                    : $"Downloaded {updatedCount} changed file(s) ({shortSha}).",
                repoRoot);
        }
        catch
        {
            return null;
        }
    }

    private async Task<RepoSyncResult> PullGitUpdatesAsync(
        string repoRoot,
        bool stashIfDirty,
        Action<string>? onProgress)
    {
        var statusRes = await RunProcessAsync("git", "-c core.quotepath=false status --porcelain", repoRoot);
        bool isDirty = statusRes.ExitCode == 0 && !string.IsNullOrWhiteSpace(statusRes.Stdout);
        bool stashed = false;

        if (isDirty)
        {
            if (!stashIfDirty)
            {
                return new RepoSyncResult(false,
                    "Local modified files were found. Commit/submit a PR or allow auto-stash before downloading updates.");
            }

            onProgress?.Invoke("Stashing local changes temporarily...");
            var stashRes = await RunProcessAsync("git", "stash push -u -m \"PvzFusionLocalizer auto-stash\"", repoRoot);
            if (stashRes.ExitCode != 0)
            {
                return new RepoSyncResult(false, $"git stash failed: {stashRes.Stderr}");
            }
            stashed = true;
        }

        var fetchTarget = await ResolveFetchTargetAsync(repoRoot);
        onProgress?.Invoke("Fetching latest translations from GitHub...");
        var fetchRes = await RunProcessAsync("git", $"fetch {fetchTarget} {DefaultBranch}", repoRoot);
        if (fetchRes.ExitCode != 0)
        {
            if (stashed) await RunProcessAsync("git", "stash pop", repoRoot);
            return new RepoSyncResult(false, $"git fetch failed: {fetchRes.Stderr}");
        }

        onProgress?.Invoke("Applying updates to local branch...");
        var mergeRes = await RunProcessAsync("git", "merge --ff-only FETCH_HEAD", repoRoot);
        if (mergeRes.ExitCode != 0)
        {
            mergeRes = await RunProcessAsync("git", "merge FETCH_HEAD --no-edit", repoRoot);
            if (mergeRes.ExitCode != 0)
            {
                var unmerged = await GetUnmergedFilesAsync(repoRoot);
                if (unmerged.Count > 0)
                {
                    return new RepoSyncResult(
                        false,
                        $"Merge conflict in {unmerged.Count} file(s). Open the Merge Conflict Resolver to choose which translations to keep.",
                        repoRoot,
                        HasMergeConflicts: true,
                        IsStashPopConflict: false,
                        ConflictedFiles: unmerged);
                }

                await RunProcessAsync("git", "merge --abort", repoRoot);
                if (stashed) await RunProcessAsync("git", "stash pop", repoRoot);
                return new RepoSyncResult(false,
                    $"Could not merge cleanly without conflicts:\n{mergeRes.Stderr}\n{mergeRes.Stdout}".Trim());
            }
        }

        if (stashed)
        {
            onProgress?.Invoke("Restoring your stashed local changes...");
            var popRes = await RunProcessAsync("git", "stash pop", repoRoot);
            if (popRes.ExitCode != 0)
            {
                var unmerged = await GetUnmergedFilesAsync(repoRoot);
                if (unmerged.Count > 0)
                {
                    return new RepoSyncResult(
                        false,
                        $"Updated from GitHub, but your local edits conflict in {unmerged.Count} file(s). Open the Merge Conflict Resolver to keep yours or use upstream.",
                        repoRoot,
                        HasMergeConflicts: true,
                        IsStashPopConflict: true,
                        ConflictedFiles: unmerged);
                }

                return new RepoSyncResult(true,
                    "Downloaded updates, but your local changes had a conflict when re-applying (kept safely in `git stash`).",
                    repoRoot);
            }
        }

        return new RepoSyncResult(true, "Downloaded and merged the latest translations.", repoRoot);
    }

    private static async Task<List<string>> GetUnmergedFilesAsync(string repoRoot)
    {
        var diffRes = await RunProcessAsync("git", "diff --name-only --diff-filter=U", repoRoot);
        if (diffRes.ExitCode != 0 || string.IsNullOrWhiteSpace(diffRes.Stdout))
        {
            return new List<string>();
        }
        return diffRes.Stdout
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim().Trim('"'))
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    public async Task<RepoSyncResult> CloneRepositoryAsync(
        string cloneUrl,
        string targetDir,
        bool addUpstreamIfFork,
        Action<string>? onProgress = null)
    {
        if (string.IsNullOrWhiteSpace(cloneUrl)) cloneUrl = DefaultRepoUrl;
        if (string.IsNullOrWhiteSpace(targetDir))
        {
            return new RepoSyncResult(false, "Please choose a destination folder.");
        }

        if (!await IsGitAvailableAsync())
        {
            return new RepoSyncResult(false, "Git was not found on PATH. Choose 'Download Translation Pack (ZIP)' instead or install Git for Windows.");
        }

        if (Directory.Exists(targetDir) && Directory.EnumerateFileSystemEntries(targetDir).Any())
        {
            return new RepoSyncResult(false, $"Target folder already exists and is not empty:\n{targetDir}");
        }

        var parentDir = Path.GetDirectoryName(targetDir);
        if (!string.IsNullOrEmpty(parentDir))
        {
            Directory.CreateDirectory(parentDir);
        }

        onProgress?.Invoke($"Cloning {cloneUrl} into {targetDir}...");
        var cloneRes = await RunProcessAsync("git", $"clone --branch {DefaultBranch} \"{cloneUrl}\" \"{targetDir}\"",
            parentDir ?? Environment.CurrentDirectory);
        if (cloneRes.ExitCode != 0)
        {
            return new RepoSyncResult(false, $"git clone failed:\n{cloneRes.Stderr}".Trim());
        }

        bool isFork = !cloneUrl.Contains(DefaultRepoSlug, StringComparison.OrdinalIgnoreCase);
        if (addUpstreamIfFork && isFork)
        {
            onProgress?.Invoke("Configuring 'upstream' remote pointing to main repository...");
            await RunProcessAsync("git", $"remote add upstream \"{DefaultRepoUrl}\"", targetDir);
        }

        return new RepoSyncResult(true, "Repository cloned successfully!", targetDir);
    }

    public async Task<RepoSyncResult> DownloadSnapshotToNewFolderAsync(
        string targetDir,
        Action<string>? onProgress = null)
    {
        if (string.IsNullOrWhiteSpace(targetDir))
        {
            return new RepoSyncResult(false, "Please choose a destination folder.");
        }

        Directory.CreateDirectory(targetDir);
        return await SyncZipSnapshotAsync(targetDir, onProgress);
    }

    private async Task<RepoSyncResult> SyncZipSnapshotAsync(string repoRoot, Action<string>? onProgress)
    {
        var tempZip = Path.Combine(Path.GetTempPath(), $"pvz_fusion_l10n_{Guid.NewGuid():N}.zip");
        var tempExtract = Path.Combine(Path.GetTempPath(), $"pvz_fusion_l10n_{Guid.NewGuid():N}");

        try
        {
            onProgress?.Invoke("Checking latest commit info on GitHub...");
            var remote = await GetLatestRemoteCommitAsync();

            onProgress?.Invoke("Downloading translation archive from GitHub...");
            using (var resp = await Http.GetAsync(ZipDownloadUrl, HttpCompletionOption.ResponseHeadersRead))
            {
                if (!resp.IsSuccessStatusCode)
                {
                    return new RepoSyncResult(false, $"Download failed: HTTP {(int)resp.StatusCode} ({resp.ReasonPhrase}).");
                }

                await using var netStream = await resp.Content.ReadAsStreamAsync();
                await using var fs = new FileStream(tempZip, FileMode.Create, FileAccess.Write, FileShare.None);
                var buffer = new byte[81920];
                long totalRead = 0;
                int read;
                while ((read = await netStream.ReadAsync(buffer)) > 0)
                {
                    await fs.WriteAsync(buffer.AsMemory(0, read));
                    totalRead += read;
                    if (totalRead % (1024 * 1024) < 81920)
                    {
                        onProgress?.Invoke($"Downloading translation archive... ({totalRead / (1024.0 * 1024.0):0.0} MB)");
                    }
                }
            }

            onProgress?.Invoke("Extracting translation files...");
            ZipFile.ExtractToDirectory(tempZip, tempExtract, overwriteFiles: true);

            var extractedRoot = Directory.GetDirectories(tempExtract).FirstOrDefault() ?? tempExtract;
            if (!Directory.Exists(Path.Combine(extractedRoot, "localization")))
            {
                return new RepoSyncResult(false, "Downloaded archive did not contain a localization/ folder.");
            }

            onProgress?.Invoke("Updating local files...");
            foreach (var dirName in new[] { "localization", "scripts", "tests", "docs", ".github" })
            {
                var src = Path.Combine(extractedRoot, dirName);
                if (Directory.Exists(src))
                {
                    CopyDirectoryRecursive(src, Path.Combine(repoRoot, dirName));
                }
            }

            foreach (var fileName in new[] { "README.md", "CONTRIBUTING.md", "requirements.txt", "GEMINI.md" })
            {
                var srcFile = Path.Combine(extractedRoot, fileName);
                if (File.Exists(srcFile))
                {
                    File.Copy(srcFile, Path.Combine(repoRoot, fileName), overwrite: true);
                }
            }

            if (!string.IsNullOrEmpty(remote.Sha))
            {
                WriteSyncManifestSha(repoRoot, remote.Sha, remote.ShortMessage);
            }

            var shortSha = remote.Sha.Length >= 7 ? remote.Sha[..7] : "latest";
            return new RepoSyncResult(true, $"Downloaded latest translations ({shortSha}).", repoRoot);
        }
        catch (Exception ex)
        {
            return new RepoSyncResult(false, $"Failed to download updates: {ex.Message}");
        }
        finally
        {
            try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { }
            try { if (Directory.Exists(tempExtract)) Directory.Delete(tempExtract, recursive: true); } catch { }
        }
    }

    public async Task<RepoSyncResult> SetupPythonVenvAsync(string repoRoot, Action<string>? onProgress = null)
    {
        if (string.IsNullOrWhiteSpace(repoRoot) || !Directory.Exists(repoRoot))
        {
            return new RepoSyncResult(false, "Repository root not found.");
        }

        var venvPython = Path.Combine(repoRoot, ".venv", "Scripts", "python.exe");
        if (!File.Exists(venvPython))
        {
            string? pythonExe = null;
            foreach (var candidate in new[] { "python", "py" })
            {
                try
                {
                    var probe = await RunProcessAsync(candidate, "--version", repoRoot);
                    if (probe.ExitCode == 0)
                    {
                        pythonExe = candidate;
                        break;
                    }
                }
                catch
                {
                }
            }

            if (pythonExe == null)
            {
                return new RepoSyncResult(false, "Python was not found on PATH. You can install Python 3.10+ later to run build scripts.");
            }

            onProgress?.Invoke("Creating Python virtual environment (.venv)...");
            var venvArgs = pythonExe == "py" ? "-3 -m venv .venv" : "-m venv .venv";
            var venvRes = await RunProcessAsync(pythonExe, venvArgs, repoRoot);
            if (venvRes.ExitCode != 0 || !File.Exists(venvPython))
            {
                return new RepoSyncResult(false, $"Failed to create .venv: {venvRes.Stderr}");
            }
        }

        var reqPath = Path.Combine(repoRoot, "requirements.txt");
        if (File.Exists(reqPath))
        {
            onProgress?.Invoke("Installing Python build dependencies (requirements.txt)...");
            var pipRes = await RunProcessAsync(venvPython, "-m pip install -r requirements.txt", repoRoot);
            if (pipRes.ExitCode != 0)
            {
                return new RepoSyncResult(false, $"Created .venv, but pip install failed:\n{pipRes.Stderr}".Trim());
            }
        }

        return new RepoSyncResult(true, "Python environment (.venv) is ready.", repoRoot);
    }

    private static async Task<string> ResolveFetchTargetAsync(string repoRoot)
    {
        var remotesRes = await RunProcessAsync("git", "remote", repoRoot);
        if (remotesRes.ExitCode == 0)
        {
            var remotes = remotesRes.Stdout
                .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(r => r.Trim())
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            if (remotes.Contains("upstream")) return "upstream";
            if (remotes.Contains("origin"))
            {
                var originUrl = await RunProcessAsync("git", "remote get-url origin", repoRoot);
                if (originUrl.ExitCode == 0 && originUrl.Stdout.Contains(DefaultRepoSlug, StringComparison.OrdinalIgnoreCase))
                {
                    return "origin";
                }
            }
        }

        return $"\"{DefaultRepoUrl}\"";
    }

    private static string ReadSyncManifestSha(string repoRoot)
    {
        try
        {
            var path = Path.Combine(repoRoot, SyncManifestFileName);
            if (!File.Exists(path)) return string.Empty;
            using var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
            return doc.RootElement.TryGetProperty("commit_sha", out var prop)
                ? prop.GetString() ?? string.Empty
                : string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static void WriteSyncManifestSha(string repoRoot, string sha, string message)
    {
        try
        {
            var path = Path.Combine(repoRoot, SyncManifestFileName);
            var payload = new
            {
                commit_sha = sha,
                message,
                updated_at = DateTimeOffset.UtcNow.ToString("O"),
                source = $"https://github.com/{DefaultRepoSlug}"
            };
            File.WriteAllText(path, JsonSerializer.Serialize(payload, JsonOptions), new UTF8Encoding(false));
        }
        catch
        {
        }
    }

    private static void CopyDirectoryRecursive(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);
        foreach (var file in Directory.GetFiles(sourceDir))
        {
            var targetFile = Path.Combine(destDir, Path.GetFileName(file));
            File.Copy(file, targetFile, overwrite: true);
        }
        foreach (var subDir in Directory.GetDirectories(sourceDir))
        {
            CopyDirectoryRecursive(subDir, Path.Combine(destDir, Path.GetFileName(subDir)));
        }
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunProcessAsync(string exe, string args, string workDir)
    {
        var psi = new ProcessStartInfo(exe, args)
        {
            WorkingDirectory = Directory.Exists(workDir) ? workDir : AppContext.BaseDirectory,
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
