using System.Security.Cryptography;
using System.Text.Json.Serialization;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Nightreel.JoinLinks.Api;

public sealed record MakeRequest(
    [property: JsonPropertyName("userId")] Guid UserId,
    [property: JsonPropertyName("hours")] int Hours);

public sealed record Made(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("link")] string Link,
    [property: JsonPropertyName("ends")] DateTimeOffset Ends);

public sealed record Person(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("hasPassword")] bool HasPassword);

public sealed record Shown(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("person")] string Person,
    [property: JsonPropertyName("created")] DateTimeOffset Created,
    [property: JsonPropertyName("ends")] DateTimeOffset Ends,
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("used")] DateTimeOffset? Used,
    [property: JsonPropertyName("device")] string? Device);

/// <summary>The owner's side: make, list and cancel. Administrators only.</summary>
[ApiController]
[Authorize(Policy = Policies.RequiresElevation)]
[Route("JoinLinks/v1")]
[LinkFileTrouble]
public sealed class LinksController(LinkStore store, IUserManager users, IServerApplicationHost host, ILogger<LinksController> logger) : ControllerBase
{
    private static readonly int[] _lives = [1, 24, 24 * 7];

    [HttpGet("people")]
    public ActionResult<IEnumerable<Person>> People() => Ok(Accounts.All(users)
        .Where(Accounts.MayHaveLink)
        .Select(u => new Person(u.Id, u.Username, Accounts.HasPassword(u)))
        .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase));

    [HttpGet("links")]
    public ActionResult<IEnumerable<Shown>> List()
    {
        var now = DateTimeOffset.UtcNow;
        return Ok(store.All().OrderByDescending(l => l.Created).Select(l => new Shown(
            l.Id, users.GetUserById(l.UserId)?.Username ?? "?", l.Created, l.Ends,
            l.Used is not null ? "used" : l.Cancelled is not null ? "cancelled" : l.Ends <= now ? "ended" : "open",
            l.Used, l.UsedByDevice)));
    }

    [HttpPost("links")]
    public async Task<ActionResult<Made>> Make([FromBody] MakeRequest request)
    {
        Response.Headers.CacheControl = "no-store";
        if (!_lives.Contains(request.Hours))
        {
            return BadRequest(new Refusal("hours"));
        }

        if (users.GetUserById(request.UserId) is not { } user || !Accounts.MayHaveLink(user))
        {
            return BadRequest(new Refusal("person"));
        }

        var config = Plugin.Instance!.Configuration;
        if (JoinAddress.Server(config.ServerAddress) is not { } address || JoinAddress.Page(config.LinkPage) is not { } page)
        {
            return BadRequest(new Refusal("address"));
        }

        // (A trial with a stand-in ticket of the same length: no link is made that could not be written.)
        if (JoinAddress.Link(page, host.SystemId, host.FriendlyName, address, new string('-', 22)) is null)
        {
            return BadRequest(new Refusal("long"));
        }

        if (store.Make(user.Id, TimeSpan.FromHours(request.Hours)) is not var (link, ticket))
        {
            return Conflict(new Refusal("many"));
        }

        if (!Accounts.HasPassword(user))
        {
            // Without one, anybody who knows the name gets in. Nobody is told this one: the link is the way in, and an owner can set another.
            try
            {
                await Accounts.SetPassword(users, user, Convert.ToHexString(RandomNumberGenerator.GetBytes(24))).ConfigureAwait(false);
            }
            catch
            {
                await store.Cancel(link.Id).ConfigureAwait(false);
                throw;
            }
        }

        logger.LogInformation("Join link {Id} made for user {User}, ends {Ends}", link.Id, user.Id, link.Ends);
        return Ok(new Made(link.Id, JoinAddress.Link(page, host.SystemId, host.FriendlyName, address, ticket)!, link.Ends));
    }

    [HttpDelete("links/{id:guid}")]
    public async Task<ActionResult> Cancel(Guid id)
    {
        if (await store.Cancel(id).ConfigureAwait(false) is not { } link)
        {
            return NotFound();
        }

        if (link.Used is not null)
        {
            return Conflict(new Refusal("used")); // the person was faster
        }

        logger.LogInformation("Join link {Id} cancelled", id);
        return NoContent();
    }
}

/// <summary>Says a links.json that cannot be read or written as it is, instead of a plain failure.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class LinkFileTroubleAttribute : Microsoft.AspNetCore.Mvc.Filters.ExceptionFilterAttribute
{
    public override void OnException(Microsoft.AspNetCore.Mvc.Filters.ExceptionContext context)
    {
        if (context.Exception is LinkFileException e)
        {
            context.HttpContext.RequestServices.GetService<ILogger<LinksController>>()?.LogError("Join links: {Trouble}", e.Message);
            context.Result = new ObjectResult(new Refusal("file")) { StatusCode = StatusCodes.Status503ServiceUnavailable };
            context.ExceptionHandled = true;
        }
        else if (context.Exception is TimeoutException)
        {
            context.Result = new ObjectResult(new Refusal("busy")) { StatusCode = StatusCodes.Status503ServiceUnavailable };
            context.ExceptionHandled = true;
        }
    }
}
