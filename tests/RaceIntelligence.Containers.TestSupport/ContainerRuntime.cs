using System.ComponentModel;
using System.Diagnostics;

namespace RaceIntelligence.Containers.TestSupport;

/// <summary>Tells a missing Docker, which is a reason to skip tests, from a real startup failure.</summary>
public static class ContainerRuntime
{
    /// <summary>
    /// Whether a failed startup can be blamed on this computer having no running Docker. Never on a
    /// build server, where skipping would report success without having tested anything.
    /// </summary>
    public static bool IsMissing() => !IsBuildServer && !DockerAnswers();

    // GitHub Actions and most other build servers set it.
    private static bool IsBuildServer => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CI"));

    private static bool DockerAnswers()
    {
        try
        {
            using var docker = Process.Start(new ProcessStartInfo("docker", ["info", "--format", "{{.ServerVersion}}"])
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            })!;

            if (docker.WaitForExit(TimeSpan.FromSeconds(20)))
            {
                return docker.ExitCode == 0;
            }

            docker.Kill();
            return false;
        }
        catch (Win32Exception)
        {
            // Not installed.
            return false;
        }
    }
}
