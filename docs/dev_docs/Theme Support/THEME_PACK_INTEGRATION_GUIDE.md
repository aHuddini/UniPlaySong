# Theme Pack Integration Guide

For developers of **theme packs and theme plugins** that change a Fullscreen theme's background music while
Playnite runs — a pack system that copies files into the theme, or a music picker in a theme's companion plugin.
Requires **UniPlaySong 1.9.8+**. For everything else a theme can do with UPS, see
[THEME_INTEGRATION_GUIDE.md](THEME_INTEGRATION_GUIDE.md).

## How UPS picks the theme's music

When the user's default music source is **"The active theme's UPS audio file"**
(Settings → Library → Default Music), UPS plays, first match wins:

| # | Source | Set by |
|---|---|---|
| 1 | A file picked through `playnite://uniplaysong/thememusic/<path>` | A theme plugin's music picker |
| 2 | `audio/UPS_ThemePackBGAudio*.{mp3,ogg,wav,flac}` in the active theme | A pack system that copies files into the theme |
| 3 | `audio/UPS_BackgroundAudio.{mp3,ogg,wav,flac}` in the active theme | The theme itself ([guide](THEME_INTEGRATION_GUIDE.md#4-ship-audio-with-your-theme--ups_backgroundaudiomp3-v152)) |

Any other default music source ignores all three. No restart is needed for any of them.

## Route A — your pack system copies files into the theme

Write the applied pack's music into the active theme's `audio/` folder:

```
YourTheme/
└── audio/
    ├── UPS_BackgroundAudio.mp3              ← the theme's own track
    └── UPS_ThemePackBGAudio_Dreamcast.mp3   ← the applied pack's track, played instead
```

- **Name:** anything starting `UPS_ThemePackBGAudio` — the plain name, or one per pack (`UPS_ThemePackBGAudio_Dreamcast.mp3`) so a pack adds its own file instead of overwriting another.
- **Several present:** the one that arrived last wins — the later of its creation and write times, since a copied file keeps its source's write time.
- **Overwrite or delete any time,** even mid-song: UPS plays a private copy, never your file.
- **UPS notices within about half a second** and crossfades to it. It watches only the active theme's `audio/` folder, only those names, and only while the source above is selected.
- **A pack with no music:** delete the `UPS_ThemePackBGAudio*` files when applying it; UPS goes back to `UPS_BackgroundAudio`.
- **Optional:** fire `playnite://uniplaysong/reloadthememusic` after writing, to make UPS check at once.

A file in a theme's folder never affects another theme: switching theme switches folder.

## Route B — your plugin has a music picker

Keep the tracks wherever you like on the user's drives and tell UPS which one to play:

```csharp
// After the user picks a track
System.Diagnostics.Process.Start("playnite://uniplaysong/thememusic/" + Uri.EscapeDataString(path));

// Back to the theme's UPS_BackgroundAudio
System.Diagnostics.Process.Start("playnite://uniplaysong/thememusic/clear");
```

- Plays the file as the theme's music, crossfading now if theme music is playing; otherwise at the next play.
- **Kept across restarts, per Fullscreen theme:** fire it once per pick, not on every startup. A pick never follows the user to another theme.
- **Accepted:** an existing file inside Playnite's data folder (for example your plugin's `ExtensionsData` folder or the theme's folder) ending `.mp3`, `.ogg`, `.wav` or `.flac`. Files elsewhere (Downloads, Temp, network or device paths) are refused. A refused URI shows a Playnite notification and changes nothing.

## URIs

| URI | Does |
|---|---|
| `playnite://uniplaysong/thememusic/<url-encoded full path>` | Sets the active theme's music to that file (Route B) |
| `playnite://uniplaysong/thememusic/clear` | Drops the pick; back to pack file or `UPS_BackgroundAudio` |
| `playnite://uniplaysong/reloadthememusic` | Re-checks the theme's music now (Route A) |

## What the user sees

Under the source in UPS's settings, a card names the file in effect: **"Chosen in your theme: …"** (Route B) or
**"From a theme pack: …"** (Route A), with **Use the theme's background music**. For a pick that drops it (on
Save); for pack files it moves every `UPS_ThemePackBGAudio*` to the Recycle Bin, and **Open file location** shows
them. This is the user's way out when a pack system or plugin is uninstalled and leaves its music behind.

## Caveat: Harmony patches

> **Warning:** A Harmony patch on UPS methods can work today to change audio at runtime but may break your theme after a UPS update in the future. UPS Method names,  
> signatures and the theme-music flow could change between releases without notice, and a broken patch fails silently or  
> plays the wrong track. Prefer the file names and URIs above: they are the supported route and stay stable. If you  
> patch anyway, test against each UPS release; UPS attempts to write every Harmony patch on its methods to `UniPlaySong.log`,
> so user bug reports show it.

## Checklist

1. Source set to "The active theme's UPS audio file", a game with no music selected, theme music playing.
2. Route A: write your pack file → crossfade within a second. Overwrite it mid-song → no error, swaps again.
   Delete it → back to `UPS_BackgroundAudio` at the next play (or fire `reloadthememusic`).
3. Route B: fire `thememusic/<path>` → crossfade. Restart Playnite → same track. `thememusic/clear` → back.
4. Open UPS settings → the card names your file.
