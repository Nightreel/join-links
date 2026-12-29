using System.Text.Json.Serialization;
using MediaBrowser.Common.Extensions;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller.Authentication;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Net;
using MediaBrowser.Controller.QuickConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Nightreel.JoinLinks.Api;

// (The names are written out: Jellyfin itself would answer them with a capital letter.)
public sealed record RedeemRequest(
    [property: JsonPropertyName("ticket")] string? Ticket,
    [property: JsonPropertyName("secret")] string? Secret);

public sealed record Refusal(
    [property: JsonPropertyName("reason")] string Reason);

/// <summary>
/// The one address an app calls (PROTOCOL.md, "Using a link"). It answers no key: it approves the Quick Connect request the app started itself,
/// and the app gets its sign-in from Jellyfin as always. The app names that request by its secret, not its code: a code is shown on screens and
/// says nothing about who asks. Tickets and secrets are never logged.
/// There is no limit on wrong tickets: one has 128 random bits, and a limit would only let a stranger lock the real person out.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("JoinLinks/v1/redeem")]
public sealed class RedeemController(
    LinkStore store,
    IQuickConnect quickConnect,
    IUserManager users,
    INetworkManager network,
    IAuthorizationContext authorization,
    ILogger<RedeemController> logger) : ControllerBase
{
    [HttpPost]
    [RequestSizeLimit(1024)]
    [Consumes("application/json")]
    public async Task<ActionResult> Redeem([FromBody] RedeemRequest request)
    {
        Response.Headers.CacheControl = "no-store";
        var caller = await authorization.GetAuthorizationInfo(Request).ConfigureAwait(false);
        if (string.IsNullOrEmpty(caller.DeviceId) || request.Secret is not { Length: > 0 and <= 200 } secret)
        {
            return Refuse(StatusCodes.Status400BadRequest, "request");
        }

        try
        {
            var signedIn = false;
            var good = await store.Use(request.Ticket ?? string.Empty, secret, link =>
            {
                signedIn = true;
                return Prepare(link, secret, caller.DeviceId);
            }).ConfigureAwait(false);
            if (good && signedIn)
            {
                logger.LogInformation("A join link signed somebody in (the list of links says whom)");
            }

            // Unknown, used, ended, cancelled and "not for this account" are one answer: a stranger learns nothing from it.
            return good ? StatusCode(StatusCodes.Status202Accepted) : Refuse(StatusCodes.Status410Gone, "link");
        }
        catch (RefusedException e)
        {
            return Refuse(e.Status, e.Reason);
        }
        catch (Exception e) when (e is ResourceNotFoundException or InvalidOperationException)
        {
            return Refuse(StatusCodes.Status400BadRequest, "quickConnect");
        }
        catch (SecurityException)
        {
            return Refuse(StatusCodes.Status403Forbidden, "account"); // too many sessions, or this device is not allowed
        }
        catch (AuthenticationException)
        {
            return Refuse(StatusCodes.Status409Conflict, "quickConnectOff");
        }
        catch (TimeoutException)
        {
            return Refuse(StatusCodes.Status503ServiceUnavailable, "busy");
        }
        catch (LinkFileException e)
        {
            logger.LogError("Join links: {Trouble}", e.Message);
            return Refuse(StatusCodes.Status503ServiceUnavailable, "file");
        }
    }

    /// <summary>Asked while no other request for this link runs, right before it is used: accounts change. Whoever comes here holds a good link, so it may know why.</summary>
    private (string Device, Func<Task> Approve) Prepare(Link link, string secret, string deviceId)
    {
        if (users.GetUserById(link.UserId) is not { } user || !Accounts.MayHaveLink(user))
        {
            throw new RefusedException(StatusCodes.Status410Gone, "link");
        }

        if (!quickConnect.IsEnabled)
        {
            throw new RefusedException(StatusCodes.Status409Conflict, "quickConnectOff");
        }

        if (!Accounts.MayEnterNow(user, network, HttpContext.GetNormalizedRemoteIP()))
        {
            throw new RefusedException(StatusCodes.Status403Forbidden, "notNow");
        }

        var asked = quickConnect.CheckRequestStatus(secret);
        if (asked.DeviceId != deviceId || asked.Authenticated)
        {
            throw new RefusedException(StatusCodes.Status400BadRequest, "quickConnect");
        }

        return (Clean(asked.DeviceName), () => quickConnect.AuthorizeRequest(user.Id, asked.Code));
    }

    private static string Clean(string? text)
    {
        var plain = new string([.. (text ?? string.Empty).Where(c => !char.IsControl(c)).Take(60)]).Trim();
        return plain.Length > 0 ? plain : "?";
    }

    private ObjectResult Refuse(int status, string reason) => StatusCode(status, new Refusal(reason));

    private sealed class RefusedException(int status, string reason) : Exception
    {
        public int Status => status;

        public string Reason => reason;
    }
}
