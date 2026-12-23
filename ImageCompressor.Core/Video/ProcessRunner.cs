using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace ImageCompressor.Core.Video;

/// <param name="Error">The last part of stderr.</param>
internal sealed record ProcessResult(int ExitCode, string Error);

internal static class ProcessRunner
{
    private const int MaxErrorLength = 4000;

    /// <summary>
    /// Runs a program to its end, passing each stdout line to <paramref name="onOutputLine"/>.
    /// The process never outlives this call: it is killed on cancellation and when the callback throws.
    /// </summary>
    public static async Task<ProcessResult> RunAsync(
        string fileName,
        IEnumerable<string> arguments,
        Action<string> onOutputLine,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        // ArgumentList, not a command line: nothing is parsed by a shell.
        var startInfo = new ProcessStartInfo(fileName, arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = new Process { StartInfo = startInfo };
        try
        {
            process.Start();
        }
        catch (Win32Exception ex)
        {
            throw new InvalidOperationException($"Cannot start \"{fileName}\". Is FFmpeg installed?", ex);
        }

        try
        {
            // Both pipes are read at the same time: a full one would block the process.
            var error = ReadTailAsync(process.StandardError, ct);
            while (await process.StandardOutput.ReadLineAsync(ct) is { } line)
                onOutputLine(line);

            var errorText = await error;
            await process.WaitForExitAsync(ct);
            return new ProcessResult(process.ExitCode, errorText);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                // Wait until it is really gone, so that the caller can delete its files.
                await process.WaitForExitAsync(CancellationToken.None);
            }
        }
    }

    private static async Task<string> ReadTailAsync(StreamReader reader, CancellationToken ct)
    {
        var tail = new StringBuilder();
        var buffer = new char[1024];
        int read;
        while ((read = await reader.ReadAsync(buffer, ct)) > 0)
        {
            tail.Append(buffer, 0, read);
            if (tail.Length > MaxErrorLength)
                tail.Remove(0, tail.Length - MaxErrorLength);
        }

        return tail.ToString().Trim();
    }
}
