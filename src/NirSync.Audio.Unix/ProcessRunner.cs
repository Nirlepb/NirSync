using System.Diagnostics;

namespace NirSync.Audio.Unix;

public sealed record CommandResult(int ExitCode, string StdOut, string StdErr)
{
    public bool Success => ExitCode == 0;
}

public interface IProcessRunner
{
    CommandResult Run(string fileName, string arguments, int timeoutMs = 5000);
    bool CommandExists(string command);
}

/// <summary>
/// Safe, timeout-bounded process runner for Linux (pactl/pw-cli) and macOS (system_profiler/osascript).
/// </summary>
public sealed class SystemProcessRunner : IProcessRunner
{
    public CommandResult Run(string fileName, string arguments, int timeoutMs = 5000)
    {
        try
        {
            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = fileName,
                    Arguments = arguments,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };

            proc.Start();
            var stdOutTask = proc.StandardOutput.ReadToEndAsync();
            var stdErrTask = proc.StandardError.ReadToEndAsync();

            if (!proc.WaitForExit(timeoutMs))
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                return new CommandResult(-1, string.Empty, $"Timed out running {fileName}.");
            }

            return new CommandResult(
                proc.ExitCode,
                stdOutTask.GetAwaiter().GetResult(),
                stdErrTask.GetAwaiter().GetResult());
        }
        catch (Exception ex)
        {
            return new CommandResult(-1, string.Empty, ex.Message);
        }
    }

    public bool CommandExists(string command)
    {
        var result = Run("which", command, timeoutMs: 2000);
        return result.Success && !string.IsNullOrWhiteSpace(result.StdOut);
    }
}
