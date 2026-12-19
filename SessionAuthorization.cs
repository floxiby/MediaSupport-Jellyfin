using Jellyfin.Data;
using System.Security.Claims;
using System.Text.Json;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Library;

namespace ContentRequests;
internal static class SessionAuthorization
{
    internal static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    internal static User Require(ClaimsPrincipal principal,IUserManager users,bool admin=false)
    {
        if(string.Equals(principal.FindFirstValue("Jellyfin-IsApiKey"),"true",StringComparison.OrdinalIgnoreCase)||
           !Guid.TryParse(principal.FindFirstValue("Jellyfin-UserId"),out var id)||id==Guid.Empty)
            throw new RequestException("Une session utilisateur Jellyfin est nécessaire.",401);
        var user=users.GetUserById(id);
        if(user==null||user.HasPermission(PermissionKind.IsDisabled))throw new RequestException("Session utilisateur invalide.",401);
        if(admin&&!user.HasPermission(PermissionKind.IsAdministrator))throw new RequestException("Réservé aux administrateurs.",403);
        return user;
    }
}
