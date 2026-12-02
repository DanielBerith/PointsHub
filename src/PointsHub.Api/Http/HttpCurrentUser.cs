using PointsHub.Application.Abstractions;
using PointsHub.Domain.Auditing;
using PointsHub.Infrastructure.Persistence;

namespace PointsHub.Api.Http;

/// <summary>
/// Reads the acting user from the X-Actor header. Authentication is not part of this service yet;
/// the header only labels audit entries and who recorded redemptions, returns and status changes.
/// </summary>
internal sealed class HttpCurrentUser(IHttpContextAccessor httpContextAccessor) : ICurrentUser
{
    public const string HeaderName = "X-Actor";
    public const string AnonymousActor = "anonymous";

    public string Name
    {
        get
        {
            var context = httpContextAccessor.HttpContext;
            if (context is null)
            {
                return SystemUser.ActorName;
            }

            var actor = context.Request.Headers[HeaderName].ToString().Trim();
            if (actor.Length == 0)
            {
                return AnonymousActor;
            }

            return actor.Length > AuditEntry.ActorMaxLength ? actor[..AuditEntry.ActorMaxLength] : actor;
        }
    }
}
