namespace OssmSharp.Web;

/// <summary>
/// Builds the two isolated web applications owned by the single-process web host.
/// </summary>
public interface IWebApplicationFactory
{
    /// <summary>
    /// Builds an application in startup order: guest (0), then user (1).
    /// </summary>
    /// <param name="index">The application index, 0 for guest or 1 for user.</param>
    /// <returns>The application host. The caller owns its lifecycle and disposal.</returns>
    IHost Create(int index);
}
