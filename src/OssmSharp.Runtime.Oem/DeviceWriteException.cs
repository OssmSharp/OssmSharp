namespace OssmSharp.Runtime;

/// <summary>
/// Describes a failed settings request and its known partial progress.
/// </summary>
/// <remarks>
/// The failed write may also have taken effect. No rollback is implied.
/// </remarks>
/// <param name="commandsWritten">The number of preceding successful writes.</param>
/// <param name="innerException">The provider failure.</param>
public sealed class DeviceWriteException(int commandsWritten, Exception innerException)
    : IOException(
        "Sending settings failed; settings may be partially applied.",
        innerException ?? throw new ArgumentNullException(nameof(innerException)))
{
    /// <summary>
    /// Gets the count of preceding successful writes.
    /// </summary>
    public int CommandsWritten { get; } = commandsWritten;
}
