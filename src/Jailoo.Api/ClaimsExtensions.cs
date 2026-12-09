using System.Security.Claims;
using Jailoo.Application.Common;

namespace Jailoo.Api;

public static class ClaimsExtensions
{
    public static Guid GetUserId(this ClaimsPrincipal user)
    {
        var s = user.FindFirst("sub")?.Value ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return Guid.TryParse(s, out var id) ? id : throw new UnauthorizedException();
    }
}
