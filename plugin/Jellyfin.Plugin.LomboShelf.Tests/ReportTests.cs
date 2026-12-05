using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Jellyfin.Plugin.LomboShelf.Api;
using Jellyfin.Plugin.LomboShelf.Configuration;
using Jellyfin.Plugin.LomboShelf.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Jellyfin.Plugin.LomboShelf.Tests;

internal sealed class FakeSender : IReportSender
{
    public bool Result { get; set; } = true;
    public List<(string Url, string Message)> Sent { get; } = new();

    public Task<bool> SendAsync(string webhookUrl, string message, CancellationToken ct)
    {
        Sent.Add((webhookUrl, message));
        return Task.FromResult(Result);
    }
}

public class ReportTests
{
    private const string Hook = "https://hooks.example.com/api/webhooks/1/secret-hook-key";
    private static readonly Guid Ep = Guid.Parse("0123456789abcdef0123456789abcdef");
    private static readonly Guid Film = Guid.Parse("fedcba9876543210fedcba9876543210");
    private static readonly Guid User1 = Guid.Parse("11111111111111111111111111111111");
    private static readonly Guid User2 = Guid.Parse("22222222222222222222222222222222");

    private readonly FakeConfig _cfg = new() { Current = new PluginConfiguration { ReportEnabled = true, ReportWebhookUrl = Hook } };
    private readonly FakeItems _items = new();
    private readonly FakeSender _sender = new();
    private readonly ReportGuard _guard;
    private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public ReportTests()
    {
        _guard = new ReportGuard(() => _now);
        _items.Reportable[Ep] = new ReportItem("Episode", "Pilot", "The Show", 5, 2, null);
        _items.Reportable[Film] = new ReportItem("Movie", "Heat", null, null, null, 1995);
        _items.Names[User1] = "Sam";
    }

    private static string Body(Guid id, string reason = "audio", string? note = null) =>
        JsonSerializer.Serialize(new Dictionary<string, object?> { ["itemId"] = id.ToString("N"), ["reason"] = reason, ["note"] = note });

    private async Task<(int Status, string Text, ReportController C)> Post(string body, Guid? user = null, bool signedIn = true)
    {
        var http = new DefaultHttpContext();
        if (signedIn)
        {
            http.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("Jellyfin-UserId", (user ?? User1).ToString("N")) }, "test"));
        }

        http.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        var c = new ReportController(_cfg, _items, _sender, _guard) { ControllerContext = new ControllerContext { HttpContext = http } };
        var r = await c.Report(CancellationToken.None);
        return r switch
        {
            ContentResult x => (x.StatusCode ?? 0, x.Content ?? string.Empty, c),
            StatusCodeResult x => (x.StatusCode, string.Empty, c),
            _ => throw new InvalidOperationException(r.GetType().Name)
        };
    }

    // ---------- text ----------

    [Theory]
    [InlineData("hi @here <@123>\n\nline two", "hi @here <@123> line two")]
    [InlineData("  a\tb\u0000c\u007f\u0085d  ", "a b c d")]
    [InlineData("a\u2028b\u00a0c", "a b c")]
    [InlineData("Zo\u00eb \U0001F600", "Zo\u00eb \U0001F600")]
    [InlineData("   ", "")]
    [InlineData(null, "")]
    public void Clean_IsOneLineOfPlainText(string? input, string expected) => Assert.Equal(expected, ReportText.Clean(input, 300));

    [Fact]
    public void Clean_CutsToTheLimitWithoutSplittingAPairOrEndingInASpace()
    {
        Assert.Equal(300, ReportText.Clean(new string('x', 1000), 300).Length);
        Assert.Equal(new string('x', 9), ReportText.Clean(new string('x', 9) + " yy", 10));
        Assert.Equal("x", ReportText.Clean("x\U0001F600", 2));
        Assert.Equal("x y", ReportText.Clean("x\ud800y", 300));   // a lone surrogate (not as InlineData: it would not survive)
    }

    [Theory]
    [InlineData("@everyone")]
    [InlineData("@here")]
    [InlineData("<@123456>")]
    [InlineData("<#123456>")]
    [InlineData("<@&123456>")]
    [InlineData("<!channel>")]
    public void Defang_StopsEveryPing(string ping)
    {
        var d = ReportText.Defang("look " + ping);
        Assert.DoesNotContain(ping, d, StringComparison.Ordinal);
        Assert.Equal("look " + ping, d.Replace("\u200b", string.Empty));
    }

    [Theory]
    [InlineData("Episode", "Pilot", "The Show", 5, 2, null, "The Show S02E05")]
    [InlineData("Episode", "Pilot", null, null, null, null, "Pilot S00E00")]
    [InlineData("Season", "Season 2", "The Show", 2, null, null, "The Show S02")]
    [InlineData("Season", "Specials", "The Show", 0, null, null, "The Show Specials")]
    [InlineData("Movie", "Heat", null, null, null, 1995, "Heat (1995)")]
    [InlineData("Movie", "Heat", null, null, null, null, "Heat")]
    [InlineData("Movie", "Heat (1995)", null, null, null, 1995, "Heat (1995)")]   // a folder name with no fetched metadata (seen in a real Jellyfin)
    [InlineData("Series", "The Show", null, null, null, null, "The Show")]
    [InlineData("Movie", "  ", null, null, null, null, "Unknown")]
    [InlineData("Movie", "Bad\nName", null, null, null, 2020, "Bad Name (2020)")]
    public void Label_IsBuiltFromTheLibrary(string type, string? name, string? series, int? index, int? parent, int? year, string expected) =>
        Assert.Equal(expected, ReportText.Label(new ReportItem(type, name, series, index, parent, year)));

    [Fact]
    public void Message_HasTitleReasonPersonAndNote_AllDefanged()
    {
        var m = ReportText.Message(new ReportItem("Movie", "@everyone (Live)", null, null, null, 2020), "sync", "<@1>", "hi @here\nsecond line");
        Assert.Equal("**Problem reported:** @\u200beveryone (Live) (2020): Audio out of sync. From <\u200b@\u200b1>.\n> hi @\u200bhere second line", m);
        Assert.Equal("**Problem reported:** Heat (1995): Something else. From a viewer.",
            ReportText.Message(new ReportItem("Movie", "Heat", null, null, null, 1995), "other", null, "  "));
    }

    [Fact]
    public void Reasons_AreTheSixFixedCodes() =>
        Assert.Equal(new[] { "audio", "buffering", "other", "subs", "sync", "version" }, ReportReasons.All.Keys.OrderBy(k => k, StringComparer.Ordinal));

    // ---------- the route ----------

    [Fact]
    public async Task Report_HappyPath_Is204AndSendsTheServerBuiltMessage()
    {
        var (status, text, c) = await Post(Body(Ep, "audio", "It is in French @everyone"));
        Assert.Equal(204, status);
        Assert.Equal(string.Empty, text);
        Assert.Equal("no-store", c.Response.Headers.CacheControl.ToString());
        var (url, message) = Assert.Single(_sender.Sent);
        Assert.Equal(Hook, url);
        Assert.Equal("**Problem reported:** The Show S02E05: Wrong audio language. From Sam.\n> It is in French @\u200beveryone", message);
    }

    [Fact]
    public async Task Report_AcceptsADashedIdAndAMissingOrNullNote()
    {
        Assert.Equal(204, (await Post("{\"itemId\":\"" + Ep.ToString("D") + "\",\"reason\":\"subs\"}")).Status);
        Assert.Equal(204, (await Post("{\"itemId\":\"" + Film.ToString("N") + "\",\"reason\":\"sync\",\"note\":null}")).Status);
        Assert.Equal(2, _sender.Sent.Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"itemId\":\"0123456789abcdef0123456789abcdef\"}")]
    [InlineData("{\"reason\":\"audio\"}")]
    [InlineData("{\"itemId\":\"0123456789abcdef0123456789abcdef\",\"reason\":\"loud\"}")]
    [InlineData("{\"itemId\":\"0123456789abcdef0123456789abcdef\",\"reason\":\"AUDIO\"}")]
    [InlineData("{\"itemId\":\"0123456789abcdef0123456789abcdef\",\"reason\":5}")]
    [InlineData("{\"itemId\":\"zz\",\"reason\":\"audio\"}")]
    [InlineData("{\"itemId\":5,\"reason\":\"audio\"}")]
    [InlineData("{\"itemId\":\"0123456789abcdef0123456789abcdef\",\"reason\":\"audio\",\"note\":5}")]
    [InlineData("{\"itemId\":\"0123456789abcdef0123456789abcdef\",\"reason\":\"audio\",\"title\":\"Fake Title\"}")]
    [InlineData("{\"itemId\":\"0123456789abcdef0123456789abcdef\",\"reason\":\"audio\",\"reason\":\"sync\"}")]
    public async Task Report_BadBodyIs400AndNothingIsSent(string body)
    {
        Assert.Equal(400, (await Post(body)).Status);
        Assert.Empty(_sender.Sent);
    }

    [Fact]
    public async Task Report_OversizeBodyIs400_ALongNoteIsCut()
    {
        Assert.Equal(400, (await Post(Body(Ep, "other", new string('a', 5000)))).Status);
        Assert.Equal(204, (await Post(Body(Ep, "other", new string('a', 1000)))).Status);
        Assert.EndsWith("> " + new string('a', 300), _sender.Sent[0].Message);
    }

    [Fact]
    public async Task Report_UnknownOrHiddenItemIs404()
    {
        Assert.Equal(404, (await Post(Body(Guid.NewGuid()))).Status);
        _items.HiddenFrom.Add((Ep, User1));
        Assert.Equal(404, (await Post(Body(Ep))).Status);
        Assert.Equal(204, (await Post(Body(Ep), User2)).Status);   // another person who can see it
        Assert.Single(_sender.Sent);
    }

    [Fact]
    public async Task Report_OffIs404_NoWebhookIs503_NotSignedInIs401()
    {
        _cfg.Current = new PluginConfiguration();
        Assert.Equal(404, (await Post(Body(Ep))).Status);
        _cfg.Current = new PluginConfiguration { ReportEnabled = true };   // hand-edited settings: on, no webhook
        var (status, text, _) = await Post(Body(Ep));
        Assert.Equal(503, status);
        Assert.Equal("{\"ok\":false,\"message\":\"reports are not set up on this server\"}", text);
        _cfg.Current = new PluginConfiguration { ReportEnabled = true, ReportWebhookUrl = Hook };
        Assert.Equal(401, (await Post(Body(Ep), signedIn: false)).Status);
        Assert.Empty(_sender.Sent);
    }

    [Fact]
    public async Task Report_AFailedSendIs503WithNoDetail_AndDoesNotUseUpTheTurn()
    {
        _sender.Result = false;
        var (status, text, _) = await Post(Body(Ep));
        Assert.Equal(503, status);
        Assert.Equal("{\"ok\":false,\"message\":\"could not send the report right now\"}", text);
        Assert.DoesNotContain("hooks.example", text);
        _sender.Result = true;
        Assert.Equal(204, (await Post(Body(Ep))).Status);
    }

    [Fact]
    public async Task Report_OnePerItemPerPersonPerTenMinutes()
    {
        Assert.Equal(204, (await Post(Body(Ep))).Status);
        _now += TimeSpan.FromMinutes(4);
        var (status, _, c) = await Post(Body(Ep, "sync"));   // another reason, same title: still held
        Assert.Equal(429, status);
        Assert.Equal("360", c.Response.Headers.RetryAfter.ToString());
        Assert.Equal(204, (await Post(Body(Film))).Status);          // another title is fine
        Assert.Equal(204, (await Post(Body(Ep), User2)).Status);     // another person is fine
        _now += TimeSpan.FromMinutes(6);
        Assert.Equal(204, (await Post(Body(Ep))).Status);
        Assert.Equal(4, _sender.Sent.Count);
    }

    [Fact]
    public async Task Report_AtMostFivePerPersonPerHour()
    {
        for (var i = 0; i < ReportGuard.PerHour; i++)
        {
            var id = Guid.NewGuid();
            _items.Reportable[id] = new ReportItem("Movie", "M" + i, null, null, null, 2000);
            Assert.Equal(204, (await Post(Body(id))).Status);
            _now += TimeSpan.FromMinutes(1);
        }

        var (status, _, c) = await Post(Body(Film));
        Assert.Equal(429, status);
        Assert.Equal("3300", c.Response.Headers.RetryAfter.ToString());   // the oldest of the five was 55 minutes ago
        Assert.Equal(204, (await Post(Body(Film), User2)).Status);
        _now += TimeSpan.FromMinutes(55);
        Assert.Equal(204, (await Post(Body(Film))).Status);
    }

    [Fact]
    public void Guard_OnlyOneSendInFlight()
    {
        var g = new ReportGuard(() => _now);
        Assert.True(g.TryEnter(User1, Ep, out _));
        Assert.False(g.TryEnter(User2, Film, out var retry));
        Assert.Equal(2, retry);
        g.Exit(User1, Ep, true);
        Assert.True(g.TryEnter(User2, Film, out _));
    }

    // ---------- the webhook ----------

    [Fact]
    public void Webhook_IsOffByDefault_AndNeedsTheAddressToBeOn()
    {
        Assert.False(new PluginConfiguration().ReportEnabled);
        Assert.False(FeatureGate.Report(new PluginConfiguration()));
        Assert.False(FeatureGate.Report(new PluginConfiguration { ReportEnabled = true }));
        Assert.True(FeatureGate.Report(new PluginConfiguration { ReportEnabled = true, ReportWebhookUrl = Hook }));
        Assert.Contains(ConfigSanitizer.Sanitize(new PluginConfiguration { ReportEnabled = true }), e => e.Contains("webhook address"));
        Assert.Empty(ConfigSanitizer.Sanitize(new PluginConfiguration { ReportEnabled = true, ReportWebhookUrl = Hook }));
    }

    [Theory]
    [InlineData("ftp://hooks.example.com/x")]
    [InlineData("hooks.example.com/x")]
    [InlineData("https://user:pw@hooks.example.com/x")]
    [InlineData("https://hooks.example.com/x#frag")]
    [InlineData("https://hooks.example.com/a b")]
    [InlineData("javascript:alert(1)")]
    public void Webhook_BadAddressesAreRefusedWithoutRepeatingThem(string url)
    {
        var errors = ConfigSanitizer.Sanitize(new PluginConfiguration { ReportWebhookUrl = url });
        var e = Assert.Single(errors);
        Assert.StartsWith("Report webhook", e);
        Assert.DoesNotContain("hooks.example", e);
    }

    [Fact]
    public void Webhook_IsNeverSentToABrowser_BlankKeeps_ClearClears()
    {
        var c = new PluginConfiguration { ReportEnabled = true, ReportWebhookUrl = Hook };
        var red = ConfigSanitizer.Redacted(c);
        Assert.Equal(string.Empty, red.ReportWebhookUrl);
        Assert.True(red.ReportWebhookUrlSet);
        Assert.DoesNotContain("secret-hook-key", JsonSerializer.Serialize(red));
        Assert.Equal(Hook, c.ReportWebhookUrl);
        Assert.False(ConfigSanitizer.Redacted(new PluginConfiguration()).ReportWebhookUrlSet);

        var json = IndexTransform.BuildConfigJson(c);
        Assert.DoesNotContain("hooks.example", json);
        using (var doc = JsonDocument.Parse(json))
        {
            Assert.True(doc.RootElement.GetProperty("features").GetProperty("report").GetBoolean());
        }

        Assert.Equal("old", ConfigSanitizer.MergeWebhook(new PluginConfiguration { ReportWebhookUrl = "  " }, "old"));
        Assert.Equal("new", ConfigSanitizer.MergeWebhook(new PluginConfiguration { ReportWebhookUrl = " new " }, "old"));
        Assert.Equal(string.Empty, ConfigSanitizer.MergeWebhook(new PluginConfiguration { ReportWebhookUrl = "new", ClearReportWebhookUrl = true }, "old"));
        Assert.Equal("tok", ConfigSanitizer.MergeToken(new PluginConfiguration { ClearReportWebhookUrl = true }, "tok"));

        var xml = new System.Xml.Serialization.XmlSerializer(typeof(PluginConfiguration));
        using var w = new StringWriter();
        xml.Serialize(w, new PluginConfiguration { ReportWebhookUrlSet = true, ClearReportWebhookUrl = true });
        Assert.DoesNotContain("ReportWebhookUrlSet", w.ToString());
        Assert.DoesNotContain("ClearReportWebhookUrl", w.ToString());
    }

    [Fact]
    public async Task Sender_PostsContentAndTextWithAUserAgent()
    {
        var h = new StubHandler { Respond = _ => new HttpResponseMessage(HttpStatusCode.NoContent) };
        Assert.True(await new WebhookSender(new HttpClient(h)).SendAsync(Hook, "hello", CancellationToken.None));
        Assert.Equal(HttpMethod.Post, h.Seen!.Method);
        Assert.Equal(Hook, h.Seen.RequestUri!.ToString());
        Assert.False(string.IsNullOrEmpty(h.Seen.Headers.UserAgent.ToString()));
        Assert.Equal("application/json", h.Seen.Content!.Headers.ContentType!.MediaType);
        Assert.Equal("{\"content\":\"hello\",\"text\":\"hello\"}", h.SeenBody);
    }

    [Fact]
    public async Task Sender_ErrorsRedirectsAndExceptionsAreFalse()
    {
        var h = new StubHandler { Respond = _ => new HttpResponseMessage(HttpStatusCode.Found) };
        var s = new WebhookSender(new HttpClient(h));
        Assert.False(await s.SendAsync(Hook, "x", CancellationToken.None));
        h.Respond = _ => new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        Assert.False(await s.SendAsync(Hook, "x", CancellationToken.None));
        h.Respond = _ => throw new HttpRequestException("boom " + Hook);
        Assert.False(await s.SendAsync(Hook, "x", CancellationToken.None));
        h.Respond = _ => new HttpResponseMessage(HttpStatusCode.OK);
        Assert.True(await s.SendAsync(Hook, "x", CancellationToken.None));
    }
}
