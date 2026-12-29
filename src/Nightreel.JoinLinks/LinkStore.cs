using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Nightreel.JoinLinks;

/// <summary>One link as it is kept: never the ticket itself, only its hash.</summary>
public sealed record Link
{
    public required Guid Id { get; init; }

    public required string TicketHash { get; init; }

    public required Guid UserId { get; init; }

    public required DateTimeOffset Created { get; init; }

    public required DateTimeOffset Ends { get; init; }

    public DateTimeOffset? Cancelled { get; init; }

    public DateTimeOffset? Used { get; init; }

    /// <summary>Gets the hash of the one Quick Connect request this link approved. Nothing else is ever approved with it.</summary>
    public string? UsedBySecretHash { get; init; }

    /// <summary>Gets what the device called itself.</summary>
    public string? UsedByDevice { get; init; }
}

/// <summary>links.json cannot be read or written.</summary>
public sealed class LinkFileException(string message, Exception inner) : Exception(message, inner);

/// <summary>
/// The links of this server, in one small file. Every change is on disk before the caller goes on. Using and cancelling one link happen one
/// at a time (<see cref="Use"/>), so it approves one Quick Connect request and never a second, whatever is asked in the same moment. Links do
/// not wait for each other.
/// </summary>
public sealed class LinkStore
{
    /// <summary>Links that are over stay in the owner's list this long.</summary>
    public static readonly TimeSpan KeepOver = TimeSpan.FromDays(30);

    public const int MaxOpen = 500;

    /// <summary>So long a second request for the same link waits for the first (Jellyfin may take its time to sign somebody in).</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);

    private readonly object _lock = new();
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _turns = new();
    private readonly string _file;
    private readonly TimeProvider _clock;
    private readonly Exception? _broken;
    private List<Link> _links = [];

    public LinkStore(string file, TimeProvider clock)
    {
        _file = file;
        _clock = clock;
        // A file that cannot be read stops the plugin until the owner has looked: going on with an empty list would forget which links
        // were cancelled or used.
        try
        {
            _links = File.Exists(file) ? JsonSerializer.Deserialize<List<Link>>(File.ReadAllText(file)) ?? [] : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            _broken = e;
        }
    }

    /// <summary>Gets what is wrong with the file, or null.</summary>
    public string? Trouble => _broken is null ? null : $"{_file} cannot be read ({_broken.Message}). Repair or remove it, then restart Jellyfin.";

    /// <summary>22 characters, 128 random bits.</summary>
    public static string NewTicket() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16));

    public static bool IsTicket(string? ticket) => ticket is { Length: 22 } && ticket.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>Makes a link for one person. The ticket is given out here and never again.</summary>
    public (Link Link, string Ticket)? Make(Guid userId, TimeSpan life)
    {
        var ticket = NewTicket();
        lock (_lock)
        {
            Check();
            var now = _clock.GetUtcNow();
            if (_links.Count(l => IsOpen(l, now)) >= MaxOpen)
            {
                return null;
            }

            var link = new Link { Id = Guid.NewGuid(), TicketHash = Hash(ticket), UserId = userId, Created = now, Ends = now + life };
            Save([.. _links.Where(l => (l.Used ?? l.Cancelled ?? l.Ends) + KeepOver > now), link]);
            return (link, ticket);
        }
    }

    public IReadOnlyList<Link> All()
    {
        lock (_lock)
        {
            Check();
            return [.. _links];
        }
    }

    /// <summary>
    /// Uses a link for one Quick Connect request. <paramref name="prepare"/> looks at the account and the request as they are at that moment, with
    /// no other request for this link running, and gives the approval to make; it throws to refuse. The link is spent on disk first, then the
    /// approval runs; when it fails, nobody was signed in and the link is as before. The same request again is answered as before, without a
    /// second approval. False = the ticket is unknown, or its link is used, over or cancelled.
    /// </summary>
    public async Task<bool> Use(string ticket, string secret, Func<Link, (string Device, Func<Task> Approve)> prepare)
    {
        // (A stranger's ticket is turned away here and never waits or makes anybody wait.)
        if (Find(ticket) is not { } known)
        {
            return false;
        }

        return await Alone(known.Id, async () =>
        {
            var link = Find(ticket);
            if (link is null || (link.Used is null ? !IsOpen(link, _clock.GetUtcNow()) : link.UsedBySecretHash != Hash(secret)))
            {
                return false;
            }

            if (link.Used is not null)
            {
                return true;
            }

            var (device, approve) = prepare(link);
            Replace(link with { Used = _clock.GetUtcNow(), UsedBySecretHash = Hash(secret), UsedByDevice = device });
            try
            {
                await approve().ConfigureAwait(false);
            }
            catch (Exception e)
            {
                try
                {
                    Replace(link);
                }
                catch (LinkFileException f)
                {
                    throw new LinkFileException($"{f.Message} A sign-in failed too ({e.Message}), and its link stays used.", e);
                }

                throw;
            }

            return true;
        }).ConfigureAwait(false);
    }

    /// <summary>Stops a link. The answer is the link as it is now: one that was used first stays used. Null = no such link.</summary>
    public async Task<Link?> Cancel(Guid id)
    {
        if (All().All(l => l.Id != id))
        {
            return null;
        }

        return await Alone(id, () =>
        {
            var link = All().FirstOrDefault(l => l.Id == id);
            return Task.FromResult(link is null || link.Used is not null || link.Cancelled is not null ? link : Replace(link with { Cancelled = _clock.GetUtcNow() }));
        }).ConfigureAwait(false);
    }

    /// <summary>One at a time for each link. <see cref="TimeoutException"/> when the one before does not end.</summary>
    private async Task<T> Alone<T>(Guid id, Func<Task<T>> work)
    {
        var turn = _turns.GetOrAdd(id, _ => new SemaphoreSlim(1, 1));
        if (!await turn.WaitAsync(Patience).ConfigureAwait(false))
        {
            throw new TimeoutException();
        }

        try
        {
            return await work().ConfigureAwait(false);
        }
        finally
        {
            turn.Release();
        }
    }

    private static bool IsOpen(Link l, DateTimeOffset now) => l.Used is null && l.Cancelled is null && l.Ends > now;

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private void Check()
    {
        if (Trouble is { } trouble)
        {
            throw new LinkFileException(trouble, _broken!);
        }
    }

    private Link? Find(string ticket)
    {
        lock (_lock)
        {
            Check();
            return IsTicket(ticket) && Hash(ticket) is var hash ? _links.Find(l => l.TicketHash == hash) : null;
        }
    }

    private Link Replace(Link link)
    {
        lock (_lock)
        {
            Save([.. _links.Select(l => l.Id == link.Id ? link : l)]);
            return link;
        }
    }

    private void Save(List<Link> links)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            var next = _file + ".new";
            var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }

            using (var stream = new FileStream(next, options))
            {
                JsonSerializer.Serialize(stream, links);
                stream.Flush(true);
            }

            File.Move(next, _file, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new LinkFileException($"{_file} cannot be written ({e.Message}).", e);
        }

        _links = links; // (After the disk: what is not saved did not happen.)
    }
}
