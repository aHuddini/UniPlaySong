# UniPlaySong — Developer Documentation

Reference documentation for working on UniPlaySong. Everything here describes UPS internals;
theme developers integrating *with* UPS want [THEME_INTEGRATION_GUIDE.md](Theme%20Support/THEME_INTEGRATION_GUIDE.md).

## Start here

| Doc | Read it when |
|---|---|
| [ARCHITECTURE.md](ARCHITECTURE.md) | You need the shape of the system — directory map, service organization, data flow, threading model, extension points. |
| [TECHNICAL_REFERENCE.md](TECHNICAL_REFERENCE.md) | You're chasing a specific behaviour — playback state variables, song selection and the Radio Mode queue, default-music fallback, skip logic, preview mode, fades, keyboard shortcuts, seeking (players, timelines, the seek disc, the right stick, Spotify), constants. The debugging tips at the end are the fastest way in. |
| [BUILD_INSTRUCTIONS.md](BUILD_INSTRUCTIONS.md) | You're building or packaging. `version.txt` is the version single source of truth. |
| [DEPENDENCIES.md](DEPENDENCIES.md) | You hit a missing DLL or external tool (SDL2, NAudio, yt-dlp, FFmpeg, the native Spotify loopback shim). |
| [SHIPPED_BINARIES.md](SHIPPED_BINARIES.md) | You need to know what is inside the `.pext` and where each binary came from — every shipped `.dll` with its SHA-256, provenance and licence, and which natives are unsigned or self-built. |

## Audio pipeline

| Doc | Covers |
|---|---|
| [NAUDIO_PIPELINE.md](features/NAUDIO_PIPELINE.md) | The persistent-mixer architecture, per-sample volume ramping, the five fade curves, song-end detection, format normalization, the logical-pause mechanism, the graphic equalizer stage, the experimental visualizer sync, and how the NAudio backend compares to SDL2. |
| [SUPPORTED_FILE_FORMATS.md](SUPPORTED_FILE_FORMATS.md) | Standard formats plus retro chiptune via GME, and the backend auto-switch that GME files trigger. |
| [CHIPTUNE_GME_DLL_BUILD.md](features/CHIPTUNE_GME_DLL_BUILD.md) | Building the Game Music Emu native library. |
| [PSF_ENGINE_BUILD.md](features/PSF_ENGINE_BUILD.md) | Building the PlayStation PSF engine (`psf.dll`) and where its sources come from. |
| [VISUALIZER_ENGINE_BUILD.md](features/VISUALIZER_ENGINE_BUILD.md) | The experimental music visualizer: the x64 renderer process, shared-texture transport and real transparency, the audio ring fed from UPS's own output (synced to what's heard), the preset generator and its per-style costs, the build from pinned sources, and bench mode. |

## Spotify

| Doc | Covers |
|---|---|
| [SPOTIFY_INTEGRATION.md](features/SPOTIFY_INTEGRATION.md) | Control and radio: the event-mirror architecture (`SpotifyControlService` ↔ SMTC), the drive model and pause ownership, default-music gap handling, Radio Mode, and seeking through SMTC. |

## Feature-specific

| Doc | Covers |
|---|---|
| [THEME_INTEGRATION_GUIDE.md](Theme%20Support/THEME_INTEGRATION_GUIDE.md) | The theme-developer contract: `UPS_MusicControl`, `{PluginSettings}` bindings, theme-shipped audio, external control URIs, unified media controls, now-playing data, seeking (seekable timelines, `UPS_SeekDisc`, seek URIs), recent tracks and Radio Mode's up-next list (`UPS_RadioUpNext`), Download Music dialog styles (`UPS_Dialog*`). Kept current — the canonical theme reference. |
| [THEME_PACK_INTEGRATION_GUIDE.md](Theme%20Support/THEME_PACK_INTEGRATION_GUIDE.md) | For pack systems and theme plugins that change a theme's background music live: `UPS_ThemePackBGAudio*` files, the `thememusic` / `reloadthememusic` URIs, precedence, and what the user sees. |
| [ACHIEVEMENT_SOUND_INTEGRATION.md](features/ACHIEVEMENT_SOUND_INTEGRATION.md) | The achievement/trophy unlock sound contract, rarity URIs, per-rarity resolution, and the v1.8.4 query API for extensions that want to play the sound themselves. |
| [VISUALIZER_DYNAMIC_COLOR_ALGORITHM.md](features/VISUALIZER_DYNAMIC_COLOR_ALGORITHM.md) | Album-art colour extraction, brightness/saturation tuning, caching. |
| [SESSION_TOGGLES_PLAN.md](roadmaps/SESSION_TOGGLES_PLAN.md) | Planned: buttons change settings for this session, the settings dialog and Fullscreen Quick Settings save; the theme-write leak it fixes. |
| [PERF_OPTIMIZATION_PLAN.md](roadmaps/PERF_OPTIMIZATION_PLAN.md) | Backlog for the `PerfOptimization` branch — ranked optimization, refactor and test-coverage work, with the measurements behind each item and a list of things already checked and found fine. |
| [SETTINGS_DESIGN.md](SETTINGS_DESIGN.md) | You're changing how the settings window looks or adding a page. The palette and type scale with the reasoning behind them, the toggle switch's anatomy and its three rules, section behaviour, the per-group reset architecture, and the WPF constraints (no letter-spacing, no inset shadow, one child per Border) that shaped all of it. Read the "Changing the style" section before touching `SettingsResources.xaml`. |
| [QUICK_START_PROFILES.md](features/QUICK_START_PROFILES.md) | Design for one-click Quick Start profiles, split by Desktop vs Fullscreen. Settled decisions, proposed key sets per profile, and the open questions. Not built yet. |

## Other locations

- `docs/EXTERNAL_CONTROL.md` — every `playnite://uniplaysong/...` command (Stream Deck, AutoHotkey, scripts, other extensions).
- `docs/archive/` — shipped design/plan documents and historical session notes, kept for provenance. Not maintained.
- `docs/dev_docs/features/` — per-feature deep-dives. Cross-cutting reference (architecture, technical, build, dependencies) stays at this level.
- `docs/dev_docs/Theme Support/` — the theme-developer contract. It lives under dev_docs because theme integration is a coding task, not a settings one.
- `docs/dev_docs/roadmaps/` — forward-looking ideas and backlogs. Gitignored: local by default.
- `CHANGELOG.md` (root) — developer-facing version history, the most reliable record of *why* something changed.

## Conventions

- **Code comments** are single-line `//`. XML doc comments only for public APIs that genuinely need param/returns; drop them when the signature is self-documenting.
- **Two loggers**: `Logger.*` goes to Playnite's `extension.log`; `_fileLogger?.*` goes to `UniPlaySong.log` and is gated behind the Enable Debug Logging setting. Prefer the file logger for anything high-frequency.
- **Changing a setting's default** means editing the backing field, and nothing else. Reset copies from a pristine `UniPlaySongSettings`, so the initialiser is the single source of truth. **Adding** a setting means filing it in `SettingsGroups.Map` (or `NeverReset`); `SettingsResetCoverageTests` fails by name if you forget. That test does **not** check the group matches the page the setting appears on — a distinct trap, covered in [SETTINGS_DESIGN.md](SETTINGS_DESIGN.md).
- **Settings pages are runtime-verifiable without Playnite.** `StaticResource` and `ControlTemplate` faults never fail the build. Render the page headlessly (`Assembly.LoadFrom` → `CreateInstance` → Measure/Arrange) — see [SETTINGS_STYLE_KIT.md](SETTINGS_STYLE_KIT.md).
- **Update the doc alongside the code.** A doc that describes last release's behaviour is worse than no doc; this index exists because several didn't get that treatment.

---

**Last updated**: 2026-12-31 · **Covers**: v1.9.8
