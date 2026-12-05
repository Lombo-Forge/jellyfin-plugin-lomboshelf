using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.LomboShelf.Services;

/// <summary>What the report message needs to know about an item, read on the server for the verified caller.</summary>
public sealed record ReportItem(string Type, string? Name, string? SeriesName, int? IndexNumber, int? ParentIndexNumber, int? ProductionYear);

/// <summary>The fixed reasons a viewer can pick, and the text the admin sees for each.</summary>
public static class ReportReasons
{
    public static readonly IReadOnlyDictionary<string, string> All = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["audio"] = "Wrong audio language",
        ["sync"] = "Audio out of sync",
        ["subs"] = "No subtitles, or wrong ones",
        ["buffering"] = "Buffering or won't play",
        ["version"] = "Wrong version or bad quality",
        ["other"] = "Something else"
    };
}

/// <summary>Pure text helpers: cleaning user text, stopping Discord pings, the title label and the message.</summary>
public static class ReportText
{
    public const int NoteMax = 300;
    public const int TitleMax = 200;
    public const int NameMax = 60;

    /// <summary>One line of plain text: control characters (and lone surrogates) out, whitespace folded, trimmed, cut to <paramref name="limit"/>.</summary>
    public static string Clean(string? text, int limit)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(Math.Min(text.Length, limit + 1));
        var space = false;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            var pair = char.IsHighSurrogate(ch) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]);
            if (char.IsControl(ch) || char.IsWhiteSpace(ch) || (char.IsSurrogate(ch) && !pair))
            {
                space = sb.Length > 0;
                continue;
            }

            var add = pair ? 2 : 1;
            if (sb.Length + (space ? 1 : 0) + add > limit)
            {
                break;
            }

            if (space)
            {
                sb.Append(' ');
                space = false;
            }

            sb.Append(ch);
            if (pair)
            {
                sb.Append(text[++i]);
            }
        }

        return sb.ToString();
    }

    /// <summary>Stops Discord (and Slack) turning @everyone, @here, &lt;@id&gt;, &lt;#id&gt; or &lt;@&amp;id&gt; in the text into a ping or a link.</summary>
    public static string Defang(string text) => text.Replace("@", "@\u200b", StringComparison.Ordinal).Replace("<", "<\u200b", StringComparison.Ordinal);

    /// <summary>'The Show S02E05' / 'The Show S02' / 'Movie (2020)' / 'The Show', from the library, never from the browser.</summary>
    public static string Label(ReportItem item)
    {
        var series = Clean(item.SeriesName, TitleMax);
        var own = Clean(item.Name, TitleMax);
        var name = series.Length > 0 ? series : own.Length > 0 ? own : "Unknown";
        var label = item.Type switch
        {
            "Episode" => string.Create(CultureInfo.InvariantCulture, $"{name} S{item.ParentIndexNumber ?? 0:00}E{item.IndexNumber ?? 0:00}"),
            "Season" when item.IndexNumber is > 0 => string.Create(CultureInfo.InvariantCulture, $"{name} S{item.IndexNumber:00}"),
            "Season" => series.Length > 0 && own.Length > 0 ? $"{series} {own}" : name,
            // A movie without fetched metadata keeps its folder name, which often already ends in "(2020)".
            "Movie" when item.ProductionYear is > 0 && !name.EndsWith(string.Create(CultureInfo.InvariantCulture, $"({item.ProductionYear})"), StringComparison.Ordinal) => string.Create(CultureInfo.InvariantCulture, $"{name} ({item.ProductionYear})"),
            _ => name
        };
        return Clean(label, TitleMax);
    }

    /// <summary>The webhook message. Every piece of text in it is cleaned and defanged here.</summary>
    public static string Message(ReportItem item, string reason, string? userName, string? note)
    {
        var who = Clean(userName, NameMax);
        var text = "**Problem reported:** " + Defang(Label(item)) + ": " + ReportReasons.All[reason] + ". From "
            + Defang(who.Length > 0 ? who : "a viewer") + ".";
        var n = Clean(note, NoteMax);
        return n.Length > 0 ? text + "\n> " + Defang(n) : text;
    }
}

public interface IReportSender
{
    /// <summary>True when the webhook took the message (any 2xx).</summary>
    Task<bool> SendAsync(string webhookUrl, string message, CancellationToken ct);
}

/// <summary>Posts {"content": message, "text": message} (Discord and Slack-style) to the admin's webhook. The URL is never logged.</summary>
public sealed class WebhookSender : IReportSender
{
    private readonly HttpClient _http;
    private readonly ILogger<WebhookSender>? _log;

    public WebhookSender(ILogger<WebhookSender>? log = null)
        : this(new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }), log)
    {
    }

    /// <summary>For tests: the caller supplies the handler (no network).</summary>
    public WebhookSender(HttpClient http, ILogger<WebhookSender>? log = null)
    {
        _http = http;
        _http.Timeout = TimeSpan.FromSeconds(10);
        _log = log;
    }

    public async Task<bool> SendAsync(string webhookUrl, string message, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, webhookUrl);
            // Discord refuses requests without a User-Agent.
            req.Headers.UserAgent.Add(new ProductInfoHeaderValue("LomboShelf", Plugin.Instance?.Version?.ToString() ?? "1"));
            req.Content = new StringContent(JsonSerializer.Serialize(new Dictionary<string, string> { ["content"] = message, ["text"] = message }), Encoding.UTF8);
            req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            var ok = (int)resp.StatusCode is >= 200 and < 300;
            if (!ok)
            {
                _log?.LogWarning("A problem report was not accepted by the webhook (HTTP {Status}).", (int)resp.StatusCode);
            }

            return ok;
        }
        catch (Exception ex)
        {
            // Only the exception type: its message can hold the webhook address, which is a secret.
            _log?.LogWarning("A problem report could not be sent ({Type}).", ex.GetType().Name);
            return false;
        }
    }
}

/// <summary>
/// Keeps the webhook from being used to spam: one report per person per item per 10 minutes, at most 5 per person per hour,
/// and one send in flight at a time. A send that fails gives the person their turn back.
/// </summary>
public sealed class ReportGuard
{
    public static readonly TimeSpan ItemCooldown = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan Hour = TimeSpan.FromHours(1);
    public const int PerHour = 5;

    private readonly Func<DateTimeOffset> _now;
    private readonly object _lock = new();
    private readonly Dictionary<(Guid User, Guid Item), DateTimeOffset> _items = new();
    private readonly Dictionary<Guid, List<DateTimeOffset>> _users = new();
    private readonly SemaphoreSlim _gate = new(1, 1);

    public ReportGuard() : this(() => DateTimeOffset.UtcNow)
    {
    }

    public ReportGuard(Func<DateTimeOffset> now) => _now = now;

    /// <summary>True when the caller may send (and must call <see cref="Exit"/>). Otherwise <paramref name="retryAfter"/> is the seconds to wait.</summary>
    public bool TryEnter(Guid user, Guid item, out int retryAfter)
    {
        var now = _now();
        lock (_lock)
        {
            Prune(now);
            if (_items.TryGetValue((user, item), out var at))
            {
                retryAfter = Seconds(ItemCooldown - (now - at));
                return false;
            }

            if (_users.TryGetValue(user, out var times) && times.Count >= PerHour)
            {
                retryAfter = Seconds(Hour - (now - times[0]));
                return false;
            }

            if (!_gate.Wait(0))
            {
                retryAfter = 2;
                return false;
            }

            _items[(user, item)] = now;
            if (times is null)
            {
                _users[user] = times = new List<DateTimeOffset>();
            }

            times.Add(now);
            retryAfter = 0;
            return true;
        }
    }

    /// <summary>Ends a send. When it failed, the person's report does not count against them.</summary>
    public void Exit(Guid user, Guid item, bool sent)
    {
        if (!sent)
        {
            lock (_lock)
            {
                if (_items.Remove((user, item), out var at) && _users.TryGetValue(user, out var times))
                {
                    times.Remove(at);
                }
            }
        }

        _gate.Release();
    }

    private void Prune(DateTimeOffset now)
    {
        foreach (var key in _items.Where(kv => now - kv.Value >= ItemCooldown).Select(kv => kv.Key).ToList())
        {
            _items.Remove(key);
        }

        foreach (var (user, times) in _users.ToList())
        {
            times.RemoveAll(t => now - t >= Hour);
            if (times.Count == 0)
            {
                _users.Remove(user);
            }
        }
    }

    private static int Seconds(TimeSpan left) => Math.Max(1, (int)Math.Ceiling(left.TotalSeconds));
}
