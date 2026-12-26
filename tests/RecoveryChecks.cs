using Pconnect;
using System.Text.Json;

static class RecoveryChecks
{
    public static async Task RunAsync()
    {
        var directory = Directory.CreateTempSubdirectory("Pconnect-test-");
        try
        {
            string services = Path.Combine(directory.FullName, "saved-services.json");
            string processes = Path.Combine(directory.FullName, "saved-processes.json");
            string stopped = Path.Combine(directory.FullName, "stopped.txt");
            string script = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "RecoveryMocks.ps1"))
                + Environment.NewLine + File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Interference.ps1"));

            async Task Run(string mode, string failure = "", bool expectError = false, string statePath = null)
            {
                try
                {
                    await PowerShell.RunAsync("Recovery test", script, new()
                    {
                        ["PCONNECT_STATE"] = statePath ?? directory.FullName,
                        ["PCONNECT_MODE"] = mode,
                        ["PCONNECT_TARGETS"] = """{"services":["Alpha","Beta"],"processes":[],"keywords":[]}""",
                        ["SIMULATE"] = failure
                    });
                }
                catch (InvalidOperationException) when (expectError) { return; }
                if (expectError) throw new Exception($"Expected failure: {mode} {failure}");
            }

            await Run("stop");
            if (!File.ReadAllLines(stopped).SequenceEqual(["Alpha"]))
                throw new Exception("Stop affected an unrelated or already stopped service");
            using (var snapshot = JsonDocument.Parse(File.ReadAllText(services)))
                if (snapshot.RootElement.GetArrayLength() != 2) throw new Exception("Incomplete service snapshot");
            await Run("stop", expectError: true);
            await Run("restore", "access", true);
            using (var pending = JsonDocument.Parse(File.ReadAllText(services)))
            {
                var items = pending.RootElement;
                if (items.GetArrayLength() != 1 || items[0].GetProperty("Name").GetString() != "Alpha")
                    throw new Exception("Partial recovery did not retain only the failed service");
            }
            await Run("restore", "wrong-mode", true);
            await Run("restore", "stopped", true);
            await Run("restore");
            if (File.Exists(services)) throw new Exception("Retry did not clear the journal");
            Console.WriteLine("PASS  Recovery checks startup mode, running state and partial retries");

            File.WriteAllText(services, """{"Name":"Beta","Start":3,"Running":false}""");
            await Run("restore");
            if (File.Exists(services)) throw new Exception("Legacy single-service record was not restored");
            File.WriteAllText(services, """[{"Name":"Alpha","Start":2,"Running":true,"Delayed":true}]""");
            await Run("restore");
            if (File.Exists(services)) throw new Exception("Delayed startup was not restored");
            File.WriteAllText(services, "{");
            File.WriteAllText(processes, """{"Path":"test.exe","CmdLine":"test.exe -sample"}""");
            await Run("restore", expectError: true);
            if (!File.Exists(services) || File.Exists(processes))
                throw new Exception("Damaged journal blocked independent process recovery");
            File.Delete(services);
            await Run("stop", expectError: true, statePath: stopped);
            Directory.CreateDirectory(services);
            await Run("stop", expectError: true);
            if (File.ReadAllLines(stopped).Length != 1) throw new Exception("Stop ran without a reliable snapshot");
            Console.WriteLine("PASS  Legacy and delayed start, corrupt journals, duplicate start and unavailable snapshot");
        }
        finally { directory.Delete(recursive: true); }
    }
}
