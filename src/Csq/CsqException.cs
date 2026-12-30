namespace Csq;

/// <summary>A failure whose message is written for the person or agent running csq.</summary>
internal sealed class CsqException(string message, int exitCode = ExitCodes.Failed) : Exception(message)
{
    public int ExitCode { get; } = exitCode;
}

internal static class ExitCodes
{
    public const int Ok = 0;
    public const int SymbolNotResolved = 1;
    public const int Failed = 2;
}
