<p align="center"><img src="assets/banner.svg" alt="LomboShelf" width="100%"></p>

<p align="center">
  <a href="LICENSE"><img alt="License: GPL-3.0" src="https://img.shields.io/github/license/Lombo-Forge/jellyfin-plugin-lomboshelf"></a>
  <a href="https://github.com/Lombo-Forge/jellyfin-plugin-lomboshelf/actions/workflows/ci.yml"><img alt="CI" src="https://img.shields.io/github/actions/workflow/status/Lombo-Forge/jellyfin-plugin-lomboshelf/ci.yml?branch=main&label=CI"></a>
  <a href="https://github.com/Lombo-Forge/jellyfin-plugin-lomboshelf/releases"><img alt="Release" src="https://img.shields.io/github/v/release/Lombo-Forge/jellyfin-plugin-lomboshelf?include_prereleases"></a>
  <img alt="Jellyfin 12.x" src="https://img.shields.io/badge/Jellyfin-12.x-blue">
  <img alt="Status: early" src="https://img.shields.io/badge/status-early%2C%20throwaway%20tests%20only-orange">
  <a href="https://ko-fi.com/datlombardo"><img alt="Support on Ko-fi" src="https://img.shields.io/badge/Ko--fi-support-FF5E5B?logo=ko-fi&logoColor=white"></a>
</p>

# LomboShelf

A streaming-style Home for Jellyfin's web client: a Resume card, Keep watching, New this week, one row per genre, genre
chips on the Movies and Shows pages, an optional next-season prompt, and a dark theme whose colours you set.

> **Status: early. Released as 0.3.0; it has only been tried against a throwaway Jellyfin, never on a real server.** The storage tags, keep button and travel card (new in 0.2.0) and the report button (new in 0.3.0) are off by default and have only run against stand-in services. The JavaScript and CSS in [`web/`](web) are tested in jsdom, and the C# plugin in [`plugin/`](plugin) has 294 unit tests. On 2026-11-21 it ran in a throwaway Jellyfin 12.4.0 with File Transformation 3.0.3.0: both plugins loaded, the registration worked, `index.html` carried the settings and the versioned `loader.js` tag, the asset and settings routes answered as designed (anonymous 401, normal user 403, admin 200, bad input 400), and headless Chromium showed the dark theme, a "New this week" row and a collection row on desktop and phone widths. Everything else is untested, see [what is not verified](#what-is-not-verified). On 2026-12-01 it was installed from the public plugin repository into a throwaway Jellyfin 12.4 (with File Transformation 3.0.3.0): Jellyfin accepted the 0.2.2.0 checksum, the plugin showed Active after a restart, the asset and settings routes answered as designed, and its settings page showed in headless Chromium at desktop and phone widths. It has not been tried on a real server; the steps are in [docs/design.md](docs/design.md).

## Contents

- [What you get](#what-you-get)
- [Try the web files by hand](#try-the-web-files-by-hand)
- [Install in a minute](#install-in-a-minute)
- [Settings](#settings)
- [What is not verified](#what-is-not-verified)
- [FAQ](#faq)
- [Go further](#go-further)
- [Contributing and licence](#contributing-and-licence)

## What you get

| Piece | What it does |
|---|---|
| Home shelf | Resume, Keep watching, New this week, genre rows. If it fails, Jellyfin's own rows come back. |
| Collection rows | Off by default. Name up to 5 Jellyfin collections (exact name, optional title and item count) and each becomes a Home row, for example a "Leaving soon" collection kept up to date by another tool. LomboShelf does not need that tool. A missing or empty collection shows nothing. |
| Genre browsing | Chips, sort and "Unwatched only" on Movies and Shows. |
| Next-season prompt | Off by default. Asks once whether to request the next season, through Seerr via Jellyfin Enhanced. |
| Header menu | Off by default. Reorder library links, fold some into a drop-down. |
| Storage tags | Off by default. A small SSD or HDD badge on a title's page, read from the `tiers.json` file LomboTier writes. Administrators only unless you change that. |
| Keep button | Off by default. "Leaving in N days" and a "Keep it longer" button for titles in the `leaving.json` file LomboFarewell writes; the server makes the keep call, so the browser never holds Farewell's token. |
| Travel card | Off by default. A small collapsed "Travelling?" card on Home where a signed-in person can allow sign-in from abroad for themselves, through LomboVisa's self-service API; the server makes the call, so the browser never holds Visa's token. |
| Report a problem | Off by default. A "Report a problem" button on movie, show, season and episode pages: a signed-in viewer picks what is wrong (wrong audio language, out of sync, subtitles, buffering, wrong version, other) and can add a short note; the server posts it to your webhook (Discord, or any service that takes a JSON `content` or `text` field). The webhook address never reaches a browser. |
| Theme | Dark, with colours as settings. Can be switched off. |

Made for the browser and the phone apps that embed Jellyfin's web client; real phones and tablets have [not been tried](#what-is-not-verified). Jellyfin's native apps ignore it.

## Try the web files by hand

On a **throwaway** Jellyfin 12.x, not your real one. Serve the `web/` folder from any static web server on your network, then
add this to the page (for example with a custom-JavaScript plugin you already trust), before the script tag:

```html
<script>window.LomboShelfConfig = { theme: { accent: "#e50914" }, features: { nextSeason: false } };</script>
<script src="http://your-test-host:8080/loader.js"></script>
```

`loader.js` loads `lomboshelf.css` and the other scripts from the same folder. Remove the two lines to go back to stock.

## Install in a minute

The plugin zip and its manifest entry exist (0.3.0), and installing 0.2.2 from the repository worked in a throwaway Jellyfin 12.4 (2026-12-01), but nobody has done it on a real server yet.

1. Install the **File Transformation** plugin.
2. Dashboard, Plugins, Repositories, add the Lombo repository URL (`https://lombo-forge.github.io/lombo/manifest.json`), then install LomboShelf and restart Jellyfin.
3. Open the plugin's settings and pick your colours and features.

## Settings

The keys are listed in [docs/design.md](docs/design.md#settings). All are optional.

Collection rows: `collectionRows: [{ "name": "Leaving soon", "title": "Going soon", "limit": 20 }]`. `name` must match the
collection exactly; `title` (defaults to the name) and `limit` (1-50, default 16) are optional; at most 5 rows. The list is
empty by default, which means the feature is off. In the plugin's settings page it is a text box with one
`name | title | limit` line per row.

### Storage tags and keep button

Both read files and an API that other Lombo apps own (the formats are in the Lombo hub repository's `docs/contracts.md`).
Both are off until you switch them on in the plugin's settings page, which asks for:

- Storage tags: the full path of `tiers.json` as Jellyfin sees it, and the part of a Jellyfin file path to strip (for
  example `/media/`) so the rest equals the `path` values in that file; "Administrators only" is on by default.
- Keep button: the full path of `leaving.json`, Farewell's address (`http://host:port`, nothing else) and its token. The
  token is saved on the server, shown as a password box, never sent back to the settings page (it says whether one is saved;
  leaving the box empty keeps it) and never put in the page's settings.
- Keep with a name (`KeepSendsName`, off by default): when LomboFarewell limits keeps per person it refuses a keep with no
  name. Turn this on and the server adds the signed-in person's own Jellyfin user name to the keep call (`"by"`). **Turn
  on only with LomboFarewell 0.3.0 or newer; older versions refuse the extra key.** The name is read by the server from the
  verified sign-in, never from the browser, and is not put in any answer, log line or the page's settings.

The server resolves the folder and makes the keep call. The browser only sends the item id with the signed-in person's own
token and never sees a file path. The design and its reasons are in [docs/design.md](docs/design.md#storage-tags-and-the-keep-button).

### Travel card

Off until you switch it on in the plugin's settings page, which asks for LomboVisa's address (`http://host:port`, nothing
else) and its API token (handled like Farewell's: a password box, never sent back, an empty box keeps the saved one). The
server asks Visa for the signed-in person's own window and opens one only for them, for the number of days they pick; Visa
decides the limits and refuses administrator accounts. See [docs/design.md](docs/design.md#the-travel-card) and
[docs/security.md](docs/security.md).

### Report a problem

Off until you switch it on in the plugin's settings page and give a webhook address (for Discord: channel settings,
Integrations, Webhooks, copy the URL). The address is handled like the tokens: a password box, never sent back, an empty box
keeps the saved one, and "Remove the saved webhook" clears it. The server builds the title from the library (never from the
browser), cleans the note to one line of up to 300 characters and stops `@everyone`, `@here` and `<@id>` from pinging. Each
viewer can report a title once every 10 minutes and at most 5 times an hour. See
[docs/design.md](docs/design.md#report-a-problem) and [docs/security.md](docs/security.md#report-a-problem-webhook).

## What is not verified

What has run in a real Jellyfin (2026-11-21, a throwaway Jellyfin 12.4.0 with File Transformation 3.0.3.0, driven by headless Chromium from Playwright 1.49.1, with a three-movie library): both plugins load, File Transformation accepts the registration, `index.html` is transformed with the settings and the versioned `loader.js` tag, the asset route and the settings route answer as designed, and the Home page shows the theme, the "New this week" row and a "Leaving soon" collection row (a real BoxSet found by name and its children listed) at 1280 and 390 pixel widths.

The test is repeatable: `sh test/real-jellyfin/run.sh` builds the plugin, starts a throwaway Jellyfin on `127.0.0.1:18096`, installs File Transformation from its GitHub release into that server only, starts three small fake services (a keep call, a travel call and a chat webhook, reachable only from inside that server's own network) and runs the checks and the browser (needs docker, `gh` and python3; never point it at your own server). `JF_PORT`, `JF_CPUS`, `JF_MEMORY` and `FT_ZIP` (a File Transformation zip already downloaded, so `gh` is not needed) change the port, the limits and where the zip comes from; see the top of `run.sh`.

Not run, and so unverified:

- `KeepSendsName` (the keep call carrying the person's name): xUnit tests cover it, and the real-Jellyfin harness (104 checks, six clean runs in a row on 2026-11-22) proves it against a fake Farewell: setting off sends exactly `{"title"}`, setting on sends the signed-in person's name from Jellyfin's user manager, a body naming someone else is refused, and the name is in no answer. Never run against a real LomboFarewell 0.3.0 with its per-person limit on, and its settings checkbox was never opened in a browser.
- Storage tags, the keep button and the travel routes: on 2026-11-21 `test/real-jellyfin/run.sh` ran them in a throwaway Jellyfin 12.4.0 against two small fake services (a fake Farewell and a fake Visa) and sample `tiers.json` and `leaving.json` files, with a real admin and a real normal user: 95 checks passed. That proved the plain `[Authorize]` policy and the `Jellyfin-UserId` claim, the library lookup on real items, the tier answers (an administrator gets `ssd` or `hdd`, a normal user gets 204 while 'administrators only' is on), the leaving lookup, the keep and travel calls with their refusals (422) and failures (502), the cool-down, 401 for anonymous, 404 when a feature is off, the token kept out of every answer, and no file path in any answer. (Jellyfin 12.4 has no policy named `DefaultAuthorization`: the first version used it and every new route answered 500. The harness found it.) **Still not run:** where the badge, the note and the Travelling card land on the real details and Home pages (the selectors `.itemName`, `.nameContainer` come from older jellyfin-web, and no screenshot shows them), the settings page's new fields in a browser, and a call to a real LomboFarewell, LomboVisa or real files written by LomboTier.

- Report a problem: run on 2026-12-04 by `test/real-jellyfin/run.sh` (now 128 checks, all passing) in a throwaway Jellyfin 12.4.0 with File Transformation 3.0.3.0 and a fake chat webhook: off by default (404, anonymous 401), the webhook saved and returned blank with its set flag, `features.report` in `index.html`, a viewer's report gives 204 and the webhook gets exactly the server-built, cleaned and defanged message (with a User-Agent), a second report inside 10 minutes gives 429, bad bodies 400, an unknown id 404, a webhook that is not there 503 without using up the turn, a blank save keeps the webhook, and no answer holds the webhook key. Headless Chromium at 1280 and 390 pixels found the button on a real movie page, opened the dialog, picked a reason and sent a note with the keyboard only, saw the dialog fit the screen and the thank-you toast, and the webhook got the message. That run found one bug, now fixed: a movie with no fetched metadata keeps its folder name, so the title read "Space Test (2020) (2020)". Not run: a real Discord or Slack webhook, the button on series, season and episode pages (the library had only movies; jsdom covers them), the settings page's new fields in a browser, the TV layout, and the hourly cap in a real Jellyfin (unit tests only).

- The travel card: its routes were proven in the real-Jellyfin run described above, against a fake Visa. Not run: where the card lands on the real Home page, the new settings fields on the real settings page, and a call to a real LomboVisa.

- Genre rows, the "Continue watching" and keep-watching rows (the test library had no genres and no watch history), the next-season prompt (needs Jellyfin Enhanced, not installed), the header menu and the settings page's own screen (the routes behind it were called directly, the page was never opened).
- Real clients: TV layouts and focus, phones and tablets beyond one narrow browser window, other browsers.
- Loading order when LomboShelf starts before File Transformation (in the test File Transformation loaded first), upgrading and uninstalling, other Jellyfin versions, and a large real library.
- Installing from the plugin repository on a real server (it worked once in a throwaway Jellyfin 12.4).
- One console error, "Incorrect locale information provided", came from Jellyfin's own `main` bundle in headless Chromium; it was not compared with a run without the plugin.
- The CSS beyond the Home page was not looked at, and there is no CSS linter. JavaScript is checked with ESLint and 39 jsdom tests (`npm test`).

## FAQ

**Will it break my Home?** The shelf only hides Jellyfin's rows after it has drawn itself, and removes itself on any error.

**Does it send data anywhere?** Only to your Jellyfin server. The next-season dialog can show a backdrop from TMDb's image server; set `nextSeason.showArt` to false to avoid that.

**Why a plugin and not the JavaScript Injector?** Fewer moving parts to install and update, and settings in one place. The injector route still works for the web files.

## Go further

The quick start above is the whole app; nothing here is needed to use it. When you want more:

- **Tune it:** every setting is in [Settings](#settings), set on the plugin's page in Jellyfin.
- **Change what it does:** open this repository in a coding agent and ask for the change; its `adapt` skill
  (`.claude/skills/adapt/`) keeps the safety checks in place. How the code is laid out: [docs/design.md](docs/design.md).
- **Wire it into a whole server**, next to the other Lombo-Forge apps, the way the author's is:
  [the map](https://github.com/Lombo-Forge/lombo/blob/main/docs/integrate.md).

## Contributing and licence

Contribution, security and conduct rules come from the [Lombo-Forge organisation](https://github.com/Lombo-Forge/.github). Licensed under [GPL-3.0](LICENSE) (a Jellyfin plugin links Jellyfin's GPL packages). Credits are in [NOTICE.md](NOTICE.md). Not affiliated with or endorsed by the Jellyfin project.
