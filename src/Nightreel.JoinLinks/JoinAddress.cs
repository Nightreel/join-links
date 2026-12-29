using System.Text;
using System.Net;
using System.Net.Sockets;

namespace Nightreel.JoinLinks;

/// <summary>Writes the link (PROTOCOL.md, "The link").</summary>
public static class JoinAddress
{
    public const int PathMax = 399;
    private const int NameMax = 60;

    /// <summary>The server's address as a link may carry it, or null: https anywhere, plain http only inside a home network, no key or user name in it.</summary>
    public static string? Server(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.IndexOfAny(['?', '#', '\\', ' ']) >= 0 || !Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var uri) || uri.UserInfo.Length > 0)
        {
            return null;
        }

        var ok = uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && IsHome(uri));
        return ok ? uri.GetComponents(UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.UriEscaped).TrimEnd('/') : null;
    }

    /// <summary>The page a link opens: https, and nothing after its path.</summary>
    public static string? Page(string? raw) =>
        Uri.TryCreate(raw?.Trim(), UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0 && uri.Query.Length == 0 && uri.Fragment.Length == 0
            ? uri.AbsoluteUri : null;

    /// <summary>The whole link, or null when it would be too long even without the server's name.</summary>
    public static string? Link(string page, string serverId, string name, string address, string ticket)
    {
        var shortName = string.Concat(name.EnumerateRunes().Where(r => !Rune.IsControl(r)).Take(NameMax)).Trim();
        foreach (var n in new[] { shortName, string.Empty })
        {
            var path = "/join/1/j/" + serverId + "/" + (n.Length > 0 && n != "-" ? Uri.EscapeDataString(n) : "-") + "/" + Uri.EscapeDataString(address) + "/" + ticket;
            if (path.Length <= PathMax)
            {
                return page + "#" + path;
            }
        }

        return null;
    }

    private static bool IsHome(Uri uri)
    {
        if (!IPAddress.TryParse(uri.DnsSafeHost, out var ip))
        {
            // (A name without a dot, or a router's own ending such as .lan, may mean another machine elsewhere: apps refuse those.)
            return uri.DnsSafeHost.EndsWith(".local", StringComparison.OrdinalIgnoreCase);
        }

        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return ip.IsIPv6UniqueLocal || ip.IsIPv6LinkLocal;
        }

        var b = ip.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and < 32) || (b[0] == 192 && b[1] == 168);
    }
}
