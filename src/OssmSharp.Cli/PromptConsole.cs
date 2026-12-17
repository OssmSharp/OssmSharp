namespace OssmSharp.Cli;

internal sealed class PromptConsole(TextWriter output, TextWriter error, bool colourOutput = false, bool colourError = false)
{
    private const string SuccessColour = "\u001b[32m";
    private const string WarningColour = "\u001b[33m";
    private const string ErrorColour = "\u001b[31m";
    private const string ResetColour = "\u001b[0m";

    public TextWriter Output { get; } = TextWriter.Synchronized(output);

    public TextWriter Error { get; } = TextWriter.Synchronized(error);

    public string Success { get; } = colourOutput ? SuccessColour : string.Empty;

    public string Warning { get; } = colourOutput ? WarningColour : string.Empty;

    public string Failure { get; } = colourError ? ErrorColour : string.Empty;

    public string OutputReset { get; } = colourOutput ? ResetColour : string.Empty;

    public string ErrorReset { get; } = colourError ? ResetColour : string.Empty;

    internal static PromptConsole FromConsole(TextWriter output, TextWriter error) => new(
        output,
        error,
        colourOutput: !Console.IsOutputRedirected && Environment.GetEnvironmentVariable("NO_COLOR") is null && Environment.GetEnvironmentVariable("TERM") != "dumb",
        colourError: !Console.IsErrorRedirected && Environment.GetEnvironmentVariable("NO_COLOR") is null && Environment.GetEnvironmentVariable("TERM") != "dumb");
}
