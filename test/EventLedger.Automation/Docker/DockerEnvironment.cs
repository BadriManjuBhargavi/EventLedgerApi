using System.Diagnostics;
using System.Text;
using EventLedger.Automation.Configuration;
using EventLedger.Automation.Helpers;

namespace EventLedger.Automation.Docker;

/// <summary>
/// Docker orchestration owned by the automation project. When Docker:ManageEnvironment is true (default when
/// running from Visual Studio) the suite brings the stack up with "docker compose up -d --build --wait".
/// Inside the automation container the flag is false because docker compose already started the stack.
/// </summary>
public static class DockerEnvironment
{
    private static bool _startedByUs;

    public static async Task EnsureUpAsync(TestSettings settings)
    {
        if (!settings.Docker.ManageEnvironment)
        {
            return;
        }

        var composeFile = RepoLocator.FindFile(settings.Docker.ComposeFile);
        var timeout = TimeSpan.FromSeconds(settings.Docker.StartupTimeoutSeconds);
        Console.WriteLine($"[docker] docker compose up -d --build --wait  ({composeFile}) - first run builds the images and can take several minutes...");
        await RunDockerAsync(["compose", "-f", composeFile, "up", "-d", "--build", "--wait"], composeFile, timeout);
        _startedByUs = true;
    }

    public static async Task TearDownAsync(TestSettings settings)
    {
        if (!settings.Docker.ManageEnvironment || !_startedByUs || !settings.Docker.TearDownAfterRun)
        {
            return;
        }

        var composeFile = RepoLocator.FindFile(settings.Docker.ComposeFile);
        await RunDockerAsync(["compose", "-f", composeFile, "down", "-v"], composeFile, TimeSpan.FromMinutes(2));
    }

    private static async Task RunDockerAsync(IEnumerable<string> arguments, string composeFile, TimeSpan timeout)
    {
        var startInfo = new ProcessStartInfo("docker")
        {
            WorkingDirectory = Path.GetDirectoryName(composeFile)!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        var output = new StringBuilder();
        using var process = new Process { StartInfo = startInfo };
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) output.AppendLine(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) output.AppendLine(e.Data); };

        try
        {
            process.Start();
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                "Could not start the 'docker' CLI. Install Docker Desktop and make sure it is running, " +
                "or set Automation:Docker:ManageEnvironment=false and start the services yourself.", ex);
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var cts = new CancellationTokenSource(timeout);
        try
        {
            await process.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            throw new TimeoutException($"'docker {string.Join(' ', arguments)}' did not finish within {timeout}.\n{output}");
        }

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"'docker {string.Join(' ', arguments)}' failed with exit code {process.ExitCode}.\n{output}");
        }
    }
}
