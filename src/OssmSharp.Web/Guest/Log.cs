namespace OssmSharp.Web.Guest;

internal static partial class Log
{
    [LoggerMessage(EventId = 100, Level = LogLevel.Information, Message = "Saved the guest session in an HttpOnly browser cookie.")]
    internal static partial void BrowserSessionSaved(this ILogger logger);

    [LoggerMessage(EventId = 101, Level = LogLevel.Information, Message = "Ended the saved guest session and cleared the browser cookie.")]
    internal static partial void BrowserSessionEnded(this ILogger logger);

    [LoggerMessage(EventId = 102, Level = LogLevel.Warning, Message = "Guest session {Operation} rejected ({Code}).")]
    internal static partial void SessionRequestRejected(this ILogger logger, string operation, string code);

    [LoggerMessage(EventId = 104, Level = LogLevel.Error, Message = "Guest session {Operation} received an invalid control-session response.")]
    internal static partial void SessionResponseInvalid(this ILogger logger, string operation);

    [LoggerMessage(EventId = 105, Level = LogLevel.Debug, Message = "Cleared the guest browser cookie without issuing a device request.")]
    internal static partial void BrowserCookieCleared(this ILogger logger);
}
