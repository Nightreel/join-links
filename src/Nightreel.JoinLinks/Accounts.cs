using System.Net;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller.Library;

namespace Nightreel.JoinLinks;

/// <summary>
/// Which accounts a link may sign in. Quick Connect itself asks none of this (it takes a signed-in person's word), so it is asked here,
/// when a link is made and again when it is used.
/// </summary>
public static class Accounts
{
    /// <summary>Never through a link: an administrator's account, or one that is switched off.</summary>
    public static bool MayHaveLink(User? user) =>
        user is not null && !user.HasPermission(PermissionKind.IsAdministrator) && !user.HasPermission(PermissionKind.IsDisabled);

    /// <summary>The account's own limits: its hours, and whether it may be used from outside the home.</summary>
    public static bool MayEnterNow(User user, INetworkManager network, IPAddress from) =>
        user.IsParentalScheduleAllowed() && (user.HasPermission(PermissionKind.EnableRemoteAccess) || network.IsInLocalNetwork(from));

    /// <summary>
    /// Whether the account needs a password to sign in. Only Jellyfin's own sign-in says so by an empty one; accounts of another sign-in
    /// (a directory such as LDAP) keep theirs elsewhere, and nothing here may touch it.
    /// </summary>
    public static bool HasPassword(User user) =>
        !string.IsNullOrEmpty(user.Password) || !string.Equals(user.AuthenticationProviderId, "Jellyfin.Server.Implementations.Users.DefaultAuthenticationProvider", StringComparison.OrdinalIgnoreCase);

    public static IEnumerable<User> All(IUserManager users) =>
#if NET10_0_OR_GREATER
        users.GetUsers();
#else
        users.Users;
#endif

    public static Task SetPassword(IUserManager users, User user, string password) =>
#if NET10_0_OR_GREATER
        users.ChangePassword(user.Id, password);
#else
        users.ChangePassword(user, password);
#endif
}
