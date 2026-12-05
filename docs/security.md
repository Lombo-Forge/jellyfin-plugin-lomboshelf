# Security notes

Short notes on the parts of the plugin that handle a secret, call another service or read a file. The design and the
reasons are in [design.md](design.md#storage-tags-and-the-keep-button).

## Travel card (Visa) and keep button (Farewell)

Both are off by default. Each holds one token on the server and calls one other app; the browser never sees either.

**What it trusts**

- Jellyfin's own sign-in. The person a travel request is for is the `Jellyfin-UserId` claim of the verified request. Nothing
  in the request body can name a person: the body is exactly `{"days": N}` and any other key, a second key or a repeated
  key is refused with 400.
- The address and token an administrator saves in the plugin's settings (administrators only). The address must be
  `http://` or `https://` plus host and port, with no user name, path, query or fragment. The plugin sends the token only
  in the `Authorization` header of the one request to that address.
- Farewell's `by` (only when the admin turns on `KeepSendsName`): the Jellyfin user name of the same verified caller, looked
  up on the server from the `Jellyfin-UserId` claim, never from the request body. It is cleaned and cut to Farewell's rule (1 to
  60 printable characters, no space at either end); if the lookup fails or nothing valid is left, the request is a 502 and
  Farewell is not called. Farewell trusts the plugin's token and records the name as given: it is only as true as this plugin.
  Turn it on only with LomboFarewell 0.3.0 or newer; older versions refuse the extra key.
- Visa's and Farewell's answers only as far as the plugin reads them: a status, a short message (cut to 200 printable
  characters and shown as text) and, for the travel status, three numbers in an exact shape. Anything else is treated as
  "no answer".

**What it refuses**

- Any use while the feature is off, or while its address or token is missing: 404.
- A request without a verified user id: 401.
- A bad body, days below 1 or above 1000 (Visa applies the real limit and its own refusals, such as administrator
  accounts, an open window and the cool-down; the plugin passes its plain message through): 400 or 422.
- More than one request per person per 10 seconds, and more than one in flight: 429 with `Retry-After`. Travel and keep
  have separate counters.
- Redirects from the other app are not followed; a reply over 64 KB, a timeout of more than 10 seconds or any exception
  becomes 502 with the fixed text "could not complete the request": no address, no token, no detail.

**What it never logs or returns**

- The token is never written to the log, never put in a URL, never returned by any route (the settings route returns it
  blank plus a "token is saved" flag, and a blank token on save keeps the stored one), never put in
  `window.LomboShelfConfig` or `index.html`.
- The user name sent as `by` is in no answer to the browser, no log line and not in `window.LomboShelfConfig`. It does
  reach Farewell, which stores it (state file, keep history, `leaving.json`) by design.
- Log lines say only that a request did not complete and, for an exception, its type name. They hold no address, user id,
  token or reply text.
- File paths (`tiers.json`, `leaving.json`) and the other app's address stay on the server too.

**What still holds**

- The token sits in the plugin's XML settings file like every plugin setting: anyone who can read Jellyfin's config folder
  can read it. Use a token that only grants what the card needs.
- Any signed-in person can open a travel window for themselves, within Visa's own rules; Visa is the authority on limits.
- Plain `http://` to another machine sends the token unencrypted. Use `https://` or keep both apps on the same host or a
  private network.

## Report a problem (webhook)

Off by default. The server holds one secret, the webhook address (a Discord or Slack webhook URL carries its own key), and
posts to it; the browser never sees it.

**What it trusts**

- Jellyfin's own sign-in: the person is the `Jellyfin-UserId` claim, and their name in the message is looked up on the server.
- The library: the title in the message is built on the server from the item id, for that person, and only for a movie,
  series, season or episode they can see. The browser sends an id, a reason code and a note, never a title or a name.
- The address the administrator saves (administrators only): `http://` or `https://`, a host, any path and query, no user
  name, spaces or fragment.

**What it refuses**

- Any use while the feature is off: 404. No webhook stored: 503. No verified user: 401.
- A body that is not exactly `itemId`, `reason` and an optional `note` (any other or repeated key, a wrong type, over 4 KB),
  or a reason outside the six codes: 400. An unknown, hidden or other kind of item: 404, the same answer for each.
- More than one report per person per title per 10 minutes, more than 5 per person per hour, or a second send while one is
  in flight: 429 with `Retry-After`.
- Redirects from the webhook are not followed; a timeout of more than 10 seconds, an error status or an exception becomes 503
  with a fixed text.

**What it cleans**

- The note, the title and the person's name are each cut to one line of plain text (control characters out, whitespace
  folded, at most 300, 200 and 60 characters), then defanged: a zero-width space after every `@` and `<`, so `@everyone`,
  `@here`, `<@id>`, `<#id>` and `<@&id>` cannot ping anyone. Markdown such as `**bold**` in a note is left as typed: it can
  change how the message looks in the channel, not who is told.

**What it never logs or returns**

- The webhook address is never logged, never put in an answer (the settings route returns it blank plus a "webhook is saved"
  flag, and a blank save keeps the stored one), never put in `window.LomboShelfConfig` or `index.html`, and never repeated
  in a settings error. Log lines say only that a report was not accepted (with the HTTP status) or not sent (with the exception
  type name).

**What still holds**

- Like the tokens, the address sits in the plugin's XML settings file. Anyone who can read Jellyfin's config folder can post
  to that webhook.
- Any signed-in person can send up to 5 reports an hour; with many accounts that is still many messages. Use a channel that
  is only for reports.
- Plain `http://` to another machine sends the message (and the address's key) unencrypted.

## Known limits

The routes for keep, travel, report and `KeepSendsName` are covered by unit tests and by the real-Jellyfin harness
(`test/real-jellyfin/run.sh`, 128 checks), which proves among other things that no answer holds a token, a path, a
webhook key or a user name. They have been called only against stand-in services, not a real LomboFarewell, LomboVisa,
LomboTier, Discord or Slack. See the README's "Known limits".
