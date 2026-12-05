using System.Text.Json;
using Jellyfin.Plugin.LomboShelf.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.LomboShelf.Api;

/// <summary>
/// "Report a problem": a signed-in viewer flags a movie, series, season or episode; the server builds the message (the title
/// from the library, never from the browser) and posts it to the admin's webhook. Off (404) unless switched on; the webhook
/// address is a secret and is never sent to a browser or logged. See docs/design.md, Report a problem.
/// </summary>
[ApiController]
[Authorize]
[Route("LomboShelf")]
public class ReportController : ControllerBase
{
    private const int MaxBody = 4096;   // a 300-character note, even fully \u-escaped, fits
    private readonly IConfigSource _config;
    private readonly IItemAccess _items;
    private readonly IReportSender _sender;
    private readonly ReportGuard _guard;

    public ReportController(IConfigSource config, IItemAccess items, IReportSender sender, ReportGuard guard)
    {
        _config = config;
        _items = items;
        _sender = sender;
        _guard = guard;
    }

    [HttpPost("report")]
    public async Task<IActionResult> Report(CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        var c = _config.Current;
        if (!c.ReportEnabled)
        {
            return NotFound();
        }

        var v = User.FindFirst("Jellyfin-UserId")?.Value;
        if (!Guid.TryParse(v, out var caller) || caller == Guid.Empty)
        {
            return Unauthorized();
        }

        if (string.IsNullOrWhiteSpace(c.ReportWebhookUrl))
        {
            return Fail(503, "reports are not set up on this server");
        }

        var body = await ReadBodyAsync(ct).ConfigureAwait(false);
        var key = ItemIds.Normalise(body?.ItemId);
        if (body is null || key is null || !Guid.TryParseExact(key, "N", out var itemId) || !ReportReasons.All.ContainsKey(body.Reason))
        {
            return Fail(400, "bad request");
        }

        // Unknown, hidden from this person and not a movie, series, season or episode all get the same answer.
        var item = _items.Describe(itemId, caller);
        if (item is null)
        {
            return Fail(404, "this title cannot be reported");
        }

        if (!_guard.TryEnter(caller, itemId, out var retry))
        {
            Response.Headers.RetryAfter = retry.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return Fail(429, "you reported this a moment ago; try again later");
        }

        var sent = false;
        try
        {
            var message = ReportText.Message(item, body.Reason, _items.UserName(caller), body.Note);
            sent = await _sender.SendAsync(c.ReportWebhookUrl, message, ct).ConfigureAwait(false);
        }
        finally
        {
            _guard.Exit(caller, itemId, sent);
        }

        return sent ? NoContent() : Fail(503, "could not send the report right now");
    }

    private sealed record Body(string ItemId, string Reason, string? Note);

    /// <summary>
    /// A JSON object of at most 4 KB with "itemId" and "reason" (strings) and optionally "note" (a string or null), and no
    /// other, missing or repeated key. Null for anything else.
    /// </summary>
    private async Task<Body?> ReadBodyAsync(CancellationToken ct)
    {
        try
        {
            var buffer = new byte[MaxBody + 1];
            var total = 0;
            int n;
            while (total < buffer.Length && (n = await Request.Body.ReadAsync(buffer.AsMemory(total, buffer.Length - total), ct).ConfigureAwait(false)) > 0)
            {
                total += n;
            }

            if (total > MaxBody)
            {
                return null;
            }

            using var doc = JsonDocument.Parse(buffer.AsMemory(0, total));
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            string? id = null, reason = null, note = null;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                if (!seen.Add(p.Name))
                {
                    return null;
                }

                switch (p.Name)
                {
                    case "itemId" when p.Value.ValueKind == JsonValueKind.String:
                        id = p.Value.GetString();
                        break;
                    case "reason" when p.Value.ValueKind == JsonValueKind.String:
                        reason = p.Value.GetString();
                        break;
                    case "note" when p.Value.ValueKind == JsonValueKind.String:
                        note = p.Value.GetString();
                        break;
                    case "note" when p.Value.ValueKind == JsonValueKind.Null:
                        break;
                    default:
                        return null;
                }
            }

            return id is null || reason is null ? null : new Body(id, reason, note);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or IOException)
        {
            return null;
        }
    }

    private static ContentResult Fail(int status, string message) =>
        new() { StatusCode = status, ContentType = "application/json", Content = JsonSerializer.Serialize(new Dictionary<string, object?> { ["ok"] = false, ["message"] = message }) };
}
