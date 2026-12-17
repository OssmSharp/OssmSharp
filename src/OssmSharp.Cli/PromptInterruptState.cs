namespace OssmSharp.Cli;

internal interface IPromptInterruptState
{
    bool IsCommandPending { get; }

    void BeginCommand();

    void TrackCommand(Task operation);

    void EndCommand();
}

internal sealed class PromptInterruptState : IPromptInterruptState
{
    private static readonly Task PendingCommand = new TaskCompletionSource().Task;
    private Task? command;

    public bool IsCommandPending => Volatile.Read(ref command) is { IsCompleted: false };

    public void BeginCommand() => Volatile.Write(ref command, PendingCommand);

    public void TrackCommand(Task operation) => Volatile.Write(ref command, operation);

    public void EndCommand() => Volatile.Write(ref command, null);
}
