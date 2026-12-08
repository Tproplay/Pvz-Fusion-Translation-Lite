using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PvzFusionLocalizer.Services;

public sealed record GitStatusSnapshot(
    bool IsGitRepo,
    string CurrentBranch,
    string RemoteSlug,
    IReadOnlyList<string> ChangedFiles,
    string? ErrorMessage);

public sealed record PrSubmissionResult(
    bool Success,
    string BranchName,
    string? PullRequestUrl,
    bool OpenedCompareFallback,
    string Message);

public sealed partial class GitPrService
{
    [GeneratedRegex(@"github\.com[:/]([^/]+)/([^/.]+)(?:\.git)?$", RegexOptions.IgnoreCase)]
    private static partial Regex GitHubRemoteRegex();

    public async Task<GitStatusSnapshot> InspectStatusAsync(string repoRoot, string localeCode, string scopeMode = "locale")
    {
        if (string.IsNullOrWhiteSpace(repoRoot) || !Directory.Exists(repoRoot))
        {
            return new GitStatusSnapshot(false, string.Empty, string.Empty, Array.Empty<string>(), "Repository directory not found.");
        }

        var topRes = await RunProcessAsync("git", "rev-parse --show-toplevel", repoRoot);
        if (topRes.ExitCode != 0)
        {
            return new GitStatusSnapshot(false, string.Empty, string.Empty, Array.Empty<string>(),
                "This folder is not a Git repository. Clone the repository with git to use the PR workflow.");
        }

        var branchRes = await RunProcessAsync("git", "rev-parse --abbrev-ref HEAD", repoRoot);
        var remoteRes = await RunProcessAsync("git", "remote get-url origin", repoRoot);

        string statusArgs = scopeMode switch
        {
            "all" => "-c core.quotepath=false status --porcelain",
            "localization" => "-c core.quotepath=false status --porcelain -- \"localization/\"",
            _ => string.IsNullOrWhiteSpace(localeCode)
                ? "-c core.quotepath=false status --porcelain -- \"localization/\""
                : $"-c core.quotepath=false status --porcelain -- \"localization/{localeCode}/\""
        };
        var statusRes = await RunProcessAsync("git", statusArgs, repoRoot);

        var files = statusRes.Stdout
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Length > 3 ? line[3..].Trim().Trim('"') : line.Trim())
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToList();

        string slug = string.Empty;
        if (remoteRes.ExitCode == 0)
        {
            var m = GitHubRemoteRegex().Match(remoteRes.Stdout.Trim());
            if (m.Success)
            {
                slug = $"{m.Groups[1].Value}/{m.Groups[2].Value}";
            }
        }

        return new GitStatusSnapshot(
            true,
            branchRes.Stdout.Trim(),
            slug,
            files,
            null);
    }

    public async Task<PrSubmissionResult> SubmitPullRequestAsync(
        string repoRoot,
        string localeCode,
        string branchName,
        string prTitle,
        string prBody,
        IReadOnlyList<string>? selectedFiles = null,
        bool createPullRequest = true,
        Action<string>? onProgress = null)
    {
        var filesToStage = selectedFiles?.Where(f => !string.IsNullOrWhiteSpace(f)).Distinct(StringComparer.Ordinal).ToList()
                           ?? new List<string>();
        var snapshot = await InspectStatusAsync(repoRoot, localeCode, "all");
        if (!snapshot.IsGitRepo)
        {
            return new PrSubmissionResult(false, branchName, null, false, snapshot.ErrorMessage ?? "Not a git repository.");
        }
        if (filesToStage.Count == 0)
        {
            return new PrSubmissionResult(false, branchName, null, false, "Select at least one modified file to commit.");
        }

        onProgress?.Invoke($"Creating branch '{branchName}'...");
        var checkout = await RunProcessAsync("git", $"checkout -B \"{branchName}\"", repoRoot);
        if (checkout.ExitCode != 0)
        {
            return new PrSubmissionResult(false, branchName, null, false, $"git checkout failed: {checkout.Stderr}");
        }

        onProgress?.Invoke($"Staging {filesToStage.Count} selected file(s)...");
        foreach (var file in filesToStage)
        {
            var addRes = await RunProcessAsync("git", $"add -- \"{file.Replace("\"", "\\\"")}\"", repoRoot);
            if (addRes.ExitCode != 0)
            {
                return new PrSubmissionResult(false, branchName, null, false, $"git add failed for '{file}': {addRes.Stderr}");
            }
        }

        onProgress?.Invoke("Creating commit...");
        var safeTitle = prTitle.Replace("\"", "'");
        var commitRes = await RunProcessAsync("git", $"commit -m \"{safeTitle}\"", repoRoot);
        if (commitRes.ExitCode != 0)
        {
            return new PrSubmissionResult(false, branchName, null, false, $"git commit failed: {commitRes.Stderr}\n{commitRes.Stdout}");
        }

        onProgress?.Invoke($"Pushing '{branchName}' to origin...");
        var pushRes = await RunProcessAsync("git", $"push -u origin \"{branchName}\"", repoRoot);
        if (pushRes.ExitCode != 0)
        {
            return new PrSubmissionResult(false, branchName, null, false, $"git push failed: {pushRes.Stderr}");
        }

        if (!createPullRequest)
        {
            return new PrSubmissionResult(true, branchName, null, false,
                $"Committed {filesToStage.Count} file(s) and pushed branch '{branchName}' to origin.");
        }

        onProgress?.Invoke("Opening Pull Request on GitHub...");
        // 1) Try gh CLI first (handles forks & auth smoothly)
        var ghBodyFile = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(ghBodyFile, prBody, new UTF8Encoding(false));
            var ghRes = await RunProcessAsync(
                "gh",
                $"pr create --base main --head \"{branchName}\" --title \"{safeTitle}\" --body-file \"{ghBodyFile}\"",
                repoRoot);
            if (ghRes.ExitCode == 0)
            {
                var url = ghRes.Stdout.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                    .LastOrDefault(l => l.StartsWith("http", StringComparison.OrdinalIgnoreCase))?.Trim();
                return new PrSubmissionResult(true, branchName, url, false, "Pull Request created via GitHub CLI.");
            }
        }
        catch
        {
            // Fall through to REST API / compare URL
        }
        finally
        {
            try { File.Delete(ghBodyFile); } catch { }
        }

        // 2) Fallback: GitHub REST API using git credential fill token
        if (!string.IsNullOrWhiteSpace(snapshot.RemoteSlug))
        {
            var token = await TryReadGitCredentialTokenAsync(repoRoot);
            if (!string.IsNullOrWhiteSpace(token))
            {
                var apiUrl = await TryCreatePrViaApiAsync(snapshot.RemoteSlug, branchName, prTitle, prBody, token);
                if (!string.IsNullOrWhiteSpace(apiUrl))
                {
                    return new PrSubmissionResult(true, branchName, apiUrl, false, "Pull Request created via GitHub API.");
                }
            }

            var compareUrl = $"https://github.com/{snapshot.RemoteSlug}/compare/main...{Uri.EscapeDataString(branchName)}?expand=1";
            return new PrSubmissionResult(
                true,
                branchName,
                compareUrl,
                true,
                "Branch pushed! Open the URL below in your browser to finish creating the Pull Request.");
        }

        return new PrSubmissionResult(true, branchName, null, false, $"Branch '{branchName}' committed and pushed.");
    }

    private static async Task<string?> TryReadGitCredentialTokenAsync(string repoRoot)
    {
        try
        {
            var psi = new ProcessStartInfo("git", "credential fill")
            {
                WorkingDirectory = repoRoot,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            using var proc = Process.Start(psi);
            if (proc == null) return null;
            await proc.StandardInput.WriteAsync("protocol=https\nhost=github.com\n\n");
            proc.StandardInput.Close();
            var output = await proc.StandardOutput.ReadToEndAsync();
            await proc.WaitForExitAsync();
            foreach (var line in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (line.StartsWith("password=", StringComparison.OrdinalIgnoreCase))
                {
                    return line["password=".Length..].Trim();
                }
            }
        }
        catch
        {
        }
        return null;
    }

    private static async Task<string?> TryCreatePrViaApiAsync(
        string remoteSlug,
        string headBranch,
        string title,
        string body,
        string token)
    {
        try
        {
            using var client = new HttpClient();
            client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("PvzFusionLocalizer", "2.0"));
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

            var payload = JsonSerializer.Serialize(new
            {
                title,
                body,
                head = headBranch,
                base_branch = "main"
            }).Replace("\"base_branch\"", "\"base\"");

            var content = new StringContent(payload, Encoding.UTF8, "application/json");
            var resp = await client.PostAsync($"https://api.github.com/repos/{remoteSlug}/pulls", content);
            if (!resp.IsSuccessStatusCode) return null;
            var json = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("html_url", out var urlProp))
            {
                return urlProp.GetString();
            }
        }
        catch
        {
        }
        return null;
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
