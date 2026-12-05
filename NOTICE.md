# Notice

Copyright (C) 2026 Lombo-Forge contributors. Licensed under the GNU General Public License v3.0
(see [LICENSE](LICENSE)).

Not affiliated with or endorsed by the Jellyfin project. "Jellyfin" is used only to say what this
works with.

## Credits

- Cinzel (type for banners): SIL Open Font License 1.1.
- The plugin is built against Jellyfin's `Jellyfin.Controller` package (GPL-3.0-only), which Jellyfin itself provides at
  run time; it is not shipped in the plugin zip.
- Jellyfin's `index.html` is changed through the [File Transformation](https://github.com/IAmParadox27/jellyfin-plugin-file-transformation)
  plugin (GPL-3.0), which the user installs; LomboShelf finds it by reflection at run time. No File Transformation code
  is included.
- The next-season prompt talks to the [Jellyfin Enhanced](https://github.com/n00bcodr/Jellyfin-Enhanced) plugin's Seerr
  connection (GPL-3.0), which the user installs. No Jellyfin Enhanced code is included.
- Dev tools only (not shipped): ESLint (MIT) and jsdom (MIT) for the web tests; xUnit (Apache-2.0),
  xunit.runner.visualstudio (Apache-2.0) and Microsoft.NET.Test.Sdk (MIT) for the plugin tests.
