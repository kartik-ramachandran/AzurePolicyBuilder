using System.Diagnostics;
using System.Text;

namespace ApimPolicyStudio.Api.Services;

public sealed record ProcessResult(int ExitCode, string Output, bool TimedOut);

/// <summary>
/// Runs git / docker as child processes. Arguments go through ArgumentList (no shell, no quoting
/// bugs), and every line of output passes through <paramref name="redact"/> before it is kept.
/// </summary>
public static class ProcessRunner
{
    public static async Task<ProcessResult> RunAsync(
        string fileName,
        IEnumerable<string> args,
        string? workingDirectory = null,
        IDictionary<string, string>? environment = null,
        TimeSpan? timeout = null,
        Func<string, string>? redact = null,
        Action<string>? onLine = null,
        CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo(fileName)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        if (workingDirectory != null) psi.WorkingDirectory = workingDirectory;
        if (environment != null)
        {
            foreach (var (k, v) in environment) psi.Environment[k] = v;
        }

        var output = new StringBuilder();
        var gate = new object();
        void Add(string? line)
        {
            if (line == null) return;
            var clean = redact != null ? redact(line) : line;
            lock (gate)
            {
                if (output.Length < 512 * 1024) output.Append(clean.TrimEnd('\r')).Append('\n');
            }
            onLine?.Invoke(clean);
        }

        using var process = new Process { StartInfo = psi };
        try
        {
            process.Start();
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            return new ProcessResult(-1, $"Could not start '{fileName}': {ex.Message}", false);
        }
        process.StandardInput.Close();
        process.OutputDataReceived += (_, e) => Add(e.Data);
        process.ErrorDataReceived += (_, e) => Add(e.Data);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout ?? TimeSpan.FromMinutes(2));
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token);
            process.WaitForExit(); // flush async readers
            return new ProcessResult(process.ExitCode, output.ToString(), false);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { /* already gone */ }
            return new ProcessResult(-1, output + (ct.IsCancellationRequested ? "Cancelled." : "Timed out."), !ct.IsCancellationRequested);
        }
    }
}
