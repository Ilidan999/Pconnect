using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Pconnect;

static class PowerShell
{
    public static async Task RunAsync(string operation, string script,
        Dictionary<string, string> variables = null, CancellationToken cancellation = default)
    {
        var shell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        var info = new ProcessStartInfo(shell)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8
        };
        script = "[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false); " +
            "$ProgressPreference = 'SilentlyContinue'; $ErrorActionPreference = 'Stop'; " + script;
        info.ArgumentList.Add("-NoProfile");
        info.ArgumentList.Add("-NonInteractive");
        info.ArgumentList.Add("-OutputFormat");
        info.ArgumentList.Add("Text");
        info.ArgumentList.Add("-EncodedCommand");
        info.ArgumentList.Add(Convert.ToBase64String(Encoding.Unicode.GetBytes(script)));
        if (variables != null)
            foreach (var pair in variables) info.Environment[pair.Key] = pair.Value;

        cancellation.ThrowIfCancellationRequested();
        using var process = Process.Start(info) ?? throw new InvalidOperationException(operation);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            var errors = process.StandardError.ReadToEndAsync(deadline.Token);
            await Task.WhenAll(errors, process.WaitForExitAsync(deadline.Token)).WaitAsync(deadline.Token);
            if (process.ExitCode != 0)
                throw new InvalidOperationException(operation + ": " + (await errors).Trim());
        }
        catch (OperationCanceledException)
        {
            // Restored processes must survive a timeout of their PowerShell parent.
            if (!process.HasExited) process.Kill();
            await process.WaitForExitAsync();
            cancellation.ThrowIfCancellationRequested();
            throw new TimeoutException(operation + " (30 s)");
        }
    }
}
