using Nightreel.JoinLinks;
using Xunit;

public sealed class Clock : TimeProvider
{
    public DateTimeOffset Now = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => Now;
}

public sealed class LinkStoreTests : IDisposable
{
    private static readonly Guid Anna = Guid.NewGuid();
    private readonly string _dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
    private readonly Clock _clock = new();

    private string File_ => Path.Combine(_dir, "links.json");

    private LinkStore Open() => new(File_, _clock);

    private (Link Link, string Ticket) Made(LinkStore s, int hours = 24) => s.Make(Anna, TimeSpan.FromHours(hours))!.Value;

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    [Fact]
    public void A_ticket_is_22_random_characters_and_only_its_hash_is_on_disk()
    {
        var s = Open();
        var (_, a) = Made(s);
        var (_, b) = Made(s);
        Assert.True(LinkStore.IsTicket(a));
        Assert.NotEqual(a, b);
        Assert.DoesNotContain(a, File.ReadAllText(File_));
        Assert.False(LinkStore.IsTicket("short"));
        Assert.False(LinkStore.IsTicket(new string('a', 21) + "/"));
    }

    private static Task<bool> Use(LinkStore s, string t, string secret, Func<Task>? approve = null) => s.Use(t, secret, _ => ("Phone", approve ?? (() => Task.CompletedTask)));

    [Fact]
    public async Task Approves_one_request_and_never_a_second_also_after_a_restart()
    {
        var (_, t) = Made(Open());
        var approved = 0;
        Task Count() => Task.FromResult(approved++);
        Assert.True(await Use(Open(), t, "one", Count));
        Assert.True(await Use(Open(), t, "one", Count)); // the same request again: answered, not approved
        Assert.False(await Use(Open(), t, "two", Count));
        Assert.Equal(1, approved);
        Assert.DoesNotContain("\"one\"", File.ReadAllText(File_));
    }

    [Fact]
    public async Task Ends_and_is_cancelled()
    {
        var s = Open();
        var (_, t) = Made(s, 1);
        _clock.Now += TimeSpan.FromHours(1);
        Assert.False(await Use(s, t, "one"));
        var (l, u) = Made(s);
        Assert.NotNull((await s.Cancel(l.Id))!.Cancelled);
        Assert.False(await Use(s, u, "one"));
        Assert.Null(await s.Cancel(Guid.NewGuid()));
    }

    [Fact]
    public async Task A_used_link_stays_used_when_cancelled()
    {
        var s = Open();
        var (l, t) = Made(s);
        await Use(s, t, "one");
        var after = await s.Cancel(l.Id);
        Assert.NotNull(after!.Used);
        Assert.Null(after.Cancelled);
    }

    [Fact]
    public async Task A_failed_approval_does_not_spend_it()
    {
        var s = Open();
        var (_, t) = Made(s);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Use(s, t, "one", () => throw new InvalidOperationException()));
        Assert.Null(Assert.Single(s.All()).Used);
        Assert.True(await Use(s, t, "two"));
    }

    [Fact]
    public async Task Good_and_failing_requests_together_sign_in_once_and_leave_it_used()
    {
        for (var round = 0; round < 20; round++)
        {
            var s = Open();
            var (l, t) = Made(s);
            var approved = 0;
            await Task.WhenAll(Enumerable.Range(0, 40).Select(i => Task.Run(async () =>
            {
                try
                {
                    await Use(s, t, "s" + i, async () =>
                    {
                        await Task.Yield();
                        if (i % 2 == 0) throw new InvalidOperationException();
                        Interlocked.Increment(ref approved);
                    });
                }
                catch (InvalidOperationException)
                {
                }
            })));
            Assert.Equal(1, approved);
            Assert.NotNull(s.All().Single(x => x.Id == l.Id).Used);
        }
    }

    [Fact]
    public async Task One_waiting_link_holds_up_no_other_and_the_account_is_looked_at_after_the_wait()
    {
        var s = Open();
        var (l, t) = Made(s);
        var (_, u) = Made(s);
        var gate = new TaskCompletionSource();
        var first = Use(s, t, "one", () => gate.Task);
        var looked = false;
        var second = s.Use(t, "two", _ => { looked = true; return ("Phone", () => Task.CompletedTask); });
        var same = Use(s, t, "one");
        var cancel = s.Cancel(l.Id);
        Assert.True(await Use(s, u, "three"));
        await Task.Delay(50);
        Assert.False(looked || second.IsCompleted || same.IsCompleted || cancel.IsCompleted);
        gate.SetException(new InvalidOperationException());
        await Assert.ThrowsAsync<InvalidOperationException>(() => first);
        await Task.WhenAll(second, same, cancel);
        Assert.Equal(1, (second.Result ? 1 : 0) + (same.Result ? 1 : 0) + ((await cancel)!.Cancelled is null ? 0 : 1));
    }

    [Fact]
    public async Task A_refusal_while_looking_spends_nothing()
    {
        var s = Open();
        var (_, t) = Made(s);
        await Assert.ThrowsAsync<InvalidOperationException>(() => s.Use(t, "one", _ => throw new InvalidOperationException()));
        Assert.True(await Use(s, t, "two"));
    }

    [Fact]
    public void Old_ones_leave_the_list_and_open_ones_have_a_limit()
    {
        var s = Open();
        Made(s);
        _clock.Now += TimeSpan.FromDays(32);
        for (var i = 0; i < LinkStore.MaxOpen; i++) Made(s);
        Assert.Equal(LinkStore.MaxOpen, s.All().Count);
        Assert.Null(s.Make(Anna, TimeSpan.FromHours(1)));
    }

    [Fact]
    public async Task A_broken_file_is_not_taken_for_an_empty_one()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(File_, "{");
        var s = Open();
        Assert.Contains("links.json", s.Trouble);
        Assert.Throws<LinkFileException>(() => s.All());
        await Assert.ThrowsAsync<LinkFileException>(() => Use(s, "x", "y"));
        Assert.Throws<LinkFileException>(() => Made(s));
        Assert.Equal("{", File.ReadAllText(File_));
    }

    [Fact]
    public async Task What_cannot_be_saved_did_not_happen()
    {
        var s = Open();
        var (_, t) = Made(s);
        Directory.CreateDirectory(File_ + ".new"); // the next save fails
        var approved = false;
        await Assert.ThrowsAsync<LinkFileException>(() => Use(s, t, "one", () => Task.FromResult(approved = true)));
        Assert.False(approved);
        Directory.Delete(File_ + ".new");
        Assert.True(await Use(s, t, "two"));
    }

    [Fact]
    public void Only_the_server_may_read_the_file()
    {
        Made(Open());
        if (!OperatingSystem.IsWindows()) Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(File_));
    }
}

public sealed class JoinAddressTests
{
    [Theory]
    [InlineData("https://media.example.org/", "https://media.example.org")]
    [InlineData("https://media.example.org:8920/jellyfin/", "https://media.example.org:8920/jellyfin")]
    [InlineData("http://192.168.1.20:8096", "http://192.168.1.20:8096")]
    [InlineData("http://172.31.0.1", "http://172.31.0.1")]
    [InlineData("http://tower.local:8096", "http://tower.local:8096")]
    [InlineData("http://tower:8096", null)]
    [InlineData("http://tower.lan:8096", null)]
    [InlineData("http://media.example.org", null)]
    [InlineData("http://172.32.0.1", null)]
    [InlineData("http://192.168.1.20.example.org", null)]
    [InlineData("https://a:b@media.example.org", null)]
    [InlineData("https://media.example.org/?api_key=1", null)]
    [InlineData("https://media.example.org/#x", null)]
    [InlineData("file:///etc/passwd", null)]
    [InlineData("", null)]
    public void Server(string raw, string? expected) => Assert.Equal(expected, JoinAddress.Server(raw));

    [Fact]
    public void The_link()
    {
        var link = JoinAddress.Link("https://go.example/", "abc", "Smith's Family / Home", "https://media.example.org", new string('t', 22));
        Assert.Equal("https://go.example/#/join/1/j/abc/Smith%27s%20Family%20%2F%20Home/https%3A%2F%2Fmedia.example.org/tttttttttttttttttttttt", link);
        Assert.Contains("/-/", JoinAddress.Link("https://go.example/", "abc", new string('ü', 60), "https://media.example.org", new string('t', 22)));
        Assert.Null(JoinAddress.Link("https://go.example/", "abc", "x", "https://media.example.org/" + new string('a', 400), new string('t', 22)));
        Assert.Null(JoinAddress.Page("http://go.example/"));
        Assert.Null(JoinAddress.Page("https://go.example/?a=1"));
    }
}
