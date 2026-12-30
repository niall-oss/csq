using System.Globalization;

namespace Csq.Background;

internal sealed record BackgroundSettings(TimeSpan IdleTimeout, int MaxProcesses)
{
    public const string IdleMinutesVariable = "CSQ_IDLE_MINUTES";
    public const string MaxProcessesVariable = "CSQ_MAX_PROCESSES";

    public static BackgroundSettings FromEnvironment() => new(
        TimeSpan.FromMinutes(ReadPositive(IdleMinutesVariable, 120)),
        (int)Math.Ceiling(ReadPositive(MaxProcessesVariable, 3)));

    private static double ReadPositive(string variable, double fallback) =>
        double.TryParse(Environment.GetEnvironmentVariable(variable), CultureInfo.InvariantCulture, out var value) && value > 0
            ? value
            : fallback;
}
