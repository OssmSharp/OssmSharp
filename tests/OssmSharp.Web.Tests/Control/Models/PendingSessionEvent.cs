namespace OssmSharp.Web.Tests.Control.Models;

internal sealed record PendingSessionEvent(PendingSessionEventKind Kind, int Speed, int Stroke);
