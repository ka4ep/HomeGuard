using System.Security.Claims;

namespace HomeGuard.Api;

internal static class ClaimsPrincipalExtensions
{
    /// <summary>The signed-in person, or null for an API-key client.</summary>
    internal static Guid? UserId(this ClaimsPrincipal user)
        => Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
}
