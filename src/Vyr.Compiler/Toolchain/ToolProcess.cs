// SPDX-FileCopyrightText: 2026 Oliver Ridgway
// SPDX-License-Identifier: Apache-2.0

using System.ComponentModel;
using System.Diagnostics;
using Vyr.Compiler.Diagnostics;

namespace Vyr.Compiler.Toolchain;

public sealed record ToolResult(int? ExitCode, string StandardOutput, string StandardError, DriverDiagnostic? Diagnostic);

public static class ToolProcess
{
    public static async Task<ToolResult> RunAsync(
        string executable, IEnumerable<string> arguments, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.Environment["LC_ALL"] = "C";
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (Exception error) when (error is Win32Exception or IOException or UnauthorizedAccessException)
        {
            return new(null, "", "", Failure(executable, "Could not start tool.", error.Message));
        }

        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));

        try
        {
            await Task.WhenAll(process.WaitForExitAsync(), stdout, stderr).WaitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException) when (process.HasExited) { }

            // A child may still hold a pipe if its parent already exited.
            process.StandardOutput.Dispose();
            process.StandardError.Dispose();
            cancellationToken.ThrowIfCancellationRequested();
            return new(null, "", "", Failure(executable, "Tool timed out after two minutes."));
        }

        return new(process.ExitCode, stdout.Result, stderr.Result, process.ExitCode == 0 ? null :
            Failure(executable, $"Tool exited with code {process.ExitCode}.",
                string.Join(Environment.NewLine, new[] { stderr.Result.Trim(), stdout.Result.Trim() }.Where(s => s.Length > 0))));
    }

    private static DriverDiagnostic Failure(string path, string message, string? detail = null) =>
        new("VYR1102", DiagnosticSeverity.Error, DiagnosticCategory.Toolchain, message, path, Detail: detail);
}
