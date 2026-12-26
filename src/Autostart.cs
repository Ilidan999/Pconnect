using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Pconnect;

// Only a saved change to the startup switch may modify the scheduled task.
static class Autostart
{
    internal static async Task<bool?> ReadAsync()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(
                Path.Combine(Environment.SystemDirectory, "schtasks.exe"), "/Query /TN Pconnect")
                { CreateNoWindow = true, UseShellExecute = false });
            if (process == null) return null;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                if (!process.HasExited) process.Kill();
                return null;
            }
            return process.ExitCode switch { 0 => true, 1 => false, _ => null };
        }
        catch (Exception ex) { Debug.WriteLine(ex); return null; }
    }

    internal static async Task SetEnabledAsync(bool enabled)
    {
        if (enabled)
        {
            string exe = Environment.ProcessPath ?? throw new InvalidOperationException();
            await PowerShell.RunAsync("Pconnect", """
                $a=New-ScheduledTaskAction -Execute $env:PCONNECT_EXE -Argument '--autostart'
                $t=New-ScheduledTaskTrigger -AtLogOn
                $p=New-ScheduledTaskPrincipal -UserId $env:USERNAME -LogonType Interactive -RunLevel Highest
                Register-ScheduledTask -TaskName 'Pconnect' -Action $a -Trigger $t -Principal $p -Force
                """, new() { ["PCONNECT_EXE"] = exe });
        }
        else await PowerShell.RunAsync("Pconnect", "Unregister-ScheduledTask -TaskName 'Pconnect' -Confirm:$false");

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
            key?.DeleteValue("Pconnect", false);
        }
        catch (Exception ex) { Debug.WriteLine(ex); }
    }
}
