using System.Diagnostics;
using System.IO;
using System.Text;

namespace PvzFusionLocalizer.Services;

public sealed class BuildRunnerService
{
    private Process? _activeProcess;

    public bool IsRunning => _activeProcess is { HasExited: false };

    public string ResolvePythonExecutable(string repoRoot)
    {
        var venvPython = Path.Combine(repoRoot, ".venv", "Scripts", "python.exe");
        if (File.Exists(venvPython))
        {
            return venvPython;
        }
        return "python";
    }

    public Task<int> RunScriptAsync(
        string repoRoot,
        string scriptRelativePath,
        IReadOnlyList<string> args,
        Action<string> onOutput,
        CancellationToken cancellationToken = default) =>
        RunScriptAsync(repoRoot, scriptRelativePath, args, (line, _) => onOutput(line), cancellationToken);

    public async Task<int> RunScriptAsync(
        string repoRoot,
        string scriptRelativePath,
        IReadOnlyList<string> args,
        Action<string, bool> onOutput,
        CancellationToken cancellationToken = default)
    {
        var pythonExe = ResolvePythonExecutable(repoRoot);
        var scriptPath = Path.Combine(repoRoot, scriptRelativePath.Replace('/', Path.DirectorySeparatorChar));

        var psi = new ProcessStartInfo
        {
            FileName = pythonExe,
            WorkingDirectory = repoRoot,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        psi.ArgumentList.Add("-u");
        psi.ArgumentList.Add(scriptPath);
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        _activeProcess = proc;

        proc.OutputDataReceived += (_, e) => { if (e.Data != null) onOutput(e.Data, false); };
        proc.ErrorDataReceived += (_, e) => { if (e.Data != null) onOutput(e.Data, true); };

        onOutput($"> {pythonExe} {scriptRelativePath} {string.Join(" ", args)}", false);
        proc.Start();
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        using var reg = cancellationToken.Register(() =>
        {
            try
            {
                if (!proc.HasExited)
                {
                    proc.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                // Ignore kill race
            }
        });

        await proc.WaitForExitAsync(cancellationToken);
        _activeProcess = null;
        return proc.ExitCode;
    }

    public void StopActiveProcess()
    {
        try
        {
            if (_activeProcess is { HasExited: false })
            {
                _activeProcess.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // Ignore
        }
    }
}
