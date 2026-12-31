# Changelog

All notable changes to UniPlaySong will be documented in this file.

> **Release Availability Notice:** Due to the GitHub account suspension, release downloads prior to v1.3.3 are no longer available. Full changelog history is preserved below for reference.

## [1.9.8] - Unreleased

### Added

- Added theme pack music: any `UPS_ThemePackBGAudio*.*` in the active theme's `audio/` folder replaces `UPS_BackgroundAudio.*`; the newest arrival wins, played from a private copy (`ThemeMusicCopy`) so packs can overwrite it mid-song
- Added `ThemePackAudioWatcher` on the active theme's `audio/` folder, alive only while Active Theme Music is the default source, so a pack's music swap crossfades in within half a second
- Added the `thememusic/<path>`, `thememusic/clear` and `reloadthememusic` URIs: a theme plugin's music pick, saved per Fullscreen theme (`ThemeMusicOverrides`), audio files inside Playnite's data folder only
- Added a card under Active Theme Music naming a theme pick or pack music in effect, with "Use the theme's background music" (drops the pick, or recycles the pack files)
- Added a Deno status to Setup > Tools: found next to `yt-dlp.exe` or on the PATH, or where to put it (`DenoLocator`)
- Added an Update button for yt-dlp in Setup > Tools (runs `yt-dlp -U`) and an "Outdated" status past 90 days, yt-dlp's own threshold (`YtDlpTool`)
- Added Setup > Downloads > Extra yt-dlp Options, appended to every download, preview and URL check; kept out of settings export and import because options like `--exec` run programs
- Added instant replay of song previews: finished previews stay cached until the download dialog closes, so a second listen skips the download (#106)
- Added a per-game list for Radio Mode playing through games (`RadioPlayThroughGameIds`): set in Pauses > Common Events or the game menu, for one or several games; the every-game switch still overrides it (#104)
- Added the `playfile/<path>` URI for file managers and theme plugins: plays one audio file, then returns to the interrupted music or radio; any supported audio format except chiptunes and PSF, no network share paths
- Added a log of other plugins' Harmony patches on UPS methods (`HarmonyPatchReport`), written at startup and shutdown, ungated when any exist
- Added [THEME_PACK_INTEGRATION_GUIDE.md](docs/dev_docs/Theme%20Support/THEME_PACK_INTEGRATION_GUIDE.md) for pack systems and theme plugins

### Fixed

- Fixed the Fullscreen game menu's Music Info Card and Play Next rows: they now render the theme's own `GameMenuExtensionsTemplate` (keeping Solaris's icon badge), and the menu opens with its first button focused (#103)
- Fixed YouTube downloads, previews and URL checks failing without cookies: YouTube stopped serving audio to the pinned `android,ios,web` clients; yt-dlp now picks its own, and a user's `yt-dlp.conf` client choice applies (#107)
- Fixed failed YouTube attempts not being retried in no-cookie mode: every mode now retries once with `web_embedded,mweb` (#107)
- Fixed song previews in the download dialogs stacking, ignoring clicks and not stopping: one shared `SongPreviewLoader` plays the last song clicked, stops it on a second click, and drops downloads that finish late (#106)
- Fixed cancelled yt-dlp downloads running to the end in the background: `Process.Kill` ended only its launcher; the whole process tree now stops (#106)
- Fixed "Requested format is not available" giving no reason: dialogs, including Download From URL, now say to update yt-dlp (#107)
- Fixed right-stick seeking and card scrolling reading only the first controller Playnite lists, so an idle one could block the one in use: `RightStick` now follows the stick pushed furthest and logs how many it finds

### Security

- Fixed settings import accepting machine paths, `YtDlpPath` included, when their names differed in letter case: a shared backup could choose which program runs

## [1.9.7] - 2026-12-05

### Added

- Added seeking for chiptunes (NSF, NSFE, single-track HES, SPC, GBS, KSS, SAP, AY); Genesis VGM/VGZ/GYM stay unseekable (a seek re-emulates for 5-12 s), as do multi-track HES and PSF

### Changed

- Updated bundled `gme.dll` from libgme commit `1815b97` to release 0.6.6: crash and out-of-bounds fixes in the AY, GBS, VGM, SPC, HES, GYM and NSF parsers, plus Famicom Disk System NSF support; output on existing files is bit-identical
- Changed Calm Down to keep the NAudio backend for the rest of the session once turned on; turning it off swapped back to SDL2, which restarted the song while the seek bar held its place

### Fixed

- Fixed settings page tabs going out of reach in a narrow window: the strip was a `StackPanel`, which never wraps; a `WrapPanel` now flows tabs onto extra rows
- Fixed Reset sitting under maximize/close in themes that draw caption buttons over content: it moved to the foot of the rail and names its group
- Fixed the settings window opening partly off-screen on small or high-scaling displays: it now shrinks and moves to fit the monitor's work area
- Fixed settings groups going out of reach in a short window: the rail now scrolls
- Fixed toggling Calm Down (Aniki ReMake's Night Mode) changing the song: the resulting backend swap restarted the game's music, so Radio Mode made a new pick; the loaded song now carries over at its position
- Fixed Now Playing naming the paused Spotify track while Spotify Radio stepped aside for a Music Info Card pick or a Details-view game song: display and transport now ask `IsSpotifyTheSource`, which excludes that yield
- Fixed Radio Mode staying paused after closing the Music Info Card with its song paused: the card's Manual pause outlived the song and held Spotify paused; leaving the card, or Spotify taking over, now drops it
- Fixed the Desktop hover card dropping the game name: the line under the title now reads "Game · Artist" (once when equal), and Radio's playing row names its game; Radio's default-music flag had skipped the lookup

## [1.9.6] - 2026-11-29

### Added

- Added "Show a song card when hovering the visualizer" (`ShowNowPlayingCardOnVisualizer`, default on, independent of the Now Playing card): the card also opens from the visualizer and peak meter, anchored under the item used
- Added a picture of the song card beside its settings (`Controls/Settings/Images`, compiled in as a resource)
- Added several folders to the Custom Folder source of Default Music and Radio Mode (`DefaultMusicFolderPaths`, `RadioCustomFolderPaths`); the old single folder moves in once (`MigrateFolderLists`), and an empty Radio list uses Default Music's folders
- Added Recently played thumbnails that survive a restart (`RecentTrackArtCache`): a song's 96 px picture is saved as a PNG when it plays, game songs and other music in separate caches, pruned to the listed songs
- Added Radio Mode and Spotify buttons to the Desktop hover card (340 px wide; modes left, audio and pin right); one click on Spotify plays it as the radio, turning Radio on
- Added a mute toggle to the hover card's speaker icon; with Spotify playing it mutes Spotify, centred where the hidden volume slider was
- Added a Player page to the Fullscreen Music Info Card: the game's songs (playing one tinted, primary one pink) and a dock of Previous, Play/Pause in a seek ring, Next, Calm Down and Live Effects; LT/RT and the right stick seek
- Added a Details page to the Music Info Card (LB/RB): this game's listening time, plays and most-played songs, a format donut and song-length bars
- Added keyboard and mouse control to the Music Info Card: arrows, Enter, Esc, Q/E pages, [ ] seek, Space play/pause; clicking songs, buttons and tabs, and dragging the ring to seek
- Added a Radio Mode hand-off: a song picked on the Music Info Card plays (Spotify pauses) until the card closes, then the radio returns (`MusicInfoCardPlayerHost.LeavePlayer`)
- Added "Favour games you haven't played in a while" (`RadioRediscoverGames`, off) on a new General -> Listening Behavior page: radio lists games unplayed for six months, or never, three times in its pool (`RadioRediscover`)
- Added the game's last launch under the Music Info Card title for every game (`GameActivityText`); the Details stat reads "since last heard"
- Added fades to the Fullscreen Music Info Card: 200 ms in on open, 140 ms out on close, and a page cross-fade on LB/RB (120 ms out, 160 ms in); skipped when Windows animations are off
- Added skip and full-listen counts per song and game to the listening history (`skip_count`, `completed_count`), recorded for a future dashboard only
- Added background song analysis (`SongAnalysisQueue`): the playing song and Radio's Up Next queue are analysed through the visualizer renderer's `--analyze` into its own `.vab` files (`VabWriter`), no visualizer needed
- Added "Match tempo and key" (`RadioMatchTempo`, on) to General -> Listening Behavior: of three random picks, Radio plays the one nearest the last song in tempo and key (`RadioMatch`, logged as `[RadioMatch]`)
- Added experimental Fullscreen controller rumble (Advanced -> Experimental, off, 30%): Xbox-type pads pulse on the bass hits of the selected game's music, detected live before Live Effects (`BassOnsets`, `BassKickTap`); other music stays still

### Changed

- Changed the Music Mode page: Spotify moved second and Custom Folders last, with game, status and folder pickers on the page itself; folders and handpicked games show in a fixed-height list box (`UpsFolderList`)
- Changed Radio Mode to keep its Full Library, Handpicked and Completion Status pool between picks (`PoolCache`), rebuilt when its source, music files (`MusicVersion`) or library change, instead of walking the library on every song
- Changed Radio crossfades on analysed songs to start on a phrase boundary, else a bar's first beat, up to 8 s before the usual point (`PhraseBoundary`)

### Fixed

- Fixed Spotify radio ignoring "Where music plays"; `SpotifyControlService` now holds Spotify paused in a mode where neither game nor default music is allowed, and resumes it elsewhere
- Fixed hint-based album downloads failing silently behind a site's bot check: a page that answers with the check loads through Playnite's offscreen browser (`BrowserPageLoader`), and its clearance cookies serve later requests
- Fixed the Fullscreen download dialog reporting "Invalid … selection" after Back mid-load: a late album or song list replaced the current one; each load now drops its result if navigation moved on (`_loadGeneration`)
- Fixed a theme's UPS volume bar (`ActiveMediaVolume`) dropping after a pause, fade or Alt+Tab: it showed the player's live level; it now shows the set level, which `ActiveMediaService.SetVolume` also sets
- Fixed a settings save reverting a Radio switch to Spotify or a cookie-mode change: views of saved settings (`[DerivedSetting]`) are no longer copied onto the new object as runtime state
- Fixed a ~2 s gap before game music returned on leaving Spotify radio: Spotify's fading sound was taken for external audio; it stays excluded for 3 s after UPS stops conducting it
- Fixed "Open Spotify automatically" acting only at startup: it now opens Spotify when Radio switches to it, Play opens a closed Spotify, and a cold-started app gets Play re-sent until it plays (`ReassertRadioStart`)
- Fixed "Open Spotify automatically" ignoring a mid-session switch of Default Music to Spotify; it now opens the app as switching Radio does
- Fixed the top-panel controls and hover card vanishing while Spotify is the radio but not up: Now Playing reads "Spotify isn't open", and an emptied panel closes the card only after 2 s
- Fixed UPS mute coming undone on the next fade, resume or song: it zeroed the player's live volume; mute is now a factor in every volume UPS sets (`MusicPlaybackService.IsMuted`)
- Fixed play/pause and seeking reaching a paused Spotify while Spotify Radio yields to a game track; `ActiveMediaService` now resolves the source with the yield
- Fixed the visualizer freezing after Spotify radio was turned off: tearing down Spotify's source cleared it; it now returns to the game song's (`VisualizationDataProvider.Music`, `Release`)

## [1.9.5] - 2026-11-22

### Added

- Added a Music Info Card entry to Playnite's own game menus, for games with music: below "Create Desktop Shortcut" in Desktop's right-click menu and below Play/Install in Fullscreen's game menu; the UniPlaySong submenu entry stays
- Added a UI settings group (Desktop UI, Fullscreen UI) to hide UniPlaySong's game-menu groups and entries, Playnite-menu items and, shared with their original pages, the top panel, sidebar and taskbar controls
- Added "Play Next in Radio Queue" while Radio Mode plays game music: one of the game's songs goes to the front of the radio queue; in the UniPlaySong submenu and below Music Info Card in Playnite's game menus
- Added the theme element `UPS_RadioUpNext` and binding `RadioUpNext`: the next 5 radio songs, kept in `RadioUpNextQueue`, which every radio pick (song end, Next, crossfade) takes from, so the list matches what plays
- Added General → Keyboard Shortcuts (also under Quick Start): system-wide shortcuts for Play/Pause, Next, Calm Down and Music Volume up/down, any combination including media keys; a combination another app holds is flagged, and changes apply on save (`GlobalHotkeyService`)
- Added "Scroll long song titles" (`ScrollNowPlayingTitle`, General → Now Playing, default on): off shortens a long Now Playing title with an ellipsis instead of scrolling it
- Added "Use legacy scroll animation" (`UseLegacyNowPlayingAnimation`, General → Now Playing, default off): scrolls the Now Playing title the pre-1.9.5 way, for themes that misplace the compositor's title
- Added the Now Playing Mini Player Hover Card, a new feature: hovering or clicking Now Playing opens a card with the song, controls, seeking, a context-aware song list and the music folder (`ShowNowPlayingCard`, own settings section, default on)
- Added a vertical Music Volume slider to the Now Playing card, beside the song list: live while dragging, saved on release, 5% per wheel notch; hidden while Spotify plays
- Added a pin to the Now Playing card: pinned, it stays open when the mouse leaves and follows Playnite's window; it still closes when the music stops
- Added a right-click menu to the Now Playing card's game songs: set or clear the primary song (shown in pink), or move the song to the Recycle Bin (`SongRecycler`; the playing song is skipped first)
- Added Equalizer and Live Effects toggles to the Now Playing card, opposite Calm Down and the pin; all three show grey when off and blue when on
- Added "Show the game's art on the card" (`ShowNowPlayingCardArt`, General → Now Playing → Mini Player Hover Card, default off): a progressively blurred art banner instead of tinted glass; games without art get plain glass (`BannerLook`)
- Added Library → Audio Management → Diagnostics → "Find Songs Not Normalized": lists, by game, songs whose names lack the normalization suffix and offers to normalize just those (`NormalizationScan`)

### Changed

- Changed the top panel Play/Pause tooltip to show the music volume and where game music plays, rebuilt on every settings change
- Changed the Now Playing title to keep scrolling under the mouse with the compositor ticker (the legacy animation still pauses on hover), and its tooltip to show the full song title and artist

### Fixed

- Fixed music status tags not showing after a library update, bulk download or URL download: `TagIds` was edited in place, which raises no change notification, so Playnite saved the tag but kept displaying the old one
- Fixed bulk, URL, broader-search retry and Auto-Add More Songs downloads not updating music status tags: every music change now retags through `GameMusicFileService.GameMusicChanged`
- Fixed manual-pick bulk downloads, broader-search retries and Auto-Add More Songs leaving the song-list cache stale
- Fixed music status tags getting a dead ID after the tag was deleted in Playnite; the tag is now re-created
- Fixed Back in bulk download's song picker skipping the game; it now returns to album selection for that game
- Fixed the top panel's scrolling Now Playing title using constant GPU (#55): the system compositor now animates it (`CompositionTicker`), 6.1% → 1.4% GPU at 120 Hz, and it stops while paused, hidden, unfocused or hovered
- Fixed UniPlaySong capping every WPF animation in Playnite, themes and add-ons included, at 60 fps: the Now Playing panel overrode `Timeline.DesiredFrameRate` globally
- Fixed the compositor-drawn Now Playing title staying bright over Playnite's dim overlay while a dialog is open: what covers it is rechecked twice a second
- Fixed bulk download's Re-download and Auto-Add More Songs skipping auto-normalize: their files now join the batch's downloaded list, normalized when the dialog closes
- Fixed auto-normalize failing silently without FFmpeg: a Playnite notification now says why new music wasn't normalized
- Fixed Audio Management descriptions running off the page and sitting above their buttons' centre: rows wrap and use a margin-free description style

### Removed

- Removed the Experimental "Control music with keyboard media keys" toggle; with it on, media Play/Pause and Next become keyboard shortcuts once

## [1.9.4] - 2026-11-16

### Added

- Added theme style hooks to the Fullscreen Download Music dialog: a theme restyles a part by defining `UPS_DialogRootStyle`, `TitleStyle`, `HintStyle`, `ListItemStyle`, `ButtonStyle`, `ChipStyle` or `ChipActiveStyle`; unstyled parts keep the default look
- Added "Play default music in" (`DefaultMusicState`, Playback → Startup), separate from "Play game music in"; it starts as a copy of the old setting, and where game music doesn't play every game gets the default music
- Added `scripts/render_settings_page.ps1`, which renders a settings page to PNG headlessly for checking UI changes

### Changed

- Changed settings pages to share one parsed copy of `SettingsResources.xaml` (`SharedResourceDictionary`) instead of parsing it 42 times per open, and moved the library-stats and migration-status scans off the UI thread
- Changed the settings Markdown snapshot to list every setting by settings group, generated from `SettingsGroups.Map`, replacing hand-written sections that stopped at 1.5
- Changed the About pages to build when first shown (`LazyTab`), and renamed the trailer-audio source to "Audio from game trailer (ExtraMetadataLoader)"

### Fixed

- Fixed a loud burst when returning to Playnite after a minimize, tray hide or idle device release: reopening the SDL2 device resets its music volume to full, so `Play()` now re-applies the player's volume first (refs #102)
- Fixed the controller Download Music dialog opening off-centre in Fullscreen: it asked for `CenterOwner` without setting an owner
- Fixed default music playing in Desktop with game music off and "Play music in" set to Fullscreen only: that route skipped the mode check and the Desktop auto-play lock
- Fixed Radio Mode starting in a mode where all music is off, at startup or from a toggle: `StartRadioPlayback` now requires game or default music to be allowed there
- Fixed saving settings with game music off stopping the default music: the save handler stopped playback whenever `EnableMusic` was off
- Fixed blurry text in settings cards on Windows 10: the `UpsCard` drop shadow rendered each card to a resampled bitmap without ClearType
- Fixed settings export carrying this PC's file paths (radio folder, sound files, Spotify) and Playnite library IDs; importing an export older than a one-time migration now runs it

## [1.9.3] - 2026-11-12

### Added

- Added "Resume after" for Pause on external audio (`ExternalAudioResumeDelaySeconds`, default 2 s): music returns only after unbroken silence, so pauses in speech no longer resume it; a set debounce migrates into it once (refs #78)

### Changed

- Changed NAudio mixer membership from a stored `_isInMixer` flag to one derived from the live mixer, so a teardown or rebuild can't leave it stale; one `AddSongToMixer` replaces five copied add blocks

### Fixed

- Fixed Next throwing a `NullReferenceException` when Radio Mode started at launch: `StartRadioPlayback` never recorded the settings, so Next (theme buttons, taskbar, media keys) failed and crossfade stayed off until a settings save
- Fixed playback going silent until a skip when a crossfade led into a track shorter than the overlap, such as a chiptune jingle: the incoming song's end went unwatched, so promotion now advances past an already-ended song
- Fixed music resuming behind the lock screen after locking and then sleeping: sleep now uses its own `Suspended` pause source instead of reusing `SystemLock`
- Fixed idle pause never returning after a wake: wake removed the Idle source behind `IdleMonitor`, which now clears it itself
- Fixed Play staying silent after an idle, lock or suspend device release: `NAudioMusicPlayer.Play()` returned when the mixer was gone and now reopens the device
- Fixed a Top Panel or menu pause sticking across Radio Mode on/off with Spotify; pauses sent by themes or URI integrations still hold until that integration resumes
- Fixed a stale "Spotify active" state at startup: Playnite saves `SpotifyActive` despite `[JsonIgnore]`, so every recompute now rewrites it

## [1.9.2] - 2026-11-07

### Added

- Added click-to-play to the Music Info Card: Desktop rows are clickable, and in Fullscreen the D-pad highlights a row and A plays it, through the new `MusicPlaybackService.PlaySong`, which switches games like a selection when needed
- Added right-stick scrolling to the Fullscreen Music Info Card, run on `CompositionTarget.Rendering` with eased speed so it moves once per drawn frame
- Added per-button choice for the Desktop top panel (Play/Pause, Skip, Calm Down) and an auto-hide option with per-item picks and an "also for default music" switch (refs #50)
- Added a trailer-audio Start delay (`TrailerAudioDelaySeconds`, 0-10 s) so the trailer audio source lines up with themes that start the video late, such as ANIKI REMAKE (refs #84)
- Added a General -> Now Playing settings page for the ticker options and the live preview card
- Added each song's bitrate to the Music Info Card's song list, replacing the Average Bitrate block

### Changed

- Changed the Music Info Card backdrop to a pre-blurred, saturated bitmap cached per file, and its window from layered to opaque with Windows 11 rounded corners, so the card opens faster and its stats fade in smoothly
- Changed the Music Info Card tiles to frosted glass: `GlassTiles` paints each with a further-blurred copy of the backdrop aligned behind it, plus a top-lit rim; added a subtle vignette and a thinner scrollbar
- Changed top-panel visibility to one rule, `TopPanelMediaControlViewModel.Decide`, with every item always registered, so top-panel toggles apply without a restart
- Changed Fullscreen settings access: Playnite's private settings are read in `PlayniteFullscreenSettings`, and once-per-session notices live in `OneTimeWarnings`
- Changed controller routing to `ControllerEventRouter.Route`, which owns the login-screen bypass and the confirm bridge for UPS buttons in themes
- Changed seven random-song loops in `MusicPlaybackService` to one `PickRandomOther` helper
- Changed `UniPlaySong.cs` from 5,126 to 4,919 lines

### Fixed

- Fixed Download from URL skipping "Auto-normalize after download": the URL dialog now runs the same post-download hook as the search dialog, before the new song plays

## [1.9.1] - 2026-11-07

### Fixed

- Fixed Spotify being re-paused mid-game after Radio Mode was turned on: `RadioPlayThroughPolicy` filtered only new pause sources, so `DropSourcesNowSuppressed` now drops existing game-session ones at the switch (refs #93)
- Fixed a Live Effects toggle or the chiptune switch leaving Jingle, Dashboard, Spotify control, the taskbar and menu handlers on a discarded `MusicPlaybackService`; one service now lives for the session and `ReplacePlayer` swaps its player
- Fixed turning Radio Mode off playing a different song instead of the game track radio interrupted
- Fixed Play doing nothing after an instant pause: `MusicFader` never marked itself paused, so a faded resume skipped `player.Resume`
- Fixed NAudio staying silent after its output layer was torn down for a device release: teardown left `_isInMixer` set, so the next song was never re-added to the mixer
- Fixed listening-history `Flush` and `Clear` racing, which could write cleared history back; both now hold `_writeLock` for their whole body
- Fixed music staying silent after the Amplify or Trim dialog closed without playing anything

### Changed

- Changed Live Effects toggles in Fullscreen to apply in place, as in Desktop: the player is rebuilt only when the backend type changes, so the song keeps playing
- Changed `UniPlaySong.cs` from 6,586 to 5,126 lines by moving out the game menu, library auto-download, external-audio and idle polling, and Spotify auto-launch; presets moved to `UniPlaySongSettings.Presets.cs`
- Changed duplicated helpers into shared ones: FFmpeg runs, codec args and backups, waveform readers, atomic file saves, the extension data path, URL opening, info-card bitmaps and `NormalizationSettings.From`
- Changed comments: about 1,200 lines of version history and `///` blocks trimmed to the reasoning that guards real traps
- Changed the test suite from 560 to 458 tests by merging near-duplicates into table-driven tests and dropping ones that restated trivial code

### Removed

- Removed 24 unused classes, members and files, including `AmplifyPreviewPlayer`, unbound settings commands, controller label helpers and never-called coordinator accessors; parked search-hint, bulk-download and localization code was kept

## [1.9.0] - 2026-10-26

### Added

- Added seeking for UPS music and Spotify: any `ProgressBar` bound to `ActiveMediaProgress` clicks and drags to seek, as does a two-way `Slider`, and the right stick scrubs any timeline on screen; chiptunes and PSF excluded
- Added `UPS_SeekDisc` (a turntable overlay turned by stick or mouse, 30 s per turn), `UPS_MediaControllerTransport`, and `seek/{seconds}` and `seekto/{0-100}` URIs for theme skip buttons
- Added `UPS_MusicVisualStrip`: the player's spectrum strip alone, for a theme's own player; an empty placeholder in another add-on's window (AnikiHelper's player) is filled at its first layout
- Added the music visualizer for themes: a 64-bit renderer shares its frames with Playnite through a D3D9Ex bridge into a `D3DImage`; styles Jukebox Fountain (default, drawn natively), Glow Bars and Fountain (projectM); no setting, it runs on NAudio playback
- Added the Jukebox Fountain, a droplet style inspired by Tekken 8's music jukebox visualizer ("T8" in the bench): a native port of the bench's engine and shaders, with the bench's "Your tune #8" look
- Added recent tracks for themes: `SpotifyRecentTracks` and `GameRecentTracks` lists plus ready-made `UPS_SpotifyRecentTracks`/`UPS_GameRecentTracks` elements; kept across restarts in `SpotifyRecentTracks.txt`/`GameRecentTracks.txt` (last 50)
- Added `NowPlayingArtColor1`/`NowPlayingArtColor2` for themes: the current art's two colours, for backdrop gradients; Spotify with no art of its own gives Spotify's dark and green, not the stand-in game cover's
- Added whole-song analysis in the renderer: beats, sections, drops, pads, melody, chords, key, distance from home and the bass line, bit-exact with the bench, cached once per song as `VisualAnalysis\<song>.vab`
- Added the bass line to the Jukebox Fountain: the body rises and falls with it, and the low columns bounce on each new note; its note name matches pYIN on Demucs bass stems on 74-90% of beats
- Added `UPS_MusicPlayerControlVisual`: the Now-Playing popup with a spectrum and a knob on its seek bar, art-coloured bars and a frosted, tinted cover behind; needs no setting and borrows the renderer from a page visualizer while shown
- Added a picture palette: the Jukebox Fountain takes three colours by k-means from the game's background, or the cover or now-playing art by the element's `Tag`, and eases to them over ~2 s
- Added live hi-hat and snare reactions from per-band transient strength (0.82 and 0.57 correlation with Demucs drum stems); kicks follow the beat grid, since low-band detection scored 0.29 under a bass line
- Added zero-copy frame hand-off: the renderer draws straight into the shared textures (`WGL_NV_DX_interop2`), cutting the hand-off at 2560×988 from 4.5 to 1.4 ms with identical frames; the GPU-to-CPU copy remains the fallback
- Added a theme style choice for the visualizer: the element's `Tag` takes `Style=` and `Palette=` parts (`Style=GlowBars; Palette=Disc`), choosing that page's style; a bare word stays the palette
- Added the VisualizerPrototyper: the bench on GitHub Pages, with a three-colour palette generator and "Copy style for UPS"; styles sent through the new issue form ship as `UPS - <name>.vis`, picked by `Style=<name>`
- Added the demo theme as an installable example, `examples/UPSNowPlayingDemoFS` (Playnite's default Fullscreen theme, MIT, with visualizer, Spotify and player pages), shipped as a `.pthm` on the release
- Added a song-state badge to the demo theme (live, analysing, following the song), from the control's new `SongState` property

### Fixed

- Fixed Ogg reads racing a position change: the UI thread set the reader's position on resume while the audio thread read it unlocked
- Fixed theme values freezing after a settings save (e.g. turning Radio Mode off left Spotify's title showing over game music): themes now follow the saved settings object, and now-playing is published into it again
- Fixed every timeline's position label vanishing at the start of each song: a zero position formatted as empty text, so it now reads "0:00"
- Fixed the visualizer frame being resampled in Fullscreen: Playnite's `Viewbox` scale was missed (2560 px drawn into 2133 px) and layout rounding stretched it (988 px to 988.33); it now lands 1:1 on whole pixels
- Fixed the Jukebox Fountain reading 25% softer in Playnite than in the bench: dots and the colour fringe now keep their 2050 px pixel size on wider frames

### Removed

- Removed the visualizer's test build: the F6 tuner, F8/F9 test presets and reduced-resolution renders; the test presets moved to `native/visualizer/presets/reference/`

## [1.8.10] - 2026-10-06

### Added

- Added Equalizer (EQ) (#96): a 15-band (2/3-octave, default) or 10-band graphic EQ, ±12 dB per band plus preamp and nine presets, under Live Effects and Quick Start; works without the Live Effects master switch
- Added solved EQ band gains after Spotifast's `eq.rs` (MIT): digital-bandwidth peaking filters adjusted together so every preset plays within 0.1 dB of its sliders; NAudio's `PeakingEQ` came out too narrow near the top bands
- Added experimental alternative audio-reactive visualizer sync (Advanced -> Experimental): bars, meters and glow follow the frame being heard via the device's played position, instead of the newest output block ~350 ms ahead

### Fixed

- Fixed Now Playing cover art leaking one file per song change (40,202 files, 8.2 GB on one machine); art is now content-addressed in `NowPlayingArt\`, swept with retry, and resolved off the UI thread
- Fixed a UI hang introduced by moving the art step to a worker: Now Playing settings now change only on the UI thread, since `MainView.SelectedGames` is a synchronous dispatcher call
- Fixed PSF songs going silent and spinning on end-of-song when looping or restarting; a seek to zero now reboots the engine from a zeroed state, with `psf.dll` unchanged
- Fixed failed downloads and previews giving no cause (#99): yt-dlp errors are classified (browser cookies, bot check, broken yt-dlp, network, FFmpeg, unavailable, disk) and dialogs show the reason and the real `extensions.log` path

### Changed

- Visualizer taps read settings through a live getter, so visualizer tuning now applies mid-song after a settings save instead of on the next song
- Corrected the Visualizers timer-mode text: the default mode updates about 20 times a second, not 43
- The test project builds x86 so tests can load the bundled native DLLs, matching 32-bit Playnite

## [1.8.9] - 2026-09-27

### Added

- Added Add Music Folder (desktop and controller game menus): copies a folder's top level into the game's music folder, bringing `.psflib` libraries and HES `.m3u` sidecars; existing names are skipped, never renamed

### Fixed

- Fixed Set Primary Song and Add Music File refusing chiptune and PSF files; their pickers hard-coded mp3/wav/ogg/flac and now build the filter from `SupportedAudioExtensions`
- Fixed SignalRGB, Rainmeter and YASB pausing music as external audio; added to the visible default exclusion list and migrated into existing users' lists on load

## [1.8.8] - 2026-09-19

### Added

- Added listening history (Library -> Statistics, on by default) recording time listened, play counts and top games; audible time is accumulated from pause and resume transitions, never from wall clock or player position
- Added `EnableListeningHistory` and a Clear button; history persists to `listening-history.json` beside the other side-files, versioned and written atomically
- Added PlayStation music playback (`.psf`, `.minipsf` + `.psflib`) through `psf.dll`, a first-party engine built from ares' ISC R3000 and SPU cores and aopsf's BSD HLE BIOS glue (`native/psf/`); Now Playing shows the rip's title and artist
- Added `PsfFile` (container, tags, `_lib` chain, CRC-32) with tests; the rip's `volume` tag is not applied, since it is written against Highly Experimental's half-level voice stage and would clip at hardware level

### Fixed

- Fixed idle Calm Down doing nothing when enabled from the settings dialog without a restart; the backend-swap check watched only `CalmDownModeEnabled`, so the player stayed on SDL2, which cannot host the effect
- Fixed emulated formats (chiptune, PSF) failing silently when played from a hover on the SDL2 backend; only the radio path requested the NAudio switch, so `PlayGameMusic` now requests it too

### Changed

- Renamed the Statistics page's "Total Playtime" card to "Total Track Length", which is what the figure has always been: summed file duration, not time played
- Relabelled the Gamification -> PlayniteAchievements page to Achievements (Legacy) and added a notice that PlayniteAchievements now plays unlock sounds natively; leaving both enabled plays two sounds per unlock, which UniPlaySong cannot detect
- Packaging takes `SDL2.dll` and `SDL2_mixer.dll` from `lib/` only and fails when either is missing; it used to search sibling Playnite Sound builds and other installed extensions first
- Documented every shipped DLL: `DLL-README.md` and `VIRUSTOTAL-AUDIT-<dlls>.md` beside each binary, `SHIPPED_BINARIES.md` as the package manifest, `NOTICES.txt` attributing every bundled library; `DllDocumentationTests` enforces all three

### Removed

- Removed `lib/dll/` and `lib/gme.dll`, `lib/z.dll`: copies of assemblies NuGet restores and of the RetroChiptune natives, which the packaging script no longer reads

## [1.8.7] - 2026-09-06

### Added

- Added `VizBarCount` (Live Effects -> Visualizers, 1-12, default 12) — the spectrum visualizer's four tuning tables are calibrated for 12 bars, so `BuildBars` resamples them; the mapping is the identity at 12
- Added `ShowCalmDownButton` (Media Controls, default off) — a moon button on the Desktop top panel that toggles Calm Down, matching the Fullscreen quick menu
- Added a Live Effects -> Calm Down page — `SelectedCalmDownPreset` plus sliders for cutoff, volume and transition time, which had been config-file-only and unclamped until now
- Added `CalmDownOnIdle` / `CalmDownIdleTimeoutMinutes` (default off, 10 minutes) — engages Calm Down after a stretch with no input, via a runtime-only flag so it never writes the user's own toggle
- Graduated `AutoLaunchSpotifyOnStartup` and `SpotifyExePath` out of Experimental to General -> Miscellaneous, moving their reset group with them
- Graduated `NaudioFadeInCurve` / `NaudioFadeOutCurve` out of Experimental to Live Effects -> Fade Transitions, in a collapsed Advanced section

### Changed

- Made `JingleVolume` an independent level rather than a share of `MusicVolume`, which had capped how loud jingles could get; the default is rebased 100 -> 50 so a fresh install sounds unchanged
- Moved Calm Down ahead of Visualizers in the Live Effects rail and tidied its page
- Highlighted every "restart required" note the same way — five stated it in plain body text, where the one thing the reader had to notice looked like the rest of the sentence

### Fixed

- Fixed UniPlaySong halting Playnite's own Fullscreen background music seconds after startup (Solaris [#137](https://github.com/And360red/Solaris/issues/137)) — `Mix_HaltMusic` is process-global and the jingle device prewarm reached it through `Close()`; `Stop()` now halts only when this instance owns the stream. Reported by **Charade28**, diagnosed and bisected to 1.7.2 by **And360red**
- Fixed the settings Preview buttons playing at `MusicVolume` instead of the jingle level, which only diverged once the two were decoupled this release
- Fixed saving settings reverting anything changed outside the dialog — the cached view model held the settings object loaded at startup, so `EndEdit` wrote it back over newer ones; `BeginEdit` now adopts `SettingsService.Current`
- Fixed Random Game Picker music playing over the library's own ([#95](https://github.com/aHuddini/UniPlaySong/issues/95)) — its guard sat after `ShouldPlayMusic`, leaving earlier branches free to act on playback mid-picker
- Fixed the Random Game Picker ignoring Where Music Plays ([#95](https://github.com/aHuddini/UniPlaySong/issues/95)) — the mode rule moved to `UniPlaySongSettings.AllowsMusicInMode`, shared with the coordinator
- Fixed the Music Dashboard toggle not raising the restart prompt it needs ([#95](https://github.com/aHuddini/UniPlaySong/issues/95)), and removed the live visibility handler that could never have worked

### Documentation

- Brought the developer documentation up to date with the current architecture, including the settings rail structure, the theme integration guide, and the two undocumented URI sound events

## [1.8.6] - 2026-09-05

### Added

- **`ShowSettingsSidebarButton` (General → Miscellaneous, default on).** Adds a `SiderbarItemType.Button` to Playnite's Desktop sidebar whose `Activated` calls `MainView.OpenPluginSettings(Id)` — the same call the main-menu item already uses, so it opens Playnite's own add-on settings dialog and leaves the current view alone. Returned from the existing `GetSidebarItems` override alongside the dashboard item, gated on `IsDesktop` and its own setting, with visibility following the setting live via `PropertyChanged`.
  - **Requires a restart to change.** Playnite calls `GetSidebarItems` once at startup and builds its sidebar from the result, so an item that did not exist then cannot be made to appear by flipping `Visible` later. The page raises the `SetRestartRequired` prompt, and the live `PropertyChanged` handler was removed rather than left in place implying it worked.
  - The icon is an IcoFont glyph in a `TextBlock` rather than an image, so it inherits the foreground brush and sizing a theme's sidebar template applies — a bitmap could not be restyled.

  - Adds a **General → Miscellaneous** page for General settings belonging to no single page.

- **`JingleVolume` (Gamification → Miscellaneous, default 100).** Scales every non-music sound — the completion/abandoned jingle and the external notification path (achievements, ControlUp) — on top of `MusicVolume`, via a shared `JingleService.JingleLevel` so the two playback paths cannot drift. Reported as achievement sounds being inaudible over a game for one user and too loud for another with identical settings: the only lever was `MusicVolume`, which moves the music with it, and nothing normalizes the sound files themselves.
  - Deliberately **not** scaled by Playnite's fullscreen Background Volume. Music is; jingles are not, so they still cut through in Fullscreen — and applying it here would have made every existing Fullscreen user's jingles quieter on upgrade, on top of whatever they set. One setting for all non-music sound rather than one per event: nobody asks for a completion jingle at a different level from an achievement, they ask for "the notification sounds are too loud".

### Fixed

- **Playnite crashed with "unhandled exception" — reported on every achievement unlock.** `ResyncWindowStatePauseSources` read `Window.WindowState` / `IsVisible` / `IsActive`, which `Dispatcher.VerifyAccess` permits only on the UI thread. `OnGameItemUpdated` is raised by `ItemCollection.OnItemUpdated` from `GameDatabase.EndBufferUpdate`, which runs on a background task during library imports and install-size scans — and any extension writing game records lands there too, which is why PlayniteAchievements triggered it every unlock. Because the throw happened inside Playnite's own database pipeline, Playnite reported it as unrecoverable rather than UniPlaySong catching it.
  - Latent since the radio play-through work (`a48012e`) put `ResyncWindowStatePauseSources` on the `OnGameItemUpdated` path; 1.8.5 widened the exposure by calling the same method from `SetWindowStateVerifier` before playback decisions.
  - A synchronous `Dispatcher.Invoke` would trade the crash for a deadlock — this runs inside a database write the UI thread can be waiting on. Off the UI thread the readings now come from Win32 (`IsIconic`, `IsWindowVisible`, `GetForegroundWindow`), which are callable from any thread and describe the same window; the UI-thread path is unchanged.

## [1.8.5] - 2026-09-02

### Fixed

- **Raising Playnite's Background Volume off 0 left UniPlaySong silent for the whole session, still reporting 0.** `SubscribeToFullscreenVolumeChanges` is what keeps `_playniteFullscreenVolume` live, and it was attempted once, from `OnApplicationStarted`, through `Application.Current.MainWindow?.DataContext`. Playnite raises `OnApplicationStarted` from inside `InitializeView()` — called at the end of `OpenView()`, while `CurrentNative.MainWindow` is assigned only *after* `OpenView()` returns — so a null there was ordinary, and the old code logged a warning and gave up. The multiplier then stayed frozen at its startup value: the user raised the slider, Playnite stored it correctly, and UniPlaySong went on multiplying by the zero it had photographed. Reported as "UniPlaySong keeps setting my volume back to 0". Now retried by the startup verify loop, from the window it is handed, in Desktop too, and unsubscribed on dispose (it was leaking onto Playnite's settings object).
- **Starting Playnite minimised or in the tray played music anyway.** The window state was sampled once, in `OnApplicationStarted`; a window that reaches that state afterwards — or is *born* hidden — raises no `StateChanged`/`IsVisibleChanged` to correct it, so no pause source was ever added. Re-minimising by hand worked because that is a real transition. Now polled by a startup verify timer (attachment retried up to ~30s, resync ~10s) that also reads the window Win32 is actually showing: `IsIconic`/`IsWindowVisible`, since a process the shell starts minimised (a "Run: minimized" startup shortcut) is iconic before WPF has an opinion and `WindowState` can still read `Normal`. `CompleteActivationResume` now also drops `Minimized` and `SystemTray` — a confirmed-foreground window is neither, and a source added from a state WPF disagrees with has no event coming to release it.
- **A window-state pause source added by the new startup poll could be left behind with nothing to release it.** WPF raises `StateChanged` and `IsVisibleChanged` only on a *change*, so a source added from a poll — especially from the Win32 reading, which can disagree with WPF — has no event coming to take it back. Stale, it refused every play including the transport buttons, and only an unrelated settings save cleared it. Reported against beta 1 as "it didn't play when I maximised it either; it'd start after I clicked around and opened the settings", with the log showing `Pause: SystemTray` at +2.4 s and `Resume: SystemTray removed` 55 s later on a settings save. `ResyncWindowStatePauseSources` now takes a `bidirectional` flag that also *releases* a source whose condition no longer holds (logging both readings when it does); the startup poll uses it, so a wrong reading self-corrects on the next 200 ms tick. The root fix is at the point of refusal: `MusicPlaybackService` calls an injected `SetWindowStateVerifier` immediately before letting window-state sources block playback — the service has no window to read, the host does — so a stale pause cannot silently block anything.
- **`_mainWindowHandle` and the main window's `Activated` hook sat behind the same bare `if (Application.Current.MainWindow != null)` with no retry.** When it came up empty the handle stayed `IntPtr.Zero` for the session, so every `GetForegroundWindow() != _mainWindowHandle` test read as "Playnite is not in front" and the focus-loss pause had no way back. Both now attach inside `AttachWindowStateHandlers`, which the verify loop retries.

### Added

- **Playnite's Fullscreen Background Volume now controls Spotify while Live Effects are running.** The effected Spotify stream is added to the OUTPUT mixer, deliberately past the master fader, so that fullscreen theme overlays riding the master to 0 cannot silence it — which also meant the fullscreen multiplier, riding on `_musicPlayer.Volume`, never reached it. `NAudioMusicPlayer.ExternalVolumeMultiplier` is now set unconditionally by `SetVolumeMultiplier` (unconditional because the external input plays while the game player is idle, which is exactly when that method's `IsActive` guard is false) and applied in `TargetExternalVolume`; `ExternalGateProvider.Read` already re-ramps on target change over 0.2s, so drags stay smooth. Fullscreen themes with their own volume/mute controls write that slider, so those controls now drive Spotify — joining the reverb, visualizer and Calm Down Mode already applied to it (`c932223`). Desktop was unaffected throughout: the multiplier is 1.0 there, so Music Volume already governed Spotify.
- **Zero-volume notifications for both volumes that can silence playback** — Playnite's fullscreen Background Volume (`WarnAboutZeroedPlayniteVolume`) and UniPlaySong's own Music Volume (`WarnIfUpsVolumeIsZero`, new). Each fires once per session and is **withdrawn and re-armed** via `WithdrawWarning` the moment its value rises above 0; nothing removed them before, so a user who fixed the setting was still being told it was at 0.
- **Diagnostic: `OnFullscreenSettingsChanged` logs `Environment.StackTrace` on any 1 → 0 transition of `BackgroundVolume`.** `PropertyChanged` is raised from the setter, so the caller is still on the stack. UniPlaySong has no writer for that value — pinned by `UniPlaySongNeverWritesPlaynitesVolumeItself` — so whatever appears in that trace is not it.

### Changed

- **The Desktop-mode Background Volume warning is removed.** It fired at every Desktop startup about a value that is inert in that mode, and pointed at a Playnite settings page that does not exist there — `LOCSettingsMusiVolume` lives only in `Playnite.FullscreenApp/Controls/SettingsSections/Audio.xaml`. It produced a field report from a user hunting for a "Fullscreen" tab in Desktop settings. `InitializeFullscreenSettingsRef()` is still called in Desktop so the change-watch can report a zeroing wherever it happens.
- **Notification text reduced to the condition and the fix.** Both now read as a single statement plus a path, with no explanation of the mechanism.
- **`fullscreenConfig.json` is read with `FileShare.ReadWrite`.** That file is Playnite's, and other extensions write it — PS5 Experience ducks Background Volume through it, and Playnite rewrites it on every exit. A plain `File.ReadAllText` holds `FileShare.Read` for the duration of the read, which would make a concurrent write fail with a sharing violation. UniPlaySong reads it only to resolve the active theme id and has no business risking that.

## [1.8.4] - 2026-08-25

### Added

- **Achievement sound query API for other extensions.** `UniPlaySong.ResolveAchievementSound(string rarity)` and `ResolveAchievementSounds()` report which file UPS would play and which of the three sources it came from (`UserCustom` / `Theme` / `StarterPack`), plus `fellBack`, `enabled` and `exists` — without playing anything. Backed by `JingleService.DescribeAchievementSound`, which walks the same switch as `ResolveAchievementRarityPath` and reports the branch taken, so the resolution rule is not duplicated.
  - Returns **JSON, not a UPS type**, so a caller needs no reference to `UniPlaySong.dll` and survives fields being added; `AchievementSoundApiVersion` (public const, currently 1) bumps only when an existing field changes meaning. Never throws across the reflection boundary — failures return `{"ok": false, "error": "..."}` rather than surfacing in the caller's crash log.
  - Requested by the PlayniteAchievements dev, who needs the file to mux into a composite clip. Distinct from latency: callers who only want the `playnite://` round trip removed (~10-16ms warm, ~80ms first fire — Windows resolving the URI scheme, not UPS) have had `TriggerExternalEvent` since v1.7.2.

### Fixed

- **First game after a cold start played no music, and sometimes the second one too.** `MusicFader.Switch` set the play, stop and preload actions but never cleared `_pauseAction`. `Tick` picks its branch with `_pauseAction == null && _playAction != null` for a switch, so a pause left armed from an earlier startup overlay forced a genuine song change down the PAUSE branch — which cleared only `_pauseAction` and `_stopAction` and **leaked `_playAction`**: the next track was preloaded and then silently never played. The third game onward worked because `_pauseAction` was null by then, which is exactly the reported "first one silent, second one silent, third fine" shape. `Switch` now supersedes a pending pause when it carries a play action, and the PAUSE branch discards any play action queued behind it rather than orphaning it. Diagnosed from a Mike Aniki theme report; the `_pauseAction` half was the reporter's own reading, and holds.
- **Playnite's fullscreen Background Volume at 0.00 silenced UniPlaySong with no explanation.** UPS scales its volume by that slider — which governs *Playnite's* background music, the music UPS suppresses and replaces by default — so zeroing it is the natural move for someone who wants UPS's music instead, and it muted UPS entirely. Every symptom pointed at UPS: its own Music Volume still read 50%, tracks loaded and "played", and the log was clean. The value is still honoured; UPS now raises a one-time notification naming the exact setting, and it is the first entry in the About tab's Troubleshooting card. Confirmed as the cause of a field report of "the music starts muted every time".
- **An unconfigured default music source produced silence instead of falling back.** `QuickStartProfiles.DefaultSourceIsUsable` was consulted only when *applying* a Quick Start profile — changing the source afterwards in settings went unchecked, so `CustomFolder` with no folder ever chosen simply played nothing. Now checked at playback time, substituting the bundled preset and telling the user which setting is unfinished. Deliberately tests only whether the user supplied a path or selection, never whether that path currently exists: stat-ing it would fire on a sleeping NAS or an unplugged drive and accuse a correct setup of being broken.
- **Raising Music Volume back above 0 did not resume playback until the next game switch.** `MusicPlaybackCoordinator.ShouldPlayMusic` refuses at `MusicVolume <= 0`, so zero is a playback *gate*, not a level — but `OnSettingsServiceChanged` only treated `MusicState` and `EnableMusic` as gate changes. Dropping to 0 let playback stop; raising it again set `_targetVolume` via `SetVolume`, which is a no-op when `_musicPlayer.IsActive` is false. The zero *crossing* now joins the other gate changes, and only the crossing — every volume change triggering a replay would restart the song on each drag of the slider. Guarded on `IsPlaying` so a track that survived the silent spell is made audible rather than restarted.
- **Desktop mode gave no warning that a zeroed Background Volume would silence Fullscreen.** The setting is edited from Desktop settings but only applies in Fullscreen, so the consequence arrives later with nothing connecting it to the change. Desktop now reads it at startup and warns; it still does not apply the multiplier, since desktop playback is not scaled by that slider.
- **Radio Mode with an empty pool returned into total silence.** `StartRadioPlayback` was `void` and `PlayGameMusic` returned unconditionally after calling it, so the documented safety net was unreachable — the Jukebox Quick Start profile deliberately keeps default music on for exactly this case, and control never got that far. It now returns `bool` and the caller falls through to normal playback when the radio has nothing to play.
- **Settings changes did not reach three components that captured the old settings object.** Saving settings swaps the whole object, so `MusicControl`, `MusicControlPauseGamePlayDefault` and `RandomPickerMonitor` kept acting on a stale copy — the same class of fault fixed for theme media controls in v1.5.8, with these three left latent. `OnSettingsServiceChanged` now hands them the new object.
- **`ThemeCompatibleSilentSkip` shipped on while its own UI said "Default: Off".** The backing field said `true`. Now `false`, matching what the settings screen has always claimed.

## [1.8.3] - 2026-08-22

### Fixed

- **Default music restarted from zero every time game music took over.** `wasDefaultMusic` was computed at the fade-out block, ~110 lines after an unrelated Spotify-gap guard had already set `_isPlayingDefaultMusic = false` for the incoming-game-music case — which is precisely the case the save exists to handle. The condition could never be true, so `_defaultMusicPausedOnTime` was never written. Confirmed against a field log: `Switching from default to game music. Saved position` appeared **0 times** in 8,386 lines, while `Playing default music at position` reported 0.00s every time. The state is now captured on entry, before anything can clear it.
- **Game music restarted when returning from default music.** The outgoing position was saved inside the game-music fade-out block, so it only ran on game→game switches. Leaving a game *for* default music takes the `isDefaultMusic` branch, and all six of its exits return before that block was reached. Extracted to `RememberOutgoingSongPosition` and called once, before any branch can diverge.
- The hover-settle interim plays a default track without setting both default-music flags, so bundled ambient tracks were being recorded as though they were game music. The save now decides from the outgoing **path** via `IsDefaultMusicPath`, which is true on every route by construction.

### Added

- **`ResumeDefaultMusicPosition`** (Playback → Global Overrides, default on). Off makes default music restart each time it takes over.

### Changed

- **`ResumeGameMusicPosition` now defaults to on.**

### Notes

All three fixes are the same defect in different clothes: state read where it was convenient rather than where it was still valid. In a 2,700-line method with six early returns, the reliable placement is *before anything can diverge*, not next to the code that consumes it.

## [1.8.2] - 2026-08-22

### Added

- **Resume song from last played position** (Playback → Global Overrides, default off). Leaving a game part-way through a track records where you were; coming back to that track picks up from there. Rules live in `GameMusicResumePolicy` as pure statics (`ShouldRemember`, `ResumeFrom`), so the refusal cases are testable without a player or an audio device.
  - **Marks are keyed by song path, not by game**, and that is the design rather than an implementation detail. A per-game key can only answer "which track should this game play?", which is a *selection* question — honouring it meant pinning the track and overriding Randomization → Switch Mode, so both settings on made shuffle look broken. A per-song key answers "where was I in this track?", which touches playback only. Shuffle picks freely and whichever track it lands on resumes if part of it has been heard. `SelectSongToPlay` is untouched.
  - The outgoing track is captured at the top of `PlayGameMusic`, next to `previousGameId`. The `isNewGame` branch nulls `_currentSongPath` hundreds of lines before the fade-out that reads the position off the player, so reading it at the save site yields null and the mark is silently discarded. The default-music twin never hit this because `_lastDefaultMusicPath` is a dedicated field nothing clears.
  - Guards: nothing is recorded within `MinRemainingSeconds` (5s) of the end, since resuming there plays a stub that instantly auto-advances; an ineligible track *removes* any older mark rather than letting a stale position outlive the play that set it; and chiptune is excluded because NAudio's `Play(TimeSpan)` assigns `_audioFile.CurrentTime` synchronously on the calling thread, where a GME seek costs hundreds of milliseconds to seconds.
  - Session-only, in memory, dropped with the process — matching how `_defaultMusicPausedOnTime` already behaves.

## [1.8.1] - 2026-08-22

### Added

- **Hover settle delay (Fullscreen).** A gated option under Playback → Global Overrides that defers the default→game music transition until the game selection stops changing, mimicking the PS5 dashboard. Decision logic lives in `HoverSettlePolicy` as pure static methods (`ShouldDefer`, `ClampSeconds`, `TimerSeconds`, `SecondsForSwitch`, `ShouldBridgeToDefault`) so the timing rules are testable without a dispatcher. The timer in `MusicPlaybackCoordinator` runs at `DispatcherPriority.Render` — `DispatcherTimer`'s default `Background` priority queues ticks behind UI work, which made the delay measure long under load.
  - The user-facing seconds are the *settle* window, not wall-clock. Fade-out and fade-in are additive on top, which is why a 3-second setting first measured as 4-6 seconds; `TimerSeconds` now subtracts the fade-out so the slider means what it says.
  - Game→game switches are deliberately faster than default→game: `SecondsForSwitch` branches on `fromDefaultMusic`, latched on first arm via `_hoverSettleFromDefault`. Leaving the default music waits; returning to it stays immediate.
- **Game Hover Delay Patch** (Advanced → Theme Support). A separate toggle from the PS5-Experience compat patch. Some themes drive the default↔game transition themselves rather than following `SelectedGames`, so the settle timer has no selection change to act on; this applies the delay on that path too. Requires the settle delay to be enabled.

### Fixed

- **Audio device held open for the entire session.** Three separate mechanisms conspired so that no code path could ever close SDL2's device: a throwaway prewarm probe kept a handle, `ReleaseAudioDevice` early-returned on an `_enableIdleTeardown` gate, and `_isSDLAudioInitialized` is `static` (the device is process-wide, one `Mix_OpenAudio`). Added `SDL2MusicPlayer.CloseSharedDeviceIfUnused()` — state-guarded, needs no owner — and removed the gate. `EnableCompletionCelebration` defaults to `true`, so this affected default installs, not just configured ones.
  - Whether releasing the device lets a machine sleep is hardware-dependent. On S0 Modern Standby an idle audio endpoint does not register as a sleep blocker at all, so `powercfg /requests` shows nothing either way; the release is still correct, but S0 machines were never blocked by it.
- **Idle release never fired from a minimized window.** Added `SleepCoordinator.OnWindowHidden(reason)`, wired to both minimize and hide-to-tray. Conditional on silence and no running game, unlike lock/suspend which release unconditionally — a minimize with PauseOnMinimize off is someone deliberately keeping music going, and releasing there would cut it off. Gated by the same "Release after: 0 min" that disables the idle timer, so one control still governs whether UPS releases on its own.
- **Sleep/power diagnostics split across two logs.** `[Sleep]` lines went to `UniPlaySong.log` while SDL2's device close went to Playnite's `extensions.log`, so a working release read as broken. Added `SDL2MusicPlayer.SetSleepLogger` to unify them. `IdleTick` now also logs the tick that decides *not* to release — previously silent, which made "the idle timer doesn't work" impossible to confirm or refute from a log.
- **Collapsible settings headings cropped under some desktop themes** (reported on Mythos). The collapsible bar wraps its heading in a `ToggleButton` that set only `Template`, leaving it exposed to a theme's implicit `<Style TargetType="{x:Type ToggleButton}">` — Mythos applies `Height="28"` and `Padding="12,8,12,8"`, cropping a 13.3px heading. Setting `Template` alone is not enough; an element needs an explicit `Style` to be immune. Added `UpsSectionHeaderButton`, which reproduces the plain `UpsSectionBar` metrics exactly.

### Changed

- Credits now record Mike Aniki's control template, which the v1.8.0 settings revamp was built on.

## [1.8.0] - 2026-08-21

### Changed

- **Settings window restructured into a two-level rail.** Tabs became a left rail of groups, each holding its own pages, with one `UserControl` per page under `src/Controls/Settings/`. The resulting map:

  | Group | Pages |
  |---|---|
  | About | Overview, Credits, Links, Donate |
  | Quick Start | Profiles |
  | Setup | Tools, Downloads, Automations |
  | General | Media Controls, Tagging, Performance |
  | Playback | Startup, Music Mode, Default Music, Randomization, Trigger Methods, Global Override |
  | Pauses | Common Events, External Audio |
  | Live Effects | Volume, Fade Transitions, Live Effects, Visualizers |
  | Gamification | Library Events, PlayniteAchievements, ControlUp, Miscellaneous |
  | Library | Statistics, Audio Editing, Audio Management |
  | Advanced | Theme Support, Backup, Migration, Cleanup, Debug, Experimental |
- A shared `SettingsResources.xaml` now owns every style the pages use, so spacing and type come from the design system rather than from inline attributes. Reset stays per rail group via `SettingsGroups.Map`; `SettingsResetCoverageTests` fails by name if a setting is not filed.
- **Hint scale and alignment unified across all pages.** 73 hints were overriding the indent their style already bakes in (0, 10, 20, 22, 24 and 40 against the style's 32), and 13 warnings were hand-rolled at FontSize 11 in five different hex colours rather than using `UpsWarning`. Hints are now classified by what they sit under: `UpsHint` under a toggle, `UpsHintIndented` under a child toggle, `UpsHintFlush` under anything else.
- **Sound sources use a segmented picker.** `UpsSegment` retemplates `RadioButton` as a joined button strip, so existing `EnumToBooleanConverter` bindings are untouched. Only the selected branch's controls render, via the new `EnumToVisibilityConverter`.

### Added

- **Music Mode page** (Playback) — Preview Mode lifted off Randomization, Radio Mode off Trigger Methods. Both settings already filed under the Playback reset group, so the map needed no change.
- **Miscellaneous page** (Gamification) — for settings that span events.
- **Visualizers page** (Live Effects) — the spectrum visualizer as a card+rail unit, with Icon Glow and Sidebar Glow graduated out of Experimental.
- **Chip list editor** — `UpsChip` plus add/remove commands over the existing comma-joined `ExternalAudioExcludedApps` string. Storage, its default, `SettingsService`'s migration and the split in `UniPlaySong.cs` are all unchanged; this is a view over the setting.
- **`SelectedControlUpDetectJingle` is reachable.** The setting existed and `JingleService` honoured it, but ControlUp's page hardcoded the sound's name and offered no picker.

### Fixed

- **`ApplyLiveEffectsToJingles` was gated by the wrong toggle.** It sat inside Library Events' Completed block with `IsEnabled` bound to `EnableCompletionCelebration`, so switching off the Completed fanfare disabled a setting that also governs the Abandoned jingle. Of the ten `JingleEvent` values only `Completion` and `Abandoned` reach the effects-capable path — the rest route through `IsExternalNotificationEvent` to a plain SDL2 player.
- **Achievement rarity rows were dead in two of three packs.** Every field was gated on `AchievementSoundPack == Custom`. The rows now report what each rarity will actually play, including the silent fallbacks: a theme missing a rarity, a blank custom path, and a path pointing at a deleted file all resolve to the PA Starter Pack.
- **`EnableAchievementSound` was labelled "(default / fallback)"**, describing the fallback sound while acting as the feature's master gate — `JingleService` returns before the pack chain runs.
- **Radio Mode's `CustomRotation` and `CompletionStatusPool` gave no way to see or set their pools.** They read `CustomRotationGameIds` and `DefaultMusicStatusPoolIds`, both edited on Default Music; the options now carry the live summary and name that page.
- **Toast toggles used `UpsToggleChildFlush`**, which indents 24px *and* swaps to the sub-toggle palette, so a toast read as one more sound option.
- **Section bars overriding `Margin`** lost the 10px `UpsSectionBar` puts beneath every bar — WPF replaces the whole margin, there is no per-side override.
- **Toggles carrying `Margin="0,5"`** on top of `UpsToggle`'s own spacing pushed their hints away from the labels they explain (9 sites).

### Performance

- Removed a nested `Effect` from the visualizer rail. An `Effect` renders its subtree to an intermediate surface, which both stalled scrolling and disabled ClearType inside cards; `RenderOptions.ClearTypeHint` restores text sharpness.

## [1.7.4] - 2026-08-15

> Never released on its own. These changes shipped inside 1.8.0; the 1.7.4 entry was removed
> from the installer manifest, where its download URL pointed at a release that was never published.

### Fixed

- **Preview buttons only worked once per settings-window session.** `MediaPlayer.Open()` raises `MediaOpened` only when the source actually changes, so re-opening the same URI was a no-op: the handler that calls `Play()` never ran and the second click was silent. Reopening the settings window appeared to fix it only because that built a fresh player. `PlayPreview` now calls `Close()` before `Open()`, so every click is a real source change. Affects all seven Preview buttons, since they share the one helper.

### Changed

- **Removed the "System beep" sound option** from the Games Completed, Games Abandoned, PlayniteAchievements, and ControlUp sections. It existed to bring the jingle system up and was never a sound anyone wanted.

- The enum member is **kept as a numbering placeholder** (`SystemBeep_Removed`) rather than deleted. These persist to `config.json` as integers, so removing slot 0 would turn every stored `BundledJingle` (1) into `CustomFile` and every `CustomFile` (2) into an out-of-range value — silently breaking working setups on upgrade. `MigrateSettings` maps a stored beep selection to `BundledJingle` on load, so anyone who had it selected keeps a working sound instead of silently getting nothing. `SystemBeepRemovalTests` pins both the numbering and the fresh-install defaults.

- Note: this does not touch the download-completion notification beep, which is a separate feature.

## [1.7.3] - 2026-08-14

### Fixed — YouTube 403 on some videos

- **YouTube downloads that failed with a 403 now retry once with `player_client` pinned, and succeed.** For some videos YouTube negotiates the `tv` client, serves an m3u8/251 stream, then refuses the media fetch. It surfaces two different ways depending on the path: full downloads report `unable to download video data: HTTP Error 403`, while previews report an *ffmpeg-side* 403, because `--download-sections` hands the googlevideo URL to ffmpeg, which carries none of yt-dlp's session context. Pinning `youtube:player_client=android,ios,web` makes YouTube serve a progressive format (18) that downloads cleanly.

- **Structured as a fallback rather than always pinning.** Pinning is not free: with cookies present it collapses to web-only and provokes the nsig JS challenge, which fails outright without a JS runtime (Deno/Node). The first attempt keeps the negotiation that already works for the large majority of videos; only the videos YouTube actually refuses pay for a second attempt. `DownloadSong` is now a wrapper over `TryDownloadSong(..., forceClientPin)`.

- The retry is skipped — with the reason logged — when it could not possibly help: user cancellation, missing yt-dlp/ffmpeg, or no-cookie mode (where the primary attempt already pins the clients, making a retry byte-identical).

- **Diagnosis note:** this presents as "Download from URL is broken while Download Music works", but both features share one downloader. The variable is the *video*, not the feature — a refused video fails from either entry point. It shows up in the URL dialog first because that is where an arbitrary link is pasted, rather than picked from a playlist search.

### Fixed — Download from URL validation

- **URL validation is a separate yt-dlp call built in `DownloadFromUrlViewModel`, and it carried none of the downloader's protections.** It never passed `--extractor-args` in any mode, so validation could be refused for a video that then downloaded fine — which is why this reported as "Download from URL is broken while Download Music works". It now pins clients on the same terms as the downloader and applies the same primary-then-fallback retry.

- **Cookies were honoured for only two of the six cookie modes.** Validation handled Firefox and CustomFile; a Chrome, Edge, Brave, or Opera user with cookies configured had them silently dropped here while the downloader used them. All six are handled now, via one `BuildVideoInfoArguments` helper.

- **The validation process inherited Playnite's working directory** while the downloader explicitly runs from yt-dlp's own folder. yt-dlp resolves relative paths and temp files against that directory, including the temporary copy `--cookies-from-browser` makes of the browser cookie database. Now consistent with the downloader.

### Changed

- Download logging now names which attempt produced the file: `[primary]` or `[via fallback: player_client pinned]`, alongside the existing format tag. Fallback entry, success, failure, and each skip reason are logged too, so a rising share of fallback use — the signal that YouTube has shifted again — is visible in a debug log instead of silent.

- Failed URL validation now logs the full command and working directory, matching what the downloader already logged on failure. Diagnosing these 403s stalled repeatedly because this path logged only the error text: there was no way to see which options were actually sent, or where the process ran — the two things that differ between a standard and a portable install.

## [1.7.2] - 2026-08-13

### Added — ControlUp Events

- **`playnite://uniplaysong/controlup/detecttrigger` URI command, plus a ControlUp Events section in the Gamification tab.** Requested by the ControlUp plugin, which detects the controller and fires the URI fire-and-forget; UniPlaySong only plays the sound. Namespaced by source plugin then event (`controlup/{event}`), matching the `playniteachievements/{rarity}` precedent rather than inventing a second convention, so ControlUp can add events later without another handler shape.

- **Settings:** `EnableControlUpDetectSound` (off by default), `ControlUpDetectSoundType` (`SystemBeep` / `BundledJingle` / `CustomFile`), `SelectedControlUpDetectJingle`, `ControlUpDetectSoundPath`. Follows the master-achievement config pattern, not the per-rarity pack chain — there is one ControlUp event, so the pack machinery doesn't apply.

- **One bundled sound, not a preset list:** "Coin Pickup" (Pixabay, see `NOTICES.txt`), shipped under a new `controlup` category in `Jingles/jingles.json` alongside the existing `celebration` / `abandoned` / `achievement` categories. The category filter is what keeps this sound out of the other pickers and theirs out of this one. Since the choice is bundled-or-custom, the UI shows a label rather than a dropdown; `GetControlUpJingles()` still returns the category, so a picker can come back if a future event ships several sounds. `SelectedControlUpDetectJingle` defaults to the bundled file, and both `JingleService` and the preview command fall back to the first `controlup` entry when a stored selection is empty (settings written before this shipped), so what Preview plays is always what the event plays.

- **Debounce (250 ms)** in `ExternalControlService.HandleControlUp`. Sized at 1000ms while the URI was the only entry point and connect bursts the only concern; reduced once the hotkey path reached the same handler, where a full second silently swallowed a deliberate press landing shortly after a controller connect — plugging in a controller and immediately pressing the hotkey is ordinary use, not a burst. 250ms still dwarfs the millisecond-scale repeats a flaky USB port or Bluetooth re-pair produces. Deliberately not tied to the sound's length (~2s for the bundled clip): `PlayExternalSound` stops the previous sound before starting the next, so a retrigger cuts the first off by design rather than overlapping it. Controller connect events burst — a flaky USB port, a controller waking from sleep, Bluetooth re-pairing — and ControlUp deliberately doesn't throttle its side, so without this one physical reconnect becomes a stutter of overlapping dings. Uses `Stopwatch`, not `DateTime`: a wall-clock change (NTP, DST) must not swallow a real fire or wave a burst through. Placed at the URI boundary rather than in `JingleService`, which is also called from trusted internal paths (completion/abandoned) that must not be throttled.

- **Playback path:** routes to the lightweight SDL2 external player, never the NAudio Live-Effects pipeline — same rationale as achievement sounds (a short notification ding over a running game, no reverb/visualization, avoids the ~130 ms Live-Effects setup latency). `JingleService.IsAchievementEvent` was renamed `IsExternalNotificationEvent` to stay honest now that it gates more than achievements.

- Unknown or missing event segments no-op without notifying, so a future ControlUp that adds events can't make this build play the wrong sound or spam an "Unknown command" notification on every controller connect.

### Performance

- **First external notification sound now fires in ~1ms instead of ~147ms.** `PrewarmJinglePlayer` only warmed the completion/abandoned player; external sounds (achievement unlocks and now ControlUp) ride SDL2's process-wide device, which that prewarm opens *only* when the jingle player is itself SDL2 — with Live Effects on it builds NAudio and opens a WASAPI endpoint instead, leaving SDL2 cold. The first ding then paid ~110ms of device-open plus ~30ms of first-decode setup. `PrewarmExternalPlayer` now warms both at startup, off the hot path.
- Measured, not estimated: 147ms cold → 32ms with the device warmed → 1ms with the decoder warmed too. The decode cost is per-process, not per-file (a second, different file loads in 0ms), so one warm-up covers every external sound. The probe player is disposed immediately — SDL2's shared device is never closed by a secondary holder (issue #81), so the warmth outlives it.

### Added — direct entry point for integrating plugins

- **`UniPlaySong.TriggerExternalEvent(string source, string eventName)`**, an in-process alternative to the `playnite://uniplaysong/...` URI for plugins that already run inside Playnite. Measured: `Process.Start` on the URI costs ~10-16ms warm and ~82ms on the first fire of a session, before Playnite even dispatches it. A caller resolves the plugin via `PlayniteApi.Addons.Plugins` and invokes by reflection, so neither side references the other's assembly and both stay independently versioned. Primitive-only signature for the same reason.

- Routes to the same handlers as the URI rather than duplicating them, so the debounce, the settings gate, and the unknown-event behavior are shared — both entry points cannot double-fire, and a caller mixing them (or falling back mid-burst) still gets one sound. Returns `true` when the source was recognised and routed — including when the user's sound setting is off, since a retry over the URI would hit the same gate — and `false` for an unknown source, which is the caller's signal to fall back for older UniPlaySong builds.

- Hardened both handlers against a null event segment: reachable from the in-process path, where the URI could only ever produce non-null strings, and a throw would surface in the *caller's* event handler on their UI thread.

### Fixed

- **The audio device was never prewarmed for users who enabled only a notification sound.** Both prewarm call sites (startup and the post-idle/lock/suspend rewarm) gated on `EnableCompletionCelebration || EnableAbandonedSound`, but `PrewarmJinglePlayer` also opens SDL2's shared device for external notification sounds. Anyone running just the achievement or ControlUp sound — with completion and abandoned off — never prewarmed, so every fire paid the full cold cost (~110ms device open + ~30ms first decode on top of the output buffer), and paid it again after each idle teardown closed the device. Both gates now route through `AnySoundFeatureWantsPrewarm()`, which lists every feature that plays through `JingleService`. This predates the ControlUp work: achievement-only users have been paying it since the achievement sounds shipped.

- `PrewarmGateTests` maps every `JingleEvent` to the setting that enables it and fails if any event's setting is missing from the gate, so a future event can't silently reintroduce the cold path.

### Added — Audio Buffer Size (Experimental)

- **Audio buffer size is now selectable in the Experimental tab; the default is unchanged at 2048.** The prewarm above got `Play()` returning in ~1ms, but `Mix_PlayMusic` only queues to SDL's audio thread — the chunk must still fill before anything is heard, and that buffer is the real floor on audible latency. Measured at 44100Hz on this codebase: 2048 ≈ 45ms to first audible sample, 1024 ≈ 19ms, 512 ≈ 9ms. Each halving doubles how often the audio thread must wake, so lower is more responsive and more prone to crackling on a loaded machine.

- Offered as 512 / 1024 / 2048 / 4096 / 8192 with the measured latency in each label. 2048 remains the default and the pre-v1.7.2 behavior — the trade is exposed, not made for the user, because the same device carries continuous music during gaming where a dropout is worse than latency. Applies on the next audio-device open (a Playnite restart, or after idle teardown).

- The value feeds `Mix_OpenAudio` directly, where an unacceptable argument fails the device open and silences *all* audio for the session, so `SetAudioBufferSamples` falls back to the default on anything that isn't a power of two in 256–8192, and a test pins every dropdown option to that contract.

## [1.7.1] - 2026-08-08

### Added — Quick Start

- **A Quick Start tab, third after About and Setup, that configures playback in one click.** Five tiles per mode, each a distinct way of listening rather than a bundle of checkboxes — variations differing by a single setting are page-level checkboxes instead, which is what keeps the count down.

  | Fullscreen | Desktop |
  |---|---|
  | Hover Preview, Short Clip (PS3 style) | Hover Preview, Short Clip (PS3 style) |
  | Hover Preview, Full Track | Hover Preview, Full Track |
  | Select to Play | Background Mode (Default Music) |
  | Huddini Showcase | Huddini Showcase |
  | Radio Mode (Random Game Music) | Radio Mode (Random Game Music) |

  Desktop has no **Select to Play** because `PlayOnlyOnGameSelect` is gated on `GetActiveFullscreenView()`, which returns null in Desktop — the trigger cannot fire there at all, so the page shows the asymmetry rather than faking it.

- **Applying writes only the keys a profile declares.** Volume, tool paths, pause rules and effects are untouched, so trying a profile cannot discard configuration tuned by hand. It confirms first, naming what will change. `ActiveQuickStartProfile` persists the tile *id* (not its name, so renaming a tile does not orphan existing installs), which lets the page show `ACTIVE` or `MODIFIED` once an owned setting drifts. Apply, snapshot and drift-detection are all reflection-driven off the declared key list, so adding a key to a profile needs no matching code elsewhere.

- **Undo, and Reset to my settings.** Undo steps back one apply. Reset steps back to the settings from before the *first* profile of the session and clears the active profile — it restores across the union of every key any profile can write, since otherwise Background Mode's `EnableMusic = false` would survive a reset triggered from a different tile. The baseline is persisted (`QuickStartOriginalSettings`), because holding it in memory meant a Playnite restart between two applies made the second capture read already-profiled settings as though they were the user's.

- **Four page-level checkboxes** — installed-games-only, keep-playing-during-games, Spotify as the radio source, and Live Effects reverb (`StylePreset.HuddiniRehearsal`). All read from the live settings rather than opening blank, and a profile that declares one of these for itself keeps its own choice rather than being overridden by an unticked box.

### Fixed — Quick Start

Found while building it; each would have produced silence or a wrong-sounding profile:

- **Radio with an empty pool left nothing playing.** `StartRadioPlayback` returns without playing when its pool is empty, so a Jukebox profile that also switched default music off gave silence with no explanation. Every profile now keeps default music on as the safety net, and an unconfigured default source (`CustomFile`/`CustomFolder` with no path, `CustomRotation`/`CompletionStatusPool` with no list) falls back to `BundledPreset` rather than enabling a fallback that is itself empty.
- **`EnablePreviewMode` and `RandomizeOnMusicEnd` were unowned**, and both persist — so a tile silent about them inherited whatever was last set, and two users applying the same tile heard different things. Every profile now declares both. Hover Short Clip sets `RandomizeOnMusicEnd = false` so its clip loops, which is what makes it read as a console menu rather than jumping to another song from the same game.
- **The installed-only checkbox broke Radio Mode.** In the radio branch, `MusicOnlyForInstalledGames` makes radio *yield* to installed games with music, stopping the mix that tile exists to provide. Radio Mode now forces it off.
- **Ambient Background was not ambient** — it let game music take over on selection, making it behave identically to Hover Preview beside it. Reworked into Background Mode, which switches game music off so the bed is uninterrupted.

### Changed — Settings UI

- **New Setup tab** collecting the two external tools UPS shells out to. `YtDlpPath` and `FFmpegPath` were split across the Downloads and Editing tabs, so a new user had to find two unrelated screens before anything worked. Both controls moved wholesale; the tabs they left keep a one-line pointer. Setup deliberately has **no Reset button** — these are machine-specific paths the user had to locate, and `ResetSettingsToDefaults` already preserves them for that reason. Six cross-references elsewhere (including the About tab's install guides) said "set its path in the Editing tab" and now point at Setup.
- **Tab order** is now About, Setup, General, Playback, Pauses, Gamification, Live Effects, Editing, Downloads, Theme Support, Migration, Backup, Toast Notifications, Cleanup, Experimental — orientation and setup first, then everyday settings, with Downloads beside Editing and Backup beside Migration.
- **Collapsible sections** added where tabs were flat walls of controls: General (Media Controls (Desktop), Music Library Tagging, Performance), Playback (Random Game Picker), Editing (Bulk Actions, File Management), Downloads (Download Automations, Library Automations), Migration (Import, Export), Cleanup (Delete Actions, Cleanup). On Cleanup, Reset Settings and Factory Reset stay expanded, and on General so does Troubleshooting — those are what someone arrives looking for when something is wrong.
- **Migration**: Directory Locations moved from the bottom of the tab to above the actions, since knowing where files live is context you want before choosing an import or export.
- **Controls moved to where they belong.** Play Music State, Automatic Playback on First Launch and Do not play music on startup move from General to the head of Playback (uncollapsed — they decide *when* music plays at all). The theme/trailer video pause option moves from Pauses to Theme Support, next to the other theme video setting. Each one's reset assignment moved with it, so no tab resets a control that is no longer on it.
- **Renamed sections**: "Window State" → "Window Focus" (Pauses); "Completion Celebration" → "Games Completed Status", "Abandoned Status" → "Games Abandoned Status", "Achievement Unlock Sounds" → "PlayniteAchievements Unlocks" (Gamification); "Music Status Tags" → "Music Library Tagging" (General).

### Fixed

- **The Experimental tab's Reset button skipped three of its own settings.** `EnableMediaKeyControl`, `NaudioFadeInCurve` and `NaudioFadeOutCurve` are bound to controls on that tab but were never assigned by its handler, so pressing Reset left them untouched. Defaults read off a fresh `UniPlaySongSettings` by reflection rather than transcribed by eye: `false`, `Quadratic`, `Cubic`. An audit of all nine handlers against the 246 persisted settings found no other drift — 191 assignments, otherwise correct.
- **`PauseOnTrailer` was reset by two handlers that did not own it.** Both the Playback and Pauses handlers assigned it although the control only ever appeared on Pauses; it now belongs to Theme Support alone, with its control.

### Performance

- **Song loading moved off the UI thread.** Building a decoder costs real file I/O — a field log measured `Load: 192ms total (Reader=191)` for a long MP3 — and it was paid on the UI thread at the moment of the switch, which is exactly when Fullscreen navigation is busiest. `IMusicPlayer.PreLoad` now runs on a worker via `MusicPlaybackService.SchedulePreload`, so `Load()` claims a reader that is already built. Both backends' preload slots are lock-guarded for the cross-thread handoff, which also fixed a latent use-after-free in `SDL2MusicPlayer.Load` (it freed `_preloadedMusic` and then assigned that freed pointer to `_music`; unreachable only because `Close()` zeroes `_music` first).
- **The no-fade start path warms up too.** "Initial playback with fade-in" has no outgoing track, so no fade-out window exists for the preload to run in and it called `Load()` cold. This is the path the Spotify radio takes when it yields to a selected game on entering Fullscreen Details view. It now builds the reader on a worker and marshals back to the UI thread for the mixer wiring. A `_playbackGeneration` token — bumped by `PlayGameMusic`, `Stop` and `FadeOutAndStop` — drops a warm-up that lands after the user has navigated on, and the player instance is re-checked so a backend swap mid-warm-up cannot start on the wrong player. With no dispatcher (tests, headless) it runs the original synchronous body.
- **Fade timers no longer outrank rendering and input.** `MusicFader._fadeTimer` (20/sec) and both backends' `_rampTimer` (~60/sec) ran at `DispatcherPriority.Normal` (9), above `Render` (7) and `Input` (5), for the duration of every fade — and a fade fires on every game switch. Now `Input` and `Render` respectively. Safe because both ramps derive progress from wall-clock elapsed time (`DateTime.Now - _rampStartTime`) rather than a tick count: a delayed tick yields a coarser volume step but the same completion time and final volume. `NAudioMusicPlayer` needed no change (per-sample ramping on the audio thread, no dispatcher timer); `MediaElementsMonitor` is deliberately untouched.

### Fixed

- **A backend swap left the outgoing `MusicPlaybackService` alive and running.** The swap captured the old instance only to read `UserHasManuallyStartedThisSession`, then reassigned the field. The old *player* was disposed a few lines above; the old *service* never was, and it has no `Dispose`. It owns four dispatcher timers — `_previewTimer`, `_songEndFadeTimer`, `MusicFader`'s fade timer and `CrossfadeCoordinator`'s 500ms poll — and a started `DispatcherTimer` is held by the Dispatcher's timer list, a strong reference. Any orphan with one still ticking was never collected and kept driving the player disposed during the swap. Not limited to the Live Effects / Visualizer / Crossfade toggles: `HandlePlayerSwitchForFormat` fires the same swap on the GME auto-switch, during ordinary library browsing. New `MusicPlaybackService.Shutdown()` stops all four and is called on the outgoing service at both swap sites.
- **`SongMetadataService` never detached from the service it left.** `ResubscribeToService` attached to the new service but not away from the old one, and subscribed with a lambda (`_ => ClearCurrentSongInfo()`) that cannot be passed to `-=`, so detaching was impossible even in principle. Combined with the orphan above, the old service carried on driving metadata extraction and the work per song change multiplied with every swap. Named handler plus an explicit detach. The detach is deliberately *not* skipped when the service is unchanged — `ResubscribeToService` doubles as the "refresh cached info" entry point and callers rely on that; detach-then-attach is idempotent, so it guards double-subscription anyway.

### Changed

- **Normal-use logging is now gated behind Enable Debug Logging.** With debug off, UPS was still writing ~580 always-on call sites into Playnite's *shared* `extension.log`, which every extension writes to. New `Common/GatedLogger` wraps `ILogger` and drops Trace/Debug/Info/Warn when the gate is off; `Error` always passes. Gating happens at the logger rather than the call sites because only 9 of the 209 `Logger.Info/Debug/Warn` sites live in a class that also holds a `FileLogger` — routing them individually would have meant threading a second logger through roughly forty classes. One line changed per file, 74 sites. `FileLogger.Info` is gated too, so `UniPlaySong.log` keeps WARN and ERROR; `Warn` stays ungated there deliberately, since it is our own low-volume file and support keeps that signal. New `FileLogger.Lifecycle()` carries the version banner past the gate, because a report against an unknown build cannot be acted on. Uses the existing `FileLogger.GlobalDebugEnabled` gate, which reads true while unset, so early-startup logging is unchanged. Net with debug off: `extension.log` 580 → 372 sites (errors only), `UniPlaySong.log` 256 → 107 (warn + error).
- **Two regions lifted out of `UniPlaySong.cs`** (6,598 → 6,242 lines), chosen by measuring how many plugin fields each reaches into rather than by size alone. Music Migration (235 lines, 3 methods, touched only `_api`) → `Services/MigrationProgressRunner`; its migration and delete flows were near-identical copies differing only in result mapping and summary wording, and now share one implementation. Default Song Pool (155 lines, 2 methods) → `Services/SongPoolProvider`; its two switch statements repeated the same four gathering strategies with one-word differences, which is how `CompletionStatusPool` gets added to one pool and forgotten in the other. `SongPoolProvider` resolves `_fileService` through a lambda rather than capturing it, because the plugin rebuilds that service when the music path changes. The plugin keeps thin delegating wrappers: the migration methods are public because `UniPlaySongSettingsViewModel` calls them through the plugin, and the pool methods are registered as delegates at three separate points. Six new tests cover the folder-backed pools, the v1.5.8 radio-folder fallback, and the both-pools invariant — 141 tests total.
- One user-visible string: the delete cancellation dialog now reads "Delete was cancelled." rather than "Delete operation was cancelled."

### Added — Hidden achievement tier

- **A sixth achievement rarity, Hidden, for secret unlocks**, sitting between Ultra-Rare and Capstone. Fired by Playnite Achievements as `playnite://uniplaysong/playniteachievements/hidden` — note the segment is `hidden`, not `hiddenachievement`, because that is the command name PA's developer chose; the other five keep the `{rarity}achievement` pattern. Themes supply it as `audio/Achievements/hidden.[ext]` — any of `.mp3`, `.ogg`, `.wav`, `.flac`, first match wins — and the theme status line counts N/6 rather than N/5. The bundled default is `PAStarterPack/hidden.mp3`; the bundled pack is MP3 throughout for size, while theme authors keep the full choice of format. `src/Services/JingleService.cs`, `src/Services/ExternalControlService.cs`, `src/Common/PlayniteThemeHelper.cs`, `src/Services/BundledJingleService.cs`, `src/UniPlaySongSettings.cs`, `src/UniPlaySongSettingsViewModel.cs`, `src/UniPlaySongSettingsView.xaml`, `src/UniPlaySongSettingsView.xaml.cs`.
- **A badge for the new tier** (`src/Images/Achievements/badge-hidden.png`), rendered to match the existing set: flat geometric shape, diagonal metallic gradient, transparent background, 128x128. A star with the question mark knocked out of it, so it reads as "secret" without reusing another tier's artwork. The five existing badges are Justin Delano's PA artwork; this one is generated rather than taken from that set.
- Inserting `AchievementHidden` mid-enum is safe here — `JingleEvent` is runtime dispatch only and never serialized, unlike the settings enums Playnite persists as integers.

### Changed — About tab

- **Retired two stale known issues.** The Windows 11 toast-blur entry (added v1.5.0) described a break that no longer reproduces — blur works again — so it was warning users about nothing. The autosuspend quirk ran four sentences of audio-session detail and promised a fix in "a future v1.5.x patch", two minor versions stale; it is now two lines, why it happens and exit Playnite when you step away. The v1.5.0 Known Issues entry is left in place as a record of what was true then.
- **Active Theme Music explains the requirement, not its history.** The entry walked through the v1.5.2 `background.mp3` → `UPS_BackgroundAudio` rename, why Playnite's own player forced it, and the helper button. Now: the theme needs a `UPS_BackgroundAudio` file, so ask its developer to add one if you want the option.
- **Dropped "theme developers" framing from the Theme Support tab intro** and the supported-themes footer. Addressing developers in a user-facing settings tab implied the options were not for the person reading them; the "do not change these unless a theme tells you to" guidance carries the useful part.
- **Removed Solaris from Officially Supported Fullscreen Themes.**
- **Added a Thanks box** — Mike Aniki for the ANIKI REMAKE integration and the theme-integration features it drove, Justin Delano for the PlayniteAchievements integration, and bug reporters. Kept separate from Bundled Music Credits, which is track licensing.
- **What's New now lists 1.7.1.** The box is hardcoded rather than read from the manifest, so it still showed v1.7.0 items. Five entries against the manifest's eighteen: the fourteen settings-tab entries are one story to a user, so they collapse to a single line and the manifest keeps the per-tab detail.

## [1.7.0] - 2026-07-27

### Added

- **Radio Mode can play through a game session ("Pause Exception").** New opt-in setting `RadioPlaysThroughGames` (default off, Pauses tab, nested under Pause on Game Launch): while a game is running and Radio Mode is what's playing, the game-session pause sources are suppressed and the radio keeps going. Applies to both radio branches — the UPS pool and Spotify.

  A game launch raises six pause sources, not one (`GameStarting`, `FocusLoss`, `Minimized`, `SystemTray`, `Idle`, `ExternalAudio`), and `_isPaused` is a flat `_activePauseSources.Count > 0`, so suppressing only `GameStarting` would have left five others pausing the radio. Rather than guard the ~12 call sites that add them, a single guard at the shared `AddPauseSource` / `AddPauseSourceImmediate` choke point consults a pure static rule (`RadioPlayThroughPolicy.ShouldSuppress`) and returns early. Because three consumers read `IsPaused` — the radio start guard, radio auto-advance, and Spotify's `lifecyclePaused` in `SpotifyControlService.RecomputeCore` — one guard covers pool radio and Spotify radio without touching any of them.

  Scoping is `_gameSessionActive && RadioPlaysThroughGames && RadioModeEnabled && (_isInRadioMode || SpotifyRadioMode)`. That last term is what keeps the exception off game-specific music: when radio yields to an installed game's own music, `_isInRadioMode` goes false and normal pausing resumes. `Manual`, `SystemLock`, `Video`, `ThemeOverlay`, `Dashboard`, `Jingle`, `NsfPreview`, `Settings` and `ViewChange` are never suppressed. `ClearAllPauseSources` was deliberately left untouched — its preservation list already contains exactly the sources the guard prevents from entering the set, so the sweep is a no-op during a play-through session.

  `PauseSource.GameStarting` could not be reused as the "is a game running" signal (it is gated by `PauseOnGameStart` and is itself suppressed), so `MusicPlaybackService` gained an explicit `_gameSessionActive` flag driven unconditionally from the game lifecycle edges. `src/Services/RadioPlayThroughPolicy.cs` (new), `src/Services/MusicPlaybackService.cs`, `src/Services/IMusicPlaybackService.cs`, `src/UniPlaySong.cs`, `src/UniPlaySongSettings.cs`, `src/UniPlaySongSettingsView.xaml`.

- **`RadioPlaysThroughGames` is theme-bindable** via `{PluginSettings Plugin=UniPlaySong, Path=RadioPlaysThroughGames, Mode=TwoWay}`. No control class or `AddCustomElementSupport` entry needed — `AddSettingsSupport` already exposes every public settings property. Documented in `docs/dev_docs/Theme%20Support/THEME_INTEGRATION_GUIDE.md`.

### Fixed

- **"Play Only on Game Select" did nothing while Radio Mode was on.** Both radio branches in `PlayGameMusic` return early — Spotify radio suppresses UPS and returns, pool radio starts/continues the pool and returns — and both sit *above* the `PlayOnlyOnGameSelect` gate in the normal-playback path, so the setting was structurally unreachable whenever radio was enabled, for either radio type. Radio is the browsing/ambient layer, exactly the role default music plays when radio is off, so the intended shape is: List view → radio, Details view → the selected game's music, back to List → radio resumes. A new pure `RadioGameSelectPolicy` (mirroring `RadioPlayThroughPolicy`) decides the yield and both branches consult it before returning; pool radio clears `_isInRadioMode` so backing out to List restarts it. For Spotify, an explicit `IsRadioYieldedToGameMusic` flag feeds `SpotifyControlService`'s `lifecyclePaused`, so Spotify ducks out and — because UPS owns that pause — `SpotifyRadioDecision` resumes it on List return; that reuses the existing seam instead of injecting Spotify into `MusicPlaybackService`, the dependency inversion behind the old launch-freeze. The flag is deliberately *not* inferred from `IsPlaying`: by the `IMusicPlayer.IsActive` invariant that counts a paused-mid-playback song as active, so a stale loaded song would have held Spotify paused indefinitely. `src/Services/RadioGameSelectPolicy.cs` (new), `src/Services/MusicPlaybackService.cs`, `src/Services/IMusicPlaybackService.cs`, `src/Services/Spotify/SpotifyControlService.cs`.
- **The same song replayed on every Details-view entry under radio + "Play Only on Game Select".** `forceRandomizeOnDetailsEntry` was gated on `_isPlayingDefaultMusic`, which is false when *radio* rather than default music is the browsing layer, so randomization never armed and `SelectSongToPlay` fell through to its alphabetical `FirstOrDefault()` branch. The radio yield now arms it too; `RandomizeOnEverySelect` still gates the actual pick. `src/Services/MusicPlaybackService.cs`.
- **Taskbar thumbnail buttons and media keys controlled UPS instead of Spotify.** Both share the `OnMediaKey*` handlers, which drove `_playbackService` directly and predate `ActiveMediaService`. With Spotify as the radio source UPS's own player is suppressed but still loaded, so pressing play started UPS game music *alongside* Spotify and next/previous skipped UPS songs rather than Spotify tracks. A narrow Spotify branch now routes through `ActiveMediaService`, keyed on the same `IsSpotifyActive` signal `ResolveSource()` uses; when Spotify is not active the handlers fall through to the original UPS logic unchanged, guard included. (Routing *everything* through `ActiveMediaService.PlayPause()` silently drops the `IsPlaying || IsLoaded` guard, which pins a sticky `Manual` pause when pressed with nothing loaded — hence the narrow branch.) `src/UniPlaySong.cs`.
- **The taskbar play/pause icon showed the wrong state, and lagged, while Spotify was the source.** It read UPS's player, so it sat on "Play" during audible Spotify playback; and it was subscribed only to UPS playback events, which Spotify's play/pause never raises, so it refreshed only when some unrelated UPS event happened to fire. It now reports whichever source is active (Spotify via the client's cached, non-blocking `IsSpotifyPlaying`), including on first attach, and the taskbar subscribes to `SpotifyControlService.NowPlayingChanged`. Marshalled with `BeginInvoke` — `ThumbButtonInfo.ImageSource` requires the UI thread, and a synchronous marshal from an SMTC callback thread can deadlock against a UI thread inside `Recompute` — and unsubscribed in teardown. `src/UniPlaySong.cs`.
- **Live Effects on Spotify produced static/dropouts when the Fullscreen theme stalled.** With effects on you no longer hear Spotify — it is ducked to 2⁻¹⁰ and the audible output is UPS's own NAudio pipeline replaying the captured stream, so the effected output is only as smooth as UPS's audio path inside Playnite's process. The native WASAPI capture buffer was the binding constraint at 200 ms: the capture loop hands PCM to a *managed* callback, so any managed stall (a gen2 GC pause, a heavy theme view load) blocks that thread, WASAPI overflows, and the overflowed audio is discarded at the source where no downstream buffer can recover it. Raised to 5 s, matching OBS win-capture-audio — capacity, not latency, since packets are still delivered as they arrive — and the managed ring went 250 ms → ~1 s so it can accept the catch-up burst when a stalled callback unblocks. `native/SpotifyLoopback/SpotifyLoopbackCapture.cpp`, `src/Common/SpotifyLoopbackClient.cs`, rebuilt `src/Audio/Native/SpotifyLoopback.dll` (x86, exports verified).
- **`ExternalAudio` pausing died for the rest of the session after an aborted game launch.** Playnite's `GamesEditor.cancelStartup()` and its start-exception catch both clear `IsLaunching` without ever setting `IsRunning`, and raise `OnGameStartupCancelled` rather than `OnGameStopped` — so a session flag cleared only on the `IsRunning` falling edge and in `OnGameStopped` stayed stuck true. The signal it replaced self-healed by accident (`GameStarting` is not in `PreservedOnClear`, so any song start or game switch swept a stranded one); the new flag had no such net. Since the external-audio game-exclusion gate now keys on the session, a stuck flag silently disabled `PauseOnExternalAudio` until a game session completed normally. Added a third lifecycle branch for `IsLaunching` falling with `IsRunning` still false; verified dormant on normal launches because `Controllers_Started` sets `IsRunning=true` and `IsLaunching=false` in a single `Database.Games.Update`. Also covers the `Controllers_Stopped` / `CancelGameMonitoring` stop-during-launch shapes. `src/UniPlaySong.cs`.
- **A launched game's own audio was treated as external audio when `PauseOnGameStart` was off.** The exclusion gate tested `HasPauseSource(GameStarting)`, which is never added for those users, so they got no exclusion at all. Now keys on `IsGameSessionActive`. Pre-existing bug, surfaced while making the gate survive the new suppression. `src/UniPlaySong.cs`.
- **The game-exit window-state resync could add pauses the user had opted out of.** `ResyncWindowStatePauseSources` re-adds the sources the guard suppressed, but gated only `FocusLoss` on its setting — `Minimized` and `SystemTray` were added unconditionally, unlike every other add site in the file. Now gated on `PauseOnMinimize` / `PauseWhenInSystemTray`. The resync runs on every game exit regardless of the new feature, so this reached users who never enabled it. `src/UniPlaySong.cs`.
- **Toggling a setting could take effect only intermittently.** `MusicPlaybackService._currentSettings` was assigned in exactly one place — inside `PlayGameMusic` — so after a settings save (which swaps the whole settings object) the service read a stale snapshot until the next game selection re-drove playback. Added a narrow `RefreshSettings` seam called from `OnSettingsServiceChanged`, which re-points the pointer and does nothing else; deliberately not fixed by widening the `musicSettingsChanged` diff set, which would have restarted the radio track as a side effect. Same settings-object-swap stale-capture class as the v1.6.9 `SettingsService` fix. `src/Services/MusicPlaybackService.cs`, `src/Services/IMusicPlaybackService.cs`, `src/UniPlaySong.cs`.

### Performance

- **Playnite could take seconds to shut down, worsening the longer the session ran.** Two compounding costs on the *unconditional* shutdown path (`OnApplicationStopped` → `RestoreSpotifyForExit`), both of which hit users who never touch Spotify. First, the restore loop could never confirm without a Spotify session — `GetSessionVolume` returns its `0f` fallback when none is found, making `now >= restore * 0.9f` unsatisfiable — so every shutdown burned all 12 attempts: 300 ms of sleeps plus ~70 full multi-device COM enumerations. `SetMuted` already reports whether any session was found, so it now bails immediately when there is nothing to restore. Second, `VisitSpotifySessions` called `Process.GetProcessById` for every audio session on every active render device purely to filter by name: that opens a process handle per session and never disposes it (a leaked handle per session per enumeration) and throws for the dead PIDs of expired sessions, which accumulate the longer Spotify runs — a plausible mechanism for the "slower the longer it's been open" reports, and a tax on every duck, read and cache refresh at runtime too. Spotify's PIDs are now resolved once per enumeration into a `HashSet` (those `Process` objects disposed) and matched by integer, with an early return when Spotify isn't running at all. `src/Common/SpotifyAudioSession.cs`, `src/Services/Spotify/SpotifyLiveEffectsHost.cs`.
- **Choppy Spotify audio on game switches with Live Effects on.** v1.6.9 made `SetSessionVolume` enumerate every active render device × every Spotify session over COM (~90 ms on an active session) and added a duck re-assert on every coordinator `Evaluate`. Those compound: while Spotify radio is active `RecomputeCore` raises `NowPlayingChanged` on *every* `Recompute`, which drives `Evaluate`, so a game switch fired a burst of re-asserts — each costing two full enumerations (the `GetSessionVolume` read plus the `SetSessionVolume` write). The first duck still applies immediately; redundant re-asserts are now capped at one per 5 s, so an output-device switch spawning a fresh unducked session still self-heals within an interval instead of re-ducking on every event. `src/Services/Spotify/SpotifyLiveEffectsHost.cs`.

### Changed

- The red "Keep this ON for normal UPS behavior" warning under Pause on Game Launch now renders above the new checkbox rather than below it, and its closing sentence points at the new option instead of telling users to disable the parent — the workaround it described is what this release replaces. `src/UniPlaySongSettingsView.xaml`.

## [1.6.9] - 2026-07-25

### Added

- **Live Effects on Spotify now work on Windows 10 (version 2004 / build 19041+), not just Windows 11.** The WASAPI process-loopback capture UPS uses is *documented* as build 20348+, but it's actually present and usable since Windows 10 2004 (shipped projects like OBS win-capture-audio rely on this) — so the OS gate (`OsCapabilities.SupportsProcessLoopback`) was lowered from 20348 to 19041. Capture start still fails gracefully (stays dry, no doubled audio) if a given machine's process-loopback path doesn't actually work, so the lower floor is safe. The "unsupported Windows" notification now names 19041/2004 as the requirement. Tester-confirmed on Windows 10 22H2 (19045). `src/Common/OsCapabilities.cs`, `src/Services/Spotify/SpotifyLiveEffectsHost.cs`, `src/UniPlaySong.cs`.

### Fixed

- **Saving settings silenced Spotify Live Effects (and blanked the now-playing display).** Any settings save — even toggling debug logging — muted the effected Spotify output until a Playnite restart. Root cause: `SettingsService.UpdateSettings` swaps in a brand-new settings object on every save and carried none of the `[JsonIgnore]` runtime state forward, so now-playing fields AND the overlay/video gate flags (`ThemeOverlayActive` / `VideoIsPlaying`) reset to defaults; an overlay-heavy theme then re-stranded a gate flag true on the live object, and the external-source gate (`TargetExternalVolume`, read live per buffer) ramped Spotify to zero. Runtime `[JsonIgnore]` state is now carried across the swap (by reflection, so every runtime flag is covered), making a save transparent to runtime state. Also fixes now-playing blanking on save and the broader "settings-swap resets runtime state" class. `src/Services/SettingsService.cs`.
- **"Songs start and end endlessly" / play-stop churn around song switches.** A song's natural EOF landing inside a switch's fade window advanced playback a second time — the fader's deferred switch-play and `OnMediaEnded` both started the next song, double-loading (one starts, is immediately `Close()`d, another loads). `MusicFader` now exposes `IsSwitchInFlight` (a play action armed but not yet run) and `OnMediaEnded` bails while a switch is in flight, so the switch owns the transition. `src/Players/MusicFader.cs`, `src/Services/MusicPlaybackService.cs`.
- **Music didn't always resume after exiting a game.** `OnGameStopped` cleared stale window-state pause sources (FocusLoss/Minimized/SystemTray) on a single next-tick re-poll, which could miss a slow focus/window settle (Steam Big Picture, borderless games, driver hitches) and strand a pause. It now retries briefly (200 ms × ~3 s) until the window genuinely settles active/visible/un-minimized. `src/UniPlaySong.cs`.
- **The audio device could be torn down while a game was running.** The idle sleep coordinator only checked whether music was audible, so with "Pause on game start" (or any pause during a game) the device released mid-game after the idle threshold — worst with controller-only sessions, which read as idle to Windows' keyboard/mouse-only idle detection. That wasted teardown/rebuild and broke clean resume on game exit. The coordinator now holds the device open while any game is running (a running game keeps Windows awake anyway). `src/Services/SleepCoordinator.cs`, `src/UniPlaySong.cs`.
- **Live-effects preset changes now apply to Spotify without a restart.** Changing a Style / Reverb / chain-order preset while effecting Spotify rebuilds the effected output in place (the effect chain is otherwise baked when effected output starts). `src/Services/Spotify/SpotifyLiveEffectsHost.cs`, `src/UniPlaySong.cs`.

## [1.6.8] - 2026-07-22

### Fixed

- **Game music restarted from 0:00 (or wedged paused) around focus changes.** With "Pause on focus loss" enabled, returning focus to Playnite restarted game music from the beginning instead of resuming — or playback stayed paused with the top-panel play button dead. Three stacked defects: (1) SDL2's `Pause()` dropped `IsActive`, so `RemovePauseSource`'s resume logic couldn't tell a paused song from a loaded-but-never-started one and took the `Play()` (restart) branch — NAudio was immune because `_logicallyPaused` counts as active, which is why Spotify/effects users never saw it; SDL2 now has NAudio-parity logical pause (`_isPausedMidPlayback`). (2) `MusicFader.FadeIn()` never cleared the fader's `_isPaused`, so `HasPendingPlayAction` went stale-true and fired zombie load+plays on later pause-source removals. (3) A `FocusLoss` source stuck by the sibling-window activation guard (Win32 focus in a WebView2/sibling HWND) could never be cleared by top-panel or URI play, which removed only `Manual` — explicit play now clears `FocusLoss` too. Masked until v1.6.3: the issue-#89 hook-steal bug killed SDL2 music after one track, hiding the broken resume path. Invariant going forward: `IMusicPlayer.IsActive` must include paused-mid-playback on every backend. `src/Services/SDL2MusicPlayer.cs`, `src/Players/MusicFader.cs`, `src/Services/MusicPlaybackService.cs`, `src/Services/ExternalControlService.cs`.
- **Preview mode could restart a song audibly while paused.** The preview timer keeps running through a focus-loss pause (unlike manual pause); its tick now checks the pause state before restarting/randomizing. Was a latent NAudio bug, would have surfaced on SDL2 with the logical-pause change.
- **Live Effects on Spotify could duck the wrong Spotify audio session (unmuted/doubled audio).** `SpotifyAudioSession` enumerated only the DEFAULT render endpoint and acted on the first name-matching session — but Spotify can own several sessions at once (one per output device it has touched, per child PID, plus expired leftovers) and the live one isn't always on the default device (headset/DAC/virtual devices on gaming PCs). The duck could land on a dead session, report success, and effected output would start over unducked raw Spotify. Writes (mute/duck/volume) now apply to EVERY Spotify session on EVERY active render device; reads prefer the actively-rendering session. The coordinator also re-asserts the duck on every evaluate — an output-device switch mid-effects spawns a fresh session at that device's stored volume (unducked) that nothing previously re-ducked; the saved restore level is preserved across re-asserts. New regression test; 115/115 pass. `src/Common/SpotifyAudioSession.cs`, `src/Services/Spotify/SpotifyEffectsCoordinator.cs`, `src/Services/Spotify/SpotifyLiveEffectsHost.cs`.

### Improved

- **Unsupported-Windows notice for Spotify effects.** "Apply Live Effects to Spotify" and Calm Down on Spotify require per-app audio capture — Windows 10 build 20348+, which in practice means Windows 11. On older builds the OS gate silently never engaged: Spotify played dry at full mixer volume while the user believed effects were on (seen in the wild on a Windows 10 19045 gaming PC). UniPlaySong now shows a one-time error notification explaining the limitation when the settings ask for effects-on-Spotify on an incapable OS. `src/Services/Spotify/SpotifyLiveEffectsHost.cs`, `src/UniPlaySong.cs`.

### Fix Attempt

- **Fix attempt (pause on focus loss): music sometimes didn't auto-resume after a long absence.** Intermittent residual of the focus-loss fixes above: manual play always recovered it, proving the stranded pause source was `FocusLoss` — `OnApplicationActivate` never cleared it. Two mechanisms: (1) `Application.Activated` can fire while `GetForegroundWindow()` still reports the previous app's HWND for a few ms (foreground-transfer race, worse after long absences), tripping the v1.5.3 sibling-window guard; (2) the guard's bail was permanent — `Application.Activated` never re-fires for within-app focus returns, so activation landing on a Playnite-owned sibling window stranded `FocusLoss` until a clean unfocus/refocus cycle. Fix attempt: the guard now starts a bounded re-verify (100ms × 20) that clears the pause once the main window is genuinely foreground (giving up after ~2s so the Keyboard Launcher stays paused — issue #79 preserved), the main window's own `Activated` event is also wired to the handler (it does fire on within-app returns), and a genuine deactivation cancels any pending re-verify. `src/UniPlaySong.cs`.
- **Fix attempt (issue #87): auto-download failures now name the affected games.** The library-update / game-install auto-download summary notification only reported counts ("Failed: 2"), giving users nothing to act on. Failures now list the failed game names (capped at 8, "+N more" beyond that) with a retry hint, and the notification uses the Error type when anything failed so it stands out in Playnite's notification panel instead of blending in as Info. Awaiting reporter confirmation. `src/UniPlaySong.cs` (`AutoDownloadMusicForGamesAsync`).
- **Settings-dialog reopen crash (silent Playnite kill).** Reopening UniPlaySong settings after a save could freeze and kill Playnite with nothing in the logs. Root cause: the "Search Hint Database" radio pair — two RadioButtons in one group, both TwoWay-bound to `UseCustomHintsDatabase`, one through `InverseBooleanConverter`. WPF's radio-group uncheck pushed an inverted value back through `ConvertBack`, the setter re-raised `PropertyChanged` for the unchanged value, and the two bindings ping-ponged until the 1 MB UI stack overflowed (0xc00000fd — uncatchable, hence no log; the only inverse-bool radio pair in the plugin, since `EnumToBooleanConverter` returns `Binding.DoNothing` on uncheck). Fix: the inverse-bound radio is now `Mode=OneWay` (the direct radio's TwoWay binding is the group's sole writer) and the setter is equality-guarded. A permanent depth-guard tripwire (`Common/CrashProbe.cs` + guarded `OnPropertyChanged` in settings and view model) now breaks and logs any future notification loop instead of crashing. `src/UniPlaySongSettingsView.xaml`, `src/UniPlaySongSettings.cs`.
- **Settings-window subscription leak.** WPF doesn't reliably raise `Unloaded` when Playnite closes the settings window, so the now-playing preview's `PropertyChanged` subscription — and through it the whole closed view — leaked on every reopen. The subscription is now also released on the host window's `Closed` (idempotent with `Unloaded`). `LoadSettings` also re-assigns through the `Settings` property instead of the backing field, so the discarded settings object is unsubscribed rather than leaked. `src/UniPlaySongSettingsView.xaml.cs`, `src/UniPlaySongSettingsViewModel.cs`.

### Docs

- **Clarified theme achievement-sound filenames.** Themes providing per-rarity sounds must name the files with the exact one-word rarity basenames in `audio/Achievements/` — `common`, `uncommon`, `rare`, `ultrarare`, `capstone` (`.wav/.mp3/.ogg/.flac`). The lookup matches the basename exactly (case-insensitive), so a separator breaks it: `Ultra-Rare.wav` / `Ultra Rare.wav` do NOT match and that rarity silently falls back to the PA Starter Pack sound. This only affects `ultrarare` (the sole multi-word rarity) — some theme packs shipped `Ultra-Rare.wav` and lost only that tier ("4/5 recognized"). Rename to `ultrarare.wav`. The rarity's user-facing display label stays "Ultra-Rare" (matching Playnite Achievements); only the file basename is one word. `docs/dev_docs/features/ACHIEVEMENT_SOUND_INTEGRATION.md`.

## [1.6.7] - 2026-07-17

Prepare UniPlaySong to integrate with the new upcoming plugin, **FullReel**.

### Improved

- **URI pause/play now controls Spotify when it's the active radio source.** `playnite://uniplaysong/pause` previously paused only UPS's own (silent, in radio mode) player, leaving Spotify to the external-audio detector — so integrations like FullReel couldn't reliably silence music. `pause` now routes to Spotify via a new `SpotifyControlService.ManualPause()` (explicit, not a toggle) that sets the manual-pause hold; `play` clears it via `ManualResume()`. `src/Services/ExternalControlService.cs`, `src/Services/Spotify/SpotifyControlService.cs`.

### Fixed

- **Spotify no longer auto-resumes over a held URI pause.** The radio-mode lifecycle state machine converted an external-audio blip (e.g. pausing a FullReel video) into a "UPS-owned pause" and dutifully resumed Spotify when the blip ended — trampling the held pause. The radio path now goes fully hands-off while the manual hold is set, and ManualPause/ManualResume sync the radio state so the machine never "owes" a resume afterward.

## [1.6.6] - 2026-07-14

### Fixed

- **Fixed lag issues involving Spotify being opened during specific conditions.** With Spotify radio mode active and Spotify auto-launched by UniPlaySong (not already running), the UI hitched every ~2 seconds. Root cause: the 2s Spotify recompute ran on the UI thread and, through the now-playing snapshot, did two full WASAPI session enumerations (`SpotifyAudioSession.IsMuted()` + `GetEffectiveVolume()`) per tick — ~90ms while Spotify was actively playing (an idle/paused session was fast, hence the play-only symptom). Now the session mute/volume is cached (one enumeration for both, ~1s TTL, refreshed off the UI thread; the getter never blocks), and the cache is invalidated on our own mute/duck so the theme icon still updates immediately. `src/Common/SpotifyAudioSession.cs`, `src/Services/ActiveMedia/ActiveMediaService.cs`.

### Performance

- **Cut the theme-stutter surface in Spotify mode.** The external-audio detector no longer resolves a process name for every audio session every poll tick (it read the peak meter first and only resolved a name on a session that actually tripped, via a 30s pid→name cache) — that per-session `Process.GetProcessById` was a 300-1500ms poll on hook-heavy machines. The now-playing publisher's track dedup now actually fires (it was comparing against a field `Publish()` overwrites), so a same-track SMTC tick no longer wrote a fresh album-art PNG + republished every ~2s. TopPanel icon/panel refresh and the capture ring-buffer copies were also trimmed. `src/Common/AudioSessionDetector.cs`, `src/Common/SpotifyLoopbackClient.cs`, `src/Services/NowPlayingPublisher.cs`, `src/DeskMediaControl/TopPanelMediaControlViewModel.cs`.

### Changed

- **Spotify handed back to Windows on exit + smoother effect transitions.** On Playnite close, Spotify is unconditionally unmuted and its volume restored (read-back confirmed so the change lands before the process dies) — it could previously be left ducked/muted. The engage pop is gone (120ms duck-settle + ring flush before effected output starts). External-audio pause now works in Spotify mode (Spotify's own session is excluded at detection instead of skipping all detections, so real external audio still pauses Spotify radio). `src/Services/Spotify/SpotifyLiveEffectsHost.cs`, `src/Services/NAudioMusicPlayer.cs`, `src/UniPlaySong.cs`.

## [1.6.5] - Unreleased

### Added

- **Live Effects, Calm Down, and the Spectrum Visualizer now work on Spotify audio (opt-in; Windows 10 build 20348+).** Previously reverb/EQ and the visualizer only touched UPS's own game/radio music — Spotify was control-only (SMTC transport commands, never captured). UniPlaySong can now capture Spotify's isolated PCM at the Windows level and run it through the **same** NAudio effect/visualizer chain as game music, with no theme changes required.
  - **Known limitation — no skip fade.** Skipping a Spotify track produces an instant cut, not a fade: Spotify changes the track at its own source and the capture is continuous, so UPS never sees a track boundary to fade across (inherent to capturing an external app — not fixable from the UPS side). Radio mode/source switches are likewise instant handoffs (dry Spotify or the other source must take over immediately). Pause/resume fade normally.
  - **Capture path.** A bundled native `SpotifyLoopback.dll` shim uses Windows **Process Loopback Capture** (`ActivateAudioInterfaceAsync` + `AUDIOCLIENT_PROCESS_LOOPBACK_PARAMS`, `INCLUDE_TARGET_PROCESS_TREE` on Spotify's window PID) to pull Spotify's clean, isolated output with no virtual audio cable, no driver, and no admin. `SpotifyLoopbackClient` (P/Invoke + ring buffer) → `SpotifyCaptureSampleProvider` (an `ISampleProvider` seam, resampled/format-normalized to the mixer's 44100Hz stereo float) → `NAudioMusicPlayer.LoadExternalSource`, which feeds the external provider through the existing `EffectsChain` / `VisualizationDataProvider` / persistent mixer. No `SongEndDetector` is inserted on the external path (a live capture stream never ends). Feasibility proven end-to-end 2026-07-12 — see `docs/archive/SPOTIFY_LIVE_EFFECTS_FEASIBILITY.md`.
  - **Effects safety invariant.** For the EFFECTS case, hearing both Spotify's raw output *and* the effected version would double the audio, so `SpotifyEffectsCoordinator` enforces: **Spotify's dry output is muted iff UPS is producing effected output for it**, and it **auto-unmutes on any stop** — effects disabled, capture stops/dies, or UPS closes. The dry-output mute reuses the existing `SpotifyAudioSession` (`ISimpleAudioVolume.SetMute`, the same Windows audio-session mute as the v1.6.4 theme-mute work). The VISUALIZER case mutes nothing — it reacts to Spotify (dry or effected) with Spotify still audible.
  - **Opt-in surface.** New `ApplyLiveEffectsToSpotify` setting (Live Effects tab, default OFF, only usable when Live Effects is enabled). The visualizer-on-Spotify has **no** separate toggle — it couples to the existing Spectrum Visualizer setting. Below Windows 10 build 20348 the feature is unavailable (Process Loopback Capture unsupported); it fails soft to dry Spotify + no effects/viz.
  - **Calm Down Mode on Spotify.** Calm Down now applies to Spotify on its own — the coordinator wants effected output when Live-Effects-to-Spotify **OR** Calm Down is enabled, so a user can muffle Spotify without turning on reverb. The external chain carries its own `CalmDownProcessor` (the game-music one is pre-master, which the external source bypasses).
  - **Mute is a −60 dB duck, not a hard mute.** The process-loopback tap sits *post* session-volume, so hard-muting Spotify would silence the capture too. Effects mode ducks Spotify's session to 2⁻¹⁰ and the capture provider restores level with a power-of-2 makeup gain (+2 dB perceived-loudness match vs dry), captured as 32-bit float. Ring-flush + clamp guard the duck→un-duck transition against a level blast.
  - **Shared-mixer routing + pause/resume fades.** The effected source goes through the same persistent mixer as game music, on a **post-master output mixer** so game-music pause sources (fullscreen theme overlays especially) can't silence it. It carries its own per-input `SmoothVolumeSampleProvider` so pause/resume and start/stop fade using the user's configured curves + durations, plus a theme-overlay/video gate. Track skips and radio mode/source switches are instant handoffs (see the known limitation above — UPS has no track boundary to fade across for a Spotify skip). Top-panel visualizer/peak/skip react to the Spotify-aware state in radio mode.
  - **Cross-cutting guards.** Every effects-host `Evaluate` runs off the UI thread (the capture handshake can block for seconds, stalling the theme when Spotify opens mid-session). Idle audio-device teardown (issue #81) no longer releases the device while effected Spotify is audible (`isAudible` counts `IsEffecting`); lock/suspend shut the host down + unmute Spotify and rebuild on resume.
  - Files: `SpotifyLoopback.dll` (native shim, new), `src/Common/SpotifyLoopbackClient.cs`, `src/Audio/SpotifyCaptureSampleProvider.cs`, `src/Services/Spotify/SpotifyEffectsCoordinator.cs`, `src/Services/Spotify/SpotifyLiveEffectsHost.cs`, `src/Services/NAudioMusicPlayer.cs` (persistent output-mixer + `LoadExternalSource`/`StopExternalSource`), `src/Common/SpotifyAudioSession.cs` (`SetSessionVolume`/`GetSessionVolume`), `src/DeskMediaControl/TopPanelMediaControlViewModel.cs`, `src/UniPlaySong.cs` (off-thread evaluate, idle/lock/suspend integration), `src/UniPlaySongSettings.cs` (`ApplyLiveEffectsToSpotify`), Live Effects-tab UI. Design/feasibility: `docs/archive/SPOTIFY_LIVE_EFFECTS_FEASIBILITY.md`.

## [1.6.4] - Unreleased

### Fixed

- **Theme mute button now restores the previous volume instead of jumping to 100%.** A theme's media-control mute button (e.g. Aniki ReMake, which routes through its helper to UniPlaySong's `ToggleMute`) muted to 0 but *unmuted* to a hardcoded 100% — so a mute/unmute cycle left UPS radio/game music blaring at full volume and wiped Calm Down ("night mode") attenuation, which read as "the mute button is broken." Now the exact pre-mute volume is captured and restored on unmute (it already includes the user's Music Volume setting and any Calm Down attenuation); it falls back to the target volume, never a hardcoded 100%. `src/Services/ActiveMedia/ActiveMediaService.cs`. Tester-confirmed on Aniki ReMake media controls.
- **Theme mute button now works for Spotify too.** When Spotify was the active source the mute button did nothing — SMTC (the media-key API UPS uses to control Spotify) is transport-only and has no mute/volume command. UniPlaySong now mutes Spotify at the Windows audio-session level (`ISimpleAudioVolume.SetMute`) — the same system-level mute as Spotify's Windows Volume Mixer entry — by finding Spotify's render session (it runs several processes but exactly one owns the audio session). The mute icon flips correctly because the Spotify snapshot now reports the real session volume (0 when muted) instead of a hardcoded 0 that made a volume-based icon show "muted" permanently. New `src/Common/SpotifyAudioSession.cs`; `src/Services/ActiveMedia/ActiveMediaService.cs`. Fail-soft if Spotify isn't running. Verified live end-to-end (mute/unmute round-trips).

### Added

- **`ActiveMediaIsMuted` theme binding.** Themes can now bind their mute icon to an explicit muted-state property (`{PluginSettings Plugin=UniPlaySong, Path=ActiveMediaIsMuted}`) instead of inferring it from `ActiveMediaVolume == 0` — volume also reads 0 during fades/pauses, which flashed the icon. Recommended alongside using the `playnite://uniplaysong/togglemute` URI as the primary mute path (a stable public contract) rather than reflecting into UPS internals. `src/UniPlaySongSettings.cs`, `src/Controls/ActiveMediaViewModel.cs`. See the Theme Integration Guide.

## [1.6.3] - Unreleased

### Fixed

- **Game music stopped after one song on the SDL2 backend (issue #89).** With Live Effects/Visualizer/Crossfade all off (the default SDL2 backend), music would play the first track and then go silent — no loop, no advance — with nothing in the log at the point of failure. Root cause: `Mix_HookMusicFinished` is a single process-global SDL2 callback, but each `SDL2MusicPlayer` installed it in its constructor. Since v1.5.10 a jingle player is prewarmed ~3s after startup (for completion/achievement sounds, on by default), and constructing that second SDL2 instance *stole* the music-finished hook from the main player — whose `MediaEnded` then never fired, so `OnMediaEnded` (loop/advance) was never called. The flaw was latent pre-1.5.9 (a jingle only constructed the second player when it actually fired — rare); the 1.5.10 unconditional prewarm made it universal for SDL2 users. Fixed by installing the hook once with a static dispatcher that routes to every live instance (each gated on its own `_isActive`, and SDL2 has a single music stream so exactly one handles it), and deregistering instances on `Dispose` so the achievement-sound path no longer leaves the hook pointing at a disposed player. `src/Services/SDL2MusicPlayer.cs`. Tester-confirmed on the SDL2 backend.
- **Constant pause/resume feedback loop with Sunshine (game streaming host).** On PCs running Sunshine, music would rapidly pause/resume (~once per second) and could end up stuck. Sunshine's audio-capture session mirrors the system's output level, so UniPlaySong's own music read back through the "Pause when other audio plays" detector as *external* audio: UPS plays → Sunshine's session peaks → detected as external → pause → silence → resume → repeat. Added `sunshine` + `sunshinesvc` to the default External Audio excluded-apps list (Pauses tab) — visible and user-editable, injected into existing users' lists on load via the settings migration (same mechanism that added Wallpaper Engine in v1.3.8). `src/UniPlaySongSettings.cs`, `src/UniPlaySongSettingsView.xaml.cs`, `src/Services/SettingsService.cs`. Tester-confirmed on a Sunshine host.

### Added

- **External-audio detection now logs the triggering process.** Every "External audio detected" debug line now names the process whose audio session tripped the threshold (`External audio detected (source: X), pausing`). This makes "my music keeps pausing/resuming" reports self-diagnosing — the culprit (a game-streaming host, audio-enhancement suite, browser, etc.) is named directly, and points the user at the excluded-apps list. `src/Common/AudioSessionDetector.cs` (`IsExternalAudioPlaying` now returns the detected process name), `src/UniPlaySong.cs`.

## [1.6.2] - Unreleased

### Fixed

- **"Pause music when other audio plays" stopped working while game music played, if Spotify was your Default Music source.** The external-audio detector's Spotify exemption — which correctly ignores Spotify's own audio so it doesn't pause-oscillate when Spotify IS the active music — was gated on the bare `SpotifyActive` runtime flag. That flag can strand `true` (a theme's Quick Access mode-toggle, e.g. Aniki ReMake, sets it and no recompute clears it while a game's own music plays steadily). With Spotify set as the Default Music source, that stale flag made UPS treat *any* external audio (a browser, video, etc.) as "expected Spotify audio" and skip the pause entirely — so alt-tabbing to other audio no longer ducked your game music. Fixed by gating the exemption on whether Spotify is *genuinely the audible source* rather than the raw flag: `SpotifyActive && (IsPlayingDefaultMusic || SpotifyRadioMode)`. This covers **both** ways Spotify plays — the default-music gap (game has no music) and Spotify Radio Mode — so its own audio never triggers the pause-oscillation, while a game's own music correctly leaves external audio (browser, video) pausing again. `src/UniPlaySong.cs`. Tester-confirmed.

## [1.6.1] - Unreleased

### Fixed

- **Theme play/pause icons stayed stuck on the pause glyph in UPS (game music) mode.** The unified `ActiveMedia` snapshot fed the theme-bindable `ActiveMediaIsPlaying` property from the raw backend flag (`IsPlaying` → `_musicPlayer.IsActive`), which stays `true` through a *logical* pause — UPS pauses via pause sources + the fader riding volume to 0, but the NAudio persistent mixer keeps the stream active. So a theme's play/pause button bound to `ActiveMediaIsPlaying` (e.g. Aniki ReMake's media controls) never flipped after pausing UPS game music; Spotify was unaffected because it reports its true SMTC playback state. Fixed by gating the snapshot on the logical pause state (`IsPlaying && !IsPaused`) so `ActiveMediaIsPlaying` reflects an actual pause across every UPS pause path. `src/Services/ActiveMedia/ActiveMediaService.cs`. Tester-confirmed with Aniki ReMake.

## [1.6.0] - Unreleased

### Fixed

- **Music could resume behind the lock screen after Win+L (issue #81 regression).** `PauseSource.SystemLock` was never added to the `ClearAllPauseSources()` preservation list — every other environmental source (FocusLoss, Minimized, Idle, ExternalAudio, Video, ThemeOverlay, Dashboard) was preserved, SystemLock was the lone omission. So if any of the ~12 `ClearAllPauseSources()` call sites fired while the session was locked (a deferred-play trigger or auto-advance race at the lock boundary), the lock-pause was silently dropped, the clear path called `_fader.Resume()`, and audio restarted behind the lock screen — reopening the audio device the #81 teardown had released and blocking Windows auto-suspend again. Fixed by adding `SystemLock` to the preserved set. Safe: every unlock path already calls `RemovePauseSource(SystemLock)` unconditionally (a no-op when absent), so preserving it can't cause a stuck pause. `src/Services/MusicPlaybackService.cs`.

### Changed

- **Pause-source housekeeping (code cleanup, no behavior change).** `ClearAllPauseSources()` now derives its preserved set from a single `static readonly HashSet<PauseSource>` (`PreservedOnClear`) via `RemoveWhere`, replacing 9 hand-typed `if (Contains) Add` blocks + a clear/re-add dance; `HasWindowStatePauseSources()` uses `Overlaps(WindowStateSources)`. Adding a pause source no longer means editing two hardcoded lists. Separately, the two verbatim-duplicated recovery branches shared by `RemovePauseSource` / `RemovePauseSourceImmediate` — interrupted-switch resume and deferred-game trigger — were extracted into `TryResumePendingPlayAction` / `TryTriggerDeferredPlayback`; the fade-vs-instant resume mechanics stay inline and explicit. First slice of the refactoring roadmap (Phase 0). `src/Services/MusicPlaybackService.cs`.

### Added

- **Auto-launch Spotify on startup (Experimental, opt-in).** When Spotify is the active Radio Mode or Default Music source and the Spotify desktop app isn't running, UniPlaySong launches it on Playnite startup so music can begin. Gated on the source being Spotify; off by default (Experimental tab). UPS never closes Spotify.
  - **Multi-strategy launch (Win32 + Microsoft Store).** Store Spotify has no launchable fixed `.exe` path (`WindowsApps\...` is version-pinned + execution-protected), so `SpotifyLauncher.LaunchSpotify` tries strategies in order until one works: a file path (user-set `.exe`/`.lnk`, or auto-scan of `%APPDATA%\Spotify\Spotify.exe` + the `%LOCALAPPDATA%\Microsoft\WindowsApps\Spotify.exe` alias) → the `spotify:` URI protocol → the Store AUMID via `explorer.exe shell:AppsFolder\SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify` (version-independent; the package family is machine-constant). The **launch decision** uses `Process.GetProcessesByName` (process check), not SMTC availability, so a running-but-no-session Spotify is never double-launched.
  - **Auto-minimize + focus restore.** Spotify has no "start minimized" option, so after launch UPS finds its main window (Win32: owned by a Spotify process; Store: `ApplicationFrameWindow` class hosted by `ApplicationFrameHost.exe`) and minimizes it so it doesn't cover Playnite. In **Fullscreen**, minimizing hands focus to the desktop, so UPS re-asserts the Playnite window as foreground using `AttachThreadInput` (to beat Windows' foreground-lock) and keeps re-asserting each tick through the theme-intro/overlay focus churn (~15-20s) until Playnite is confirmed foreground.
  - **Threading + engage.** All blocking work (launch + a 15s watch loop with `Thread.Sleep`) runs on the Spotify worker thread — never the UI thread or under the recompute lock (respects the `8e1f2e4` launch-freeze deadlock class). The watch has two decoupled goals: ENGAGE when the SMTC session registers (standard `Recompute()` sends Play; a single failure toast at the 10s mark if no session), and MINIMIZE whenever the window appears (Spotify's session usually registers before its window renders on a cold start). Fires once from `OnApplicationStarted` after `_appStarted`.
  - Files: `src/Common/SpotifyLauncher.cs` (new), `src/UniPlaySong.cs`, `src/UniPlaySongSettings.cs` (`AutoLaunchSpotifyOnStartup` + `SpotifyExePath`), `src/Services/Spotify/SpotifySmtcClient.cs` (`PostToWorker` passthrough), Experimental-tab UI. 8 `SpotifyLauncher` unit tests.

### Changed

- **"Theme Compatible Login Skip" moved from the General tab to the Theme Support tab.** It's a theme-compatibility workaround (only for fullscreen themes that don't natively support UPS), so it now lives with the other theme options. No behavior change; its per-tab reset moved from `ResetGeneralTab_Click` to `ResetThemeSupportTab_Click`. `src/UniPlaySongSettingsView.xaml(.cs)`.
- **Settings moved between tabs.** Two settings changed tabs (find them in their new home): **"Theme Compatible Login Skip"** moved from **General → Theme Support** (it's a fullscreen-theme workaround, so it lives with the other theme options; its per-tab reset moved from `ResetGeneralTab_Click` to `ResetThemeSupportTab_Click`). **"Pause music when idle"** moved from its own "Idle Detection" section into the **System Events** section (still within the Pauses tab; the standalone Idle Detection header was dropped). No behavior change for either — only their location.
- **Settings renamed / regrouped (same tab).** The Pauses tab's **"Audio Awareness"** section was renamed **"External Audio"**. Within the Playback tab, the Random Game Picker section moved up under Song Randomization, and "Keep Same Default Track On Game Switch" now sits above "Auto-advance Default Music on song end" (cross-reference text updated to match). In the Editing tab, Format Conversion moved up to sit directly below the FFmpeg path. In the General tab, Music Status Tags moved above Media Controls. Purely UI — no settings removed.
- **Collapsible settings sections (`Expander`).** Dense/advanced sections are now collapsible (native WPF `Expander`, collapsed by default) so tabs are easier to scan — expand only what you need. Now covers most tabs: Playback (Volume — new header added — Fade Effects, Preview Mode, Song Randomization), Live Effects (all 11 effect sections: filters, Slow, Stereo Widener, Chorus, Bitcrusher, Tremolo, Reverb, Output Gain, Effect Chain Order, Advanced Reverb Tuning), Gamification (Completion Celebration, Abandoned Status, Achievement Unlock Sounds), Pauses (System Events, Window State, External Audio), Editing (Normalization Settings, File Naming), Downloads (Cookie Source, Search), Theme Support (Theme Developer Options). Expander header text uses the same white/semibold styling as the other section headers. No settings bound to the Expanders, so per-tab and global resets are unaffected. `src/UniPlaySongSettingsView.xaml`.

## [1.5.10] - 2026-07-03

### Added

- **Switch Radio Mode — theme-bindable UPS ↔ Spotify radio source toggle (v1.5.10).** `RadioMusicSource` is global, so switching between a UPS-pool radio and Spotify radio previously required the Desktop settings dialog. New `SwitchRadioMode` bool property (`[JsonIgnore]`; `false` = last UPS pool, `true` = Spotify) lets a Fullscreen theme flip the source live via `{PluginSettings Path=SwitchRadioMode, Mode=TwoWay}`. Source-switch only — it does not turn Radio Mode on/off; the change re-routes immediately when Radio Mode is already on (via a new `RadioMusicSource` branch in `OnSettingsServicePropertyChanged` that mirrors the proven `RadioModeEnabled` handler — Spotify path stops the UPS pool + `Recompute()` engages Spotify; UPS path `Recompute()` disengages Spotify + `StartRadioPlayback`), otherwise it's stored for the next time radio turns on. Returning off Spotify restores the user's last UPS pool (`LastUpsRadioSource`, persisted). Switching Spotify→UPS-pool while the user's *default-music* source is also Spotify used to pause Spotify then immediately force-resume it: `StartRadioPlayback` sets `IsPlayingDefaultMusic=true`, and the gap-fill `SpotifyControlService.ComputeActive` (`DefaultMusicSource==Spotify && IsPlayingDefaultMusic`) re-resumed Spotify on the re-entrant recompute — fixed by treating Spotify as inactive whenever UPS is in radio mode (`IsInRadioMode`), and pausing on disengage based on `IsPlaying` rather than the internal `_isActive` flag. Requested by Mike Aniki. `src/UniPlaySongSettings.cs`, `src/UniPlaySong.cs`, `src/Services/Spotify/SpotifyControlService.cs`; documented in `docs/dev_docs/Theme%20Support/THEME_INTEGRATION_GUIDE.md`.
- **Achievement/trophy unlock sound for external plugins (Playnite Achievements integration), with per-rarity sound packs.** A new URI, `playnite://uniplaysong/playniteachievements/{tier}` — where `{tier}` is `commonachievement` | `uncommonachievement` | `rareachievement` | `ultrarareachievement` | `capstoneachievement` (case-insensitive) — lets another plugin (e.g. Playnite Achievements) ask UniPlaySong to play a console-style unlock fanfare. UniPlaySong owns the sound + user config; the caller just fires the URI, no compile-time dependency either way. Five `JingleEvent` rarity values + a master; unknown/missing tiers play the master default (forward-compatible). Global `EnableAchievementSound` gate + master default sound, all off by default (Gamification tab).
  - **Sound-pack model.** A single `AchievementSoundPack` selector (enum, default **PA Starter Pack**) drives all five rarities instead of five independent enable/type/jingle checkbox rows. `Theme` reads the active fullscreen theme's `audio/Achievements/{rarity}.{wav,mp3,ogg,flac}`; `PAStarterPack` uses the bundled Pixabay set; `Custom` uses the user's own per-rarity files. Every pack falls through to PA Starter per rarity, then to the master default. Resolution is now **path-based** (`JingleService.ResolveAchievementRarityPath` → `PlayExternalSound`), bypassing the `JingleSoundConfig` struct for rarities. Browsing a custom file for any rarity auto-switches the pack to `Custom`.
  - **Bundled PA Starter Pack** (`Jingles/Achievements/PAStarterPack/{rarity}.mp3`) — 5 royalty-free Pixabay SFX (credited in `NOTICES.txt`). **Theme scan** `PlayniteThemeHelper.FindThemeAchievementSound(rarity)` + `CountThemeAchievementSounds()` (cached, invalidated on theme change), surfaced as an `N/5` status line. **Rarity badge icons** (bronze/silver/gold/platinum/perfect) label each per-rarity file row, derived from the Playnite Achievements badge art (MIT — `NOTICES.txt`), bundled via `BundledImageService`.
  - Files: `src/Services/ExternalControlService.cs`, `src/Services/JingleService.cs`, `src/Services/BundledJingleService.cs`, `src/Services/BundledImageService.cs` (new), `src/Common/PlayniteThemeHelper.cs`, `src/Services/SettingsService.cs` (migration → default pack), `src/UniPlaySongSettings.cs`, `src/UniPlaySongSettingsView.xaml(.cs)`, `src/UniPlaySongSettingsViewModel.cs`, `src/UniPlaySong.cs`, `scripts/package_extension.ps1`. Contract in `docs/dev_docs/features/ACHIEVEMENT_SOUND_INTEGRATION.md`; theme-dev guide in `docs/dev_docs/Theme%20Support/THEME_INTEGRATION_GUIDE.md`.

### Performance

- **External notification sounds play near-instantly.** The achievement sound runs on a dedicated, deliberately lightweight SDL2 player, wholly separate from the effects-capable music/jingle pipeline. That pipeline rebuilds its NAudio persistent mixer/device on every fire (~130ms of `EnsurePersistentLayer`, measured) — pointless latency for a short notification "ding" and irrelevant to its reverb/visualizer. The lightweight path skips it entirely: an achievement fanfare fires with no per-event mixer setup. Device safety is preserved — the external player is a secondary SDL2 holder (never closes the process-wide shared device), and the issue-#81 idle/lock/suspend release still tears the shared device down normally. The completion/abandoned jingle path is untouched. `src/Services/JingleService.cs`, `src/UniPlaySong.cs`.

### Fixed

- **Completion/abandoned jingle no longer stalls the UI (~700ms) on status change.** With Live Effects on, the jingle used the NAudio backend, and the old code created a throwaway player per fire whose `Dispose()` tore down the audio device — so the next jingle paid a cold Windows endpoint re-open (~60ms warm, but ~700ms cold when no other app, e.g. Spotify, kept the endpoint alive). Root cause was per-jingle device teardown, entirely independent of the idle-teardown timer. Fix: the jingle NAudio player is now **persistent and reused** across fires (mirrors the persistent main mixer) — `OnJingleEnded` stops + restores the viz provider but keeps the player and its open device alive; it's only rebuilt when the backend actually changes (Live Effects toggled). The fire is also deferred to a Background dispatch so the completion-status change commits and repaints immediately. Additionally, the device is **prewarmed** at startup and after idle/lock/suspend wake (issue #81) so even the first jingle is instant. Repeat jingles dropped from ~700ms to ~2ms (measured). `src/Services/JingleService.cs`, `src/Services/NAudioMusicPlayer.cs`, `src/Services/SDL2MusicPlayer.cs`, `src/Services/IAudioDeviceHolder.cs`, `src/UniPlaySong.cs`.
- **Settings audio previews no longer lag on repeat clicks.** The preview used a fresh WPF `MediaPlayer` per click, paying Windows Media Foundation cold-start (~200ms) every time. Now a persistent preview player is reused (opened once, source swapped) so only the first preview of a session pays it. Fixed a related bug where the master achievement **custom** preview played the bundled jingle instead of the custom file — the jingle and custom preview buttons now each preview their own slot regardless of which sound-type radio is selected. `src/UniPlaySongSettingsViewModel.cs`, `src/UniPlaySongSettingsView.xaml`.
- **Now-playing album art falls back to the owning game's cover (theme `NowPlayingAlbumArtPath`).** A track with no embedded art used to leave the art path empty during Radio Mode / pool playback — the resolver keyed off `CurrentGame`, which Radio Mode never sets, and even when set it was the *selected* game, not the game the track belongs to. The resolver now derives the owning game from the track's `…\Games\{GameId}\` path (falling back to the selected game for custom-folder/preset files). Resolution: embedded art → owning game's cover → selected game's cover → empty. `src/UniPlaySong.cs`, `src/Services/NowPlayingPublisher.cs`.
- **Spotify now-playing timeline (progress / position / duration) is exposed and advances smoothly.** `ActiveMediaProgress` / `ActiveMediaPositionText` / `ActiveMediaDurationText` were blank for Spotify (a stale "not exposed by the client" assumption). They're now populated from SMTC's `GetTimelineProperties()`. SMTC only pushes position on track/seek/pause events, so the raw value is stale between pushes — while playing, position is **extrapolated** (`Position + (now − LastUpdatedTime)`, clamped) so the bar advances at the 1s poll cadence with no extra SMTC calls. When Spotify exposes no album art, it now also falls back to the selected game's cover. `src/Services/Spotify/SpotifySmtcClient.cs`, `src/Services/Spotify/ISpotifyClient.cs`, `src/Services/Spotify/SpotifyNowPlaying.cs`, `src/Services/ActiveMedia/ActiveMediaService.cs`, `src/Services/NowPlayingPublisher.cs`.

### Changed

- **Gamification settings moved to their own tab.** The completion celebration (fanfare + toast), achievement sound, and abandoned-status (sound + toast) settings were extracted from the Playback tab into a dedicated **Gamification** tab — the Playback tab had grown large and these are milestone/celebration features, not core playback. Random Game Picker music stays on Playback (it's a playback behavior). New per-tab `ResetGamificationTab_Click`; the global reset (JSON deep-clone) is unaffected. No settings renamed or removed — purely a UI reorganization. `src/UniPlaySongSettingsView.xaml(.cs)`.
- **Settings tab reorganization.** The **Search** tab was merged into **Downloads** (its cache + hints-database settings now live under a "Search" section there; the standalone tab and its `ResetSearchTab_Click` are gone, folded into `ResetDownloadsTab_Click`). The **Theme Support** tab was moved to sit next to **Editing** (order is now …Live Effects, Editing, Theme Support, Downloads, Migration…). No settings renamed or removed. `src/UniPlaySongSettingsView.xaml(.cs)`.
- **Spotify transport commands grouped into a submenu.** In the right-click game menu, "Skip to next track / Previous track / Play/Pause" now live in a dedicated **Spotify** submenu placed directly below **Music Info Card** (single-game selection), instead of flat at the top. The Fullscreen Extensions main-menu entries keep their top-level `Spotify: …` labels. Shared source via `GetSpotifyMenuActions`. `src/UniPlaySong.cs`.
- **Bolder settings section dividers.** Separators between settings sections are now a 1px accent-teal line (was a faint hairline) so sections read as distinct blocks — a global implicit `Separator` style. `src/UniPlaySongSettingsView.xaml`.

## [1.5.9] - 2026-07-03

### Added

- **`IsMusicChanged` pulse for theme animations.** A new `[JsonIgnore]` bindable property on `UniPlaySongSettings` that flips to `true` the moment the now-playing track changes, then auto-resets to `false` a fraction of a second later — so a theme can fire a notification-style animation on each change (bind a `DataTrigger` to it) instead of showing a permanent now-playing readout. Driven from the single `NowPlayingPublisher.Publish` choke point: it tracks the last published `title`+`artist` identity and pulses only on a real change (song→song, silence→song, song→silence, source switch), never on a re-publish of the same track (Spotify re-publishes the same track every couple seconds). The reset is a one-shot UI-thread `DispatcherTimer`, re-armed on each change; all writes marshal via `Dispatcher.BeginInvoke` (publisher runs off-thread for Spotify). The initial startup empty publish is suppressed so no spurious pulse fires before any music. `src/UniPlaySongSettings.cs`, `src/Services/NowPlayingPublisher.cs`. Documented in `THEME_INTEGRATION_GUIDE.md`.

## [1.5.8] - 2026-06-30

Issue #81 sleep/audio-device revamp (fix attempt — pending tester confirmation): UPS's open audio render stream no longer blocks Windows from sleeping/suspending. Rebuilt around a central device registry that releases *every* audio-device holder on lock/suspend/idle, with a resume path that comes back audible at the saved position. Supersedes the earlier main-player-only attempt (branch `fix/issue-81-idle-teardown`, `8fa106f`).

### Added

- **Unified media controls for theme developers.** Three self-contained theme elements for now-playing display + transport, plus a decoupled data/URI path for custom layouts. Fully additive — existing mini-players, `NowPlaying*` props, and prior URIs are unchanged.
  - **`ActiveMediaService`.** Resolves the single audible "active" source — Spotify when it's the currently active source, otherwise UniPlaySong's own internal player — and routes transport calls (play/pause, next, previous, mute toggle) to whichever one is actually playing. External-source support is Spotify-only in this build; the seam is in place to widen to any OS media session later. `src/Services/ActiveMedia/ActiveMediaService.cs`, `src/Services/ActiveMedia/IActiveMediaService.cs`, `src/Services/ActiveMedia/ActiveMediaSnapshot.cs`, `src/Models/ActiveMediaSourceKind.cs`.
  - **Shared `ActiveMediaViewModel`.** A single view model backs all three new elements: live now-playing (title/artist/art), timeline (position/duration/progress), volume, source name/kind, and real `ICommand` transport (play-pause, next, previous, mute) bound directly to XAML. `src/Controls/ActiveMediaViewModel.cs`.
  - **Three registered theme elements.** `UPS_MediaControllerOverlay` (PS5-style Now-Playing popup: large art, source name, position/duration + progress bar, full transport row, volume slider), `UPS_MediaControllerBar` (horizontal transport pill: art + title/artist + inline prev/play-pause/next), and `UPS_MediaControllerCompact` (minimal one-line play-pause + next). All three are empty-tag `<ContentControl x:Name="UPS_..."/>` drop-ins, collapse when nothing is playing, and swap the play/pause icon with state. `src/Controls/MediaControllerOverlay.xaml(.cs)`, `src/Controls/MediaControllerBar.xaml(.cs)`, `src/Controls/MediaControllerCompact.xaml(.cs)`, registered in `src/UniPlaySong.cs`.
  - **`ActiveMedia*` settings mirror for decoupled custom layouts.** Since Playnite can't inject theme XAML into a plugin control, custom theme layouts read state via `{PluginSettings Plugin=UniPlaySong, Path=...}` against new `[JsonIgnore]` runtime-only properties on `UniPlaySongSettings`: `ActiveMediaProgress` (double 0–100), `ActiveMediaPositionText`/`ActiveMediaDurationText` (preformatted "m:ss"), `ActiveMediaVolume` (double 0–100), `ActiveMediaIsPlaying` (bool), `ActiveMediaSourceName` (string), `ActiveMediaSourceKind` (enum None/Ups/Spotify), `ActiveMediaHasMedia`, `ActiveMediaCanNext`, `ActiveMediaCanPrevious` (bools). Set by `ActiveMediaService`, never persisted. `src/UniPlaySongSettings.cs`.
  - **Source-aware URI transport.** `ExternalControlService` gained `playnite://uniplaysong/{playpausetoggle,next,previous,togglemute}`, all routed through `ActiveMediaService` so they control whichever source is audible (UPS or Spotify). `skip` remains a back-compat alias for `next`. Existing `play`, `pause`, `stop`, `restart`, `volume/{0-100}` URIs are unchanged (still UPS-only). `src/Services/ExternalControlService.cs`.

- **Trailer Audio graduated from Experimental to a standard Default Music source.** "Stream audio from the game's EML trailer (no-music games only)" now lives in the main Default Music Source list alongside Bundled Preset, Custom File, etc., instead of the Experimental tab. Behavior is unchanged — it still requires FFmpeg + a full EML video trailer and only fills the gap for no-music games. `src/UniPlaySongSettingsView.xaml`.

- **Spotify graduated from Experimental to a standard Default Music source.** "Spotify (control the Spotify desktop app)" now lives in the main Default Music Source list instead of the Experimental tab. Behavior is unchanged — it still needs the Spotify desktop app and a Playnite restart after switching. Co-locating the entire `DefaultMusicSource` radio group in one tab (both graduations together) also removes a latent cross-tab `GroupName` fragility — radios in the same group were previously split across two tabs. `src/UniPlaySongSettingsView.xaml`.

- **Radio Mode "Custom Folder" now has its own folder picker.** Previously the Radio Mode Custom Folder source silently reused the Default Music folder with no way to choose a folder for radio. It now has a dedicated `RadioCustomFolderPath` setting + Browse button; when left empty it falls back to the Default Music folder (so existing setups are unaffected). `src/UniPlaySongSettings.cs`, `src/UniPlaySong.cs`, `src/UniPlaySongSettingsView.xaml`, `src/UniPlaySongSettingsViewModel.cs`.

- **`AudioDeviceRegistry` + `IAudioDeviceHolder` contract.** A thread-safe registry owns the set of audio-device holders and a single `ReleaseAllDevices(reason)` operation (snapshot-under-lock so release runs off the UI thread; fail-safe so one throwing holder doesn't abort the rest). Holders implement `ReleaseAudioDevice()` / `IsAudioDeviceOpen` / `AudioDeviceLabel`. The four holders — main player, dashboard player (both `NAudioMusicPlayer`), `SDL2MusicPlayer`, and the transient jingle player — register on creation and unregister on dispose, structurally preventing the "forgot a holder" gap that sank the prior attempt. `src/Services/AudioDeviceRegistry.cs`, `src/Services/IAudioDeviceHolder.cs`.

- **`SleepCoordinator` owning the triggers.** Centralizes issue-#81 release: one 1-minute idle timer (a *loaded-but-paused* song now **counts toward** idle — the core bug in the old per-backend timers, which treated paused as activity) plus immediate release on lock/suspend routed from the `SystemEvents` handlers. `IdleTick(DateTime)` is a pure, unit-tested state machine (`0` minutes disables idle release). `src/Services/SleepCoordinator.cs`.

### Fixed

- **`SpotifyRadioMode` is now live-bindable for themes.** The derived `SpotifyRadioMode` property (`RadioModeEnabled && RadioMusicSource == Spotify`) has no backing field, so it never raised `PropertyChanged` — a `{PluginSettings Path=SpotifyRadioMode}` binding captured its value once and went stale when the user toggled Radio Mode or changed the source. Its two dependencies (`RadioModeEnabled`, `RadioMusicSource`) now raise `SpotifyRadioMode` when they change, so theme triggers re-evaluate live. Lets a theme gate its overlay `Tag`-pause on radio state (keep Radio Mode music playing while a hub/overlay is open). `RadioModeEnabled` was already live. `src/UniPlaySongSettings.cs`.

- **Media-controller buttons now respond to the gamepad confirm button in Fullscreen.** Playnite only auto-activates its own internal `ButtonEx` on the A press (delivered as a special controller KeyDown that plain WPF `Button`s ignore), and that control isn't exposed to the SDK — so the transport buttons in `UPS_MediaController*` couldn't be pressed with a controller. Added a `GamepadConfirm` attached behavior: the buttons are focusable, and UPS bridges the SDK `OnControllerButtonStateChanged` confirm press (A, or B when *Swap Confirm/Cancel* is on) to the focused confirm-target button's command — mirroring `ButtonEx`, without needing it. Skipped while a UPS modal owns controller input. The buttons also show a focus ring on keyboard/controller focus (there's no mouse pointer in Fullscreen) so it's clear what the confirm press will activate. Theme devs placing an element in a popup/reveal must set focus on show, and should wall a display-only docked element off from directional navigation so its focusable buttons don't trap D-pad focus (both documented, PS5-overlay pattern). `src/Controls/GamepadConfirm.cs` (new), `src/Controls/MediaController{Bar,Compact,Overlay}.xaml`, `src/UniPlaySong.cs`.

- **Media elements froze on stale now-playing after any settings save (most-stable milestone of the 1.5.8 cycle).** Root cause: a settings save replaces the entire `UniPlaySongSettings` object (`SettingsService.UpdateSettings`), and the now-playing mini-players / media controllers had captured the *old* object by reference in their constructors — so after any save (notably toggling Spotify Radio Mode on/off) they kept listening to a dead object and stayed stuck on old title/artist/art until a Playnite restart, while everything else updated correctly. Fixed by reading settings through a new `ISettingsProvider` seam (`SettingsService.Current`, read live) and re-wiring the `PropertyChanged` subscription onto the new object on `SettingsChanged` — the same swap-safe pattern already used by `SidebarGlowManager`/`IconGlowManager`. Applies to `UPS_NowPlayingMiniPlayer(Compact)` and the three `UPS_MediaController*` elements; also makes the view model unit-testable without the Playnite API. `src/Services/ISettingsProvider.cs` (new), `src/Controls/NowPlayingMiniPlayerModel.cs`, `src/Controls/ActiveMediaViewModel.cs`, `src/UniPlaySong.cs`.

- **YouTube channel whitelist grew on every settings load.** Root cause: `WhitelistedYouTubeChannelIds` is the only settings `List<T>` with non-empty defaults, and Newtonsoft's default `ObjectCreationHandling.Auto` reuses the constructor-populated list on load and *appends* the persisted items onto it — so the 4 default channels multiplied on each save/load cycle (one tester's config reached 84 entries). Fixed with `[JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]`; the setter also de-duplicates so already-bloated configs self-heal on next load. Every other settings list initializes empty, so none were affected. `src/UniPlaySongSettings.cs`.

- **Spotify Radio Mode rebuilt — critical freeze, both-playing, and timing fixes (consolidated across the 1.5.8 cycle).**
  - *Freezes eliminated:* all blocking SMTC calls run on a dedicated worker thread (`SpotifySmtcWorker`), SMTC/WinRT startup moved off the plugin-constructor/UI thread (a cold WinRT broker could stall launch for seconds), and a lock-vs-dispatcher deadlock fixed — the radio path raised `NowPlayingChanged` inside `_recomputeLock` while subscribers did a synchronous `Dispatcher.Invoke` to a UI thread that was itself entering `Recompute` (deterministic regression test added; all now-playing UI marshals are async `BeginInvoke` now, removing the deadlock class).
  - *Unification:* Spotify is a `RadioMusicSource` and the standalone toggle is gone (`SpotifyRadioMode` is a derived read-only property), so a theme's Radio Mode button plays whichever source the user picked; disengaging (radio off or source switched away) pauses Spotify instead of leaving it playing.
  - *Both-playing fixed at every entry point:* theme toggle, settings-dialog save, and game switch all suppress UPS music when Spotify is the source (previously only game switch did); source changes while radio is on re-enter cleanly (pool→Spotify suppresses, Spotify→pool starts the pool and pauses Spotify).
  - *Timing:* the engage-Resume is gated on `OnApplicationStarted` (no more play/pause blip during Fullscreen startup, and no pre-UI early start in Desktop); availability poll 7s→2s with an immediate announce when SMTC startup completes. Radio control is a minimal two-flag state machine: pauses/resumes around game launch/video/lock, respects a pause made in the Spotify app until the user resumes. Now-playing updates are event-driven (subscribed to the OS `OnAnyMediaPropertyChanged` track-change signal — the mini-player previously went stale) and fetched off-thread.
  - Key files: `src/Services/Spotify/` (all), `src/Services/MusicPlaybackService.cs`, `src/UniPlaySong.cs`, `src/UniPlaySongSettings.cs`, `src/DeskMediaControl/NowPlayingPanel.cs`, `src/Controls/NowPlayingMiniPlayerModel.cs`.

- **Settings no longer reset after a .pext update.** Root cause: a transient settings-load failure on the update-restart put in-memory DEFAULTS in place, and `OnLibraryUpdated`'s unconditional timestamp save persisted them over the user's config ~6s after startup — seen as Radio Mode turning itself off, and historically as full settings wipes. `SettingsService.SettingsLoadedFromDisk` now tracks whether the config genuinely loaded (with one retry on failure; a missing file still counts as a real first run); all automatic saves (library-update timestamps, startup migrations) are gated on it, so defaults can never silently overwrite the file. User-initiated saves are unchanged. `src/Services/SettingsService.cs`, `src/UniPlaySong.cs`.

- **UPS's open audio stream blocked Windows sleep/suspend** (issue #81, fix attempt). Root cause: Windows will not suspend while any audio render stream is open, and UPS held several (main + dashboard `WaveOutEvent`, process-wide SDL `Mix_OpenAudio`, jingle player) between songs. Now `PowerModeChanged.Suspend` and `SessionSwitch.SessionLock` both call `ReleaseAllDevices`, closing every holder so Windows sees no audio session; devices reopen lazily on the next `Load`/`Play`. The prior attempt released only the main player and relied on `PowerModeChanged.Suspend` for the auto-idle case — which can't fire, because Windows won't *initiate* suspend while audio blocks it (the idle timer is the load-bearing trigger for that path). `src/UniPlaySong.cs`.

- **Resume came back silent after lock/suspend.** Root cause: the device teardown disposed the NAudio persistent mixer + output (nulling the volume provider) while the song reader and its mixer input survived, and `_isInMixer` wasn't reset — so on wake the fade-in ramp ran against a null/dead volume provider and stayed stuck at 0. Fix (modeled on SoundKeeper's "a sleep-reason fully stops the stream; resume fully restarts it, gated by a flag"): `ReleaseAudioDevice()` now saves the play position and marks the player paused-at-position before teardown, and `Resume()` self-heals — it rebuilds the persistent layer and re-adds the surviving input *before* seeking, then ramps against the live provider. Both wake paths are unified through the `PauseSource.SystemLock` symmetry: suspend adds the source (pause + save position) and resume/unlock removes it, driving the same self-healing resume-at-position (no track restart). `src/Services/NAudioMusicPlayer.cs`, `src/UniPlaySong.cs`.

- **SDL2 resume after device release.** SDL frees the decoded music (`Mix_FreeMusic`) on teardown, so it can't simply rebuild a mixer like NAudio. `ReleaseAudioDevice()` now stashes the track path + position (keeping the player logically "loaded" so the playback service still routes resume to it), and `Play()`/`Resume()` transparently reload from the stash and seek back when the music handle is gone. `src/Services/SDL2MusicPlayer.cs`.

### Removed

- **`PowerStateHelper` and its two call sites.** It called `SetThreadExecutionState(ES_CONTINUOUS)` alone — an opt-*out* that cleared UPS's own keep-awake hints, a red herring that neither blocked nor fixed sleep (the open stream is the blocker). UPS now never touches `SetThreadExecutionState`, the truest "never interfere with Windows power behavior" stance. The two per-backend idle timers + `OnIdleTeardownTick` were also removed, superseded by the centralized `SleepCoordinator`. `src/Common/PowerStateHelper.cs` (deleted).

### Changed

- **`IdleAudioDeviceTeardownMinutes` help text** clarified: it now governs the centralized idle timer; lock/suspend release fire immediately regardless of the idle setting (`0` disables *idle* teardown only). The setting remains on the Experimental tab.

### Performance

- **Trimmed high-frequency debug logging on playback hot paths.** Three sources dominated log volume during normal use, all now quieted (behavior unchanged):
  - *Controller input* — `RouteControllerInput` logged `[Controller] <button> <state>` on every press *and* release, Desktop + Fullscreen. Removed (dialog register/unregister still logged in `ControllerEventRouter`, open/close only). `src/UniPlaySong.cs`.
  - *Fader ticks* — the `[Fader] Tick — polling` line fired every 50ms (~20×/sec) for the entire duration of every fade in/out, i.e. ~30 lines per song switch. Removed; ramp start and phase-completion are still logged. `src/Players/MusicFader.cs`.
  - *External-audio poll* — the `[Perf] ExternalAudioPoll: …ms (slow tick)` warning used a 50ms threshold, but this 1–2×/sec poll routinely takes 50–200ms, so it logged on nearly every tick. Threshold raised to 250ms so it only flags genuine stalls. `src/UniPlaySong.cs`.

## [1.5.7] - 2026-06-26

Spotify control integration (event-mirror architecture): UPS conducts the Spotify desktop app's transport via Windows SMTC while playing none of its own audio. Two opt-in engagement modes. Control-only — no audio capture, no OAuth, no Web API.

### Added

- **Spotify desktop-app control via SMTC.** New `SpotifySmtcClient` (the mechanism, implementing `ISpotifyClient`) wraps `Dubya.WindowsMediaController` 2.5.6 (Windows.Media.Control) to detect the Spotify SMTC session, issue play/pause (`TryResume`/`TryPause`), report availability/playing state, and read track metadata (title, artist) for a "Now Playing" display. Every call is fail-safe (never throws). No audio capture — transport and metadata only.

- **Event-mirror policy layer.** New `SpotifyControlService` (the policy/"conductor") observes `MusicPlaybackService`'s `OnPlaybackStateChanged`, `IsPaused`, and `IsPlayingDefaultMusic` and mirrors UPS's audible state onto the `ISpotifyClient`: it computes a `SpotifyActive` flag and, while active, pauses/resumes Spotify to match UPS. It enforces "only resume what UPS paused" ownership so a user's own Spotify pause is never auto-resumed. A low-frequency (7s) periodic refresh backs up the unreliable SMTC change events, and all recomputes are serialized under a lock (the event fires on the UI thread, SMTC `AvailabilityChanged` on the threadpool, plus the timer).

- **Two engagement modes.** (1) *Radio Mode source* (`SpotifyRadioMode`, a sub-toggle under Radio Mode): when Radio Mode is on, UPS conducts Spotify instead of playing its own radio pool. (2) *Default-music source* (`DefaultMusicSource.Spotify`): for a game with no UPS music, UPS enters a "default-music gap" (sets `IsPlayingDefaultMusic`) and hands off to Spotify instead of the bundled ambient preset. `SpotifyControlService` reacts to the gap and sets `SpotifyActive=true`. Both are opt-in under Settings → Playback.

- **Output suppression via a `SpotifyActive` guard (not a coordinator gate).** When `SpotifyActive` is true, `MusicPlaybackService.PlayGameMusic` stops its own player and returns, so UPS stays silent while Spotify is the audible source. There is no `MusicPlaybackCoordinator` involvement and no deferral gate.

- **Bundled dependency.** `WindowsMediaController.dll` (`Dubya.WindowsMediaController` 2.5.6, NuGet) added to the extension package. No user-installed prerequisite beyond the Spotify desktop app itself.

- **Live now-playing exposure for themes.** New `NowPlayingPublisher` coordinator observes the active music source (UPS song or Spotify) and publishes the current track onto `UniPlaySongSettings` as `[JsonIgnore]` runtime properties — `NowPlayingTitle`, `NowPlayingArtist`, `NowPlayingAlbumArtPath`, and (Spotify only) `NowPlayingAlbum`, `NowPlayingGenre`, `NowPlayingDuration` (preformatted `m:ss`). Themes bind any of these via `{PluginSettings Plugin=UniPlaySong, Path=…}` with live updates. Runs in both Desktop and Fullscreen. A live preview card in the General settings tab mirrors the same data.

- **Spotify track metadata.** `SpotifyNowPlaying` extended with Album, Genre (comma-joined), and total Duration; `SpotifySmtcClient.GetNowPlaying()` reads `MediaProperties.AlbumTitle`/`Genres` and derives length from `GetTimelineProperties()` (`EndTime - StartTime`), each separately fail-safe. (Year is not exposed by SMTC, so it's omitted.)

- **Album-art file + game-cover fallback.** New `NowPlayingArtWriter` extracts embedded ID3 art (TagLib#) or Spotify's SMTC thumbnail to a file and returns its path. It writes a **unique filename per track** (`nowplaying_art_{n}.png`, old file best-effort deleted) so WPF's URI-keyed `BitmapImage` cache can't serve a stale image across track changes. For game music with no embedded art, the publisher falls back to the game's cover image (resolved at the composition root, keeping the publisher decoupled from the Playnite API).

- **Now-playing mini-player theme elements.** Two display-only custom elements — `UPS_NowPlayingMiniPlayer` (horizontal bar: art + title + artist + Spotify album·genre·duration) and `UPS_NowPlayingMiniPlayerCompact` (one line). Both share a single `NowPlayingMiniPlayerModel` (a `DataContext`, not a control base — a XAML-rooted custom control base isn't visible to WPF's markup-compile pass) and are registered via `AddCustomElementSupport`. No mode gate — they render in Desktop and Fullscreen. Documented in `docs/dev_docs/Theme%20Support/THEME_INTEGRATION_GUIDE.md`.

### Fixed

- **`DefaultMusicSource.Spotify` never engaged.** The default-source mode was wired into the settings/policy layer but not into the engine: `MusicPlaybackService.IsDefaultMusicPath` and the `PlayGameMusic` default-music resolution switch had no `Spotify` case, so a no-music game never set `IsPlayingDefaultMusic` and `SpotifyControlService` never activated. Both switches now handle `DefaultMusicSource.Spotify` — `IsDefaultMusicPath` returns false (no local file) and the resolution switch marks the default-music gap and fires `OnPlaybackStateChanged` to trigger the policy recompute. `src/Services/MusicPlaybackService.cs`.

- **Now-playing tickers ignored Spotify.** The Top Panel ticker (`NowPlayingPanel`) and the Settings "Current Song" line showed "(No song playing)" while Spotify was the active music. Root cause: a Spotify track is modeled as a `SongInfo` with an empty `FilePath`, and `SongInfo.IsEmpty` is defined on `FilePath` — so the panel's empty-check discarded it. The panel now keys "nothing playing" on the title instead, and both tickers fall back to the published Spotify title/artist/duration during the gap.

- **Auto-tagging ignored its own off switch; "Remove All Tags" didn't stick.** All UPS tag mutations route through `GameMusicTagService` (intentionally unconditional — the manual "Scan & Tag" button must work regardless of the toggle), so gating is each caller's responsibility. `OnLibraryUpdated` gated on `AutoTagOnLibraryUpdate`, but the **download-complete callback** (`DownloadDialogService.OnFilesDownloaded`) called `UpdateGameMusicTag(game)` unconditionally — so downloading music tagged the game `[UPS] Has Music` even with the feature off, and a manual "Remove All Tags" was undone by the next download. Fixes: (1) the download path now checks `_settingsService.Current.AutoTagOnLibraryUpdate` (mirrors the `OnLibraryUpdated` gate), so "off" stops *all* automatic tagging; (2) `ExecuteRemoveAllMusicTags` now, when auto-tag is on, turns it off (persisted) before removing — otherwise the next library-update re-scan re-creates and re-applies the tags, making the button appear broken. Default for `AutoTagOnLibraryUpdate` is unchanged (on). `src/Services/DownloadDialogService.cs`, `src/UniPlaySongSettingsViewModel.cs`.

## [1.5.6] - 2026-06-22

Theme-integration fix: `UPS_MusicControl_PauseGamePlayDefault` now reliably plays the user's default music when its `Tag=True` (e.g. at a theme's Welcome Hub), even across login/logout.

### Fixed

- **`UPS_MusicControl_PauseGamePlayDefault` ignored `Tag=True`, playing the selected game's music instead of default music** (reported by a theme dev with a Welcome-Hub reproducer). Two WPF-timing root causes, both in the control's load lifecycle:
  1. The control commonly isn't in the visual tree at launch — it lives in a login-gated, collapsed host (`PART_ViewHost` behind a login screen). By the time it loads post-login, Playnite has already force-selected the first game and played its music. The override's settings `PropertyChanged` is edge-triggered, so when the flag was already at its target value (e.g. a reused control instance), the change notification was swallowed and the stale game music stuck.
  2. The control's `Tag` is bound to its ancestor via `Tag="{Binding RelativeSource={RelativeSource FindAncestor...}, Path=Tag}"`, and that binding only settles *during/after* the `Loaded` pass. Because WPF reuses the control instance across logout→login (the constructor doesn't re-run), reading `Tag` synchronously in `OnLoaded` saw the stale pre-logout value — so logging out on a game then back in at the Welcome Hub kept game music instead of switching to default.
  - **Fix:** `OnLoaded` now defers its work to `DispatcherPriority.Loaded` (the established codebase pattern) so the `FindAncestor` Tag binding settles first, then recomputes the override from the fresh Tag and re-applies the resulting state in both directions (game→default and default→game). To avoid an audible double-fade, `UpdateOverride()` reports whether it actually changed the flag; the explicit re-assert (`IMusicPlaybackCoordinator.HandleForceDefaultMusicOverrideLoaded()`) runs only when the flag was unchanged (the swallowed-edge case), since a real change already replays via the `PropertyChanged` path. New coordinator method + a `GetCoordinator()` accessor on the plugin. `src/Controls/MusicControlPauseGamePlayDefault.xaml.cs`, `src/Services/MusicPlaybackCoordinator.cs`, `src/Services/IMusicPlaybackCoordinator.cs`, `src/UniPlaySong.cs`.

- **`ForceDefaultMusicOverride` leaked across theme/mode reloads, suppressing all game music in themes that don't use the feature.** The flag is `[JsonIgnore]` runtime-only state (documented to "always start false"), set true by `MusicControlPauseGamePlayDefault` (a Fullscreen Welcome-Hub control). The control held its settings reference and its instance registry in **static** fields, so a true flag from one theme (e.g. PS5-Experience) carried over in-memory into a theme with no such control (e.g. Aniki ReMake) and into Desktop mode — clearing each game's song list and forcing the (often empty) theme default, so game selection appeared to do nothing. Reproduced identically on v1.5.3–v1.5.5, confirming the leak has existed since the feature's introduction. **Fix (state-ownership refactor):** the override flag is now a *derived* value — `UpdateOverride()` is the sole writer and computes `active = any currently-loaded control has Tag=True`. The control registers in the static instance list only in `OnLoaded` (not the constructor) and deregisters in `OnUnloaded`, so a torn-down theme's control cannot linger. `OnApplicationStarted` rebuilds the registry from scratch each launch (replacing a blunt `ForceDefaultMusicOverride = false` reset) via a new `MusicControlPauseGamePlayDefault.ResetRegistry()` — and since Desktop↔Fullscreen and theme switches are separate process launches, every session starts clean. The leak is now impossible by construction. `src/Controls/MusicControlPauseGamePlayDefault.xaml.cs`, `src/UniPlaySong.cs`.

- **`ForceDefaultMusicOverride` was honored in Desktop mode, where the feature does not apply.** The consumption point in `PlayGameMusic` cleared game songs whenever the flag was true, regardless of mode. The override is a Fullscreen Welcome-Hub concept; it is now gated to `ApplicationMode.Fullscreen` (resolved the same way as the adjacent `PlayOnlyOnGameSelect` block). In Desktop the override is ignored and game music plays. Documented as a permanent invariant, independent of the leak fix above. `src/Services/MusicPlaybackService.cs`.

- **Active-theme audio path could resolve to a previous theme's file after a theme/mode change.** `PlayniteThemeHelper` cached the resolved `UPS_BackgroundAudio.*` path in a static field with no key, so it could serve a stale theme's path. The cache is now keyed to the active theme ID (`GetActiveFullscreenThemeId()`): a cache hit requires the current theme ID to match the one the path was resolved for, otherwise it re-scans. The resolved path is always a function of the current theme; replaces an interim per-call `File.Exists` re-validation. `src/Common/PlayniteThemeHelper.cs`.

### Changed

- **Removed the first-install auto-detect that silently switched the default-music source to `ActiveThemeMusic`.** `MigrateBundledPresetSettings()` previously flipped `DefaultMusicSourceOption` to `ActiveThemeMusic` on first run when the active theme shipped a `UPS_BackgroundAudio.*` (gated by the one-time `ActiveThemeAutodetectRun` flag). This changed a user-facing setting without consent and could yield silence when the theme's file was empty/missing. The auto-switch block and the `ActiveThemeAutodetectRun` property/backing field are removed; new installs keep the `BundledPreset` default, and `ActiveThemeMusic` is a manual opt-in. Existing settings JSON containing the old key deserializes harmlessly (`PopulateObject` ignores unknown members). The user-initiated "copy `background.*` → `UPS_BackgroundAudio.*`" helper is unchanged. `src/UniPlaySong.cs`, `src/UniPlaySongSettings.cs`.

### Added

- **Two Experimental theme-developer opt-out toggles (`PauseOnThemeOverlay`, `PauseOnThemeVideo`), both default ON.** For theme developers who need to disable UPS's automatic pausing on theme overlays (the `UPS_MusicControl` Tag → `ThemeOverlayActive` path) or on theme `<MediaElement>` videos. With both on, behavior is unchanged for normal users; turning a toggle off self-heals correctly (the overlay gate's clear path is unconditional; the video gate clears `VideoIsPlaying`, releasing any active Video pause via the existing resume chain). Surfaced under a "Theme Developer Options" header in the Experimental tab with an orange theme-dev-only warning; both reset to true in `ResetExperimentalTab_Click`. `src/UniPlaySongSettings.cs`, `src/UniPlaySongSettingsView.xaml`, `src/UniPlaySongSettingsView.xaml.cs`, `src/Services/MusicPlaybackCoordinator.cs`, `src/Monitors/MediaElementsMonitor.cs`.

## [1.5.5] - 2026-06-17

Trailer-audio extraction: the Experimental "Defer to Trailer Audio" source now extracts the audio track from a no-music game's EML video trailer and plays it as default music, instead of merely staying silent.

### Added

- **Trailer-audio extraction and playback** (experimental, off by default). For a game with no UniPlaySong songs, the `DefaultMusicSource.DeferToTrailerAudio` source now demuxes the audio from the game's ExtraMetadataLoader `VideoTrailer.mp4` with FFmpeg and plays it as default music, rather than the prior v1.5.4 no-op that just suppressed UPS's own music. New `TrailerAudioService` (`ITrailerAudioService`) owns trailer resolution (full `VideoTrailer.mp4` only — micro-trailers are treated as no-trailer), FFmpeg demux, and per-game caching under `<Config>\ExtraMetadata\UniPlaySong\TrailerAudioCache\{GameId}.m4a`. Extraction tries a lossless AAC stream copy (`-vn -c:a copy` into `.m4a`) first and falls back to an `.mp3` transcode for non-AAC trailer audio. The extracted file is recognized as default music by `IsDefaultMusicPath` (via `_lastDefaultMusicPath`, covering both the `.m4a` copy and the `.mp3` transcode-fallback paths) so position-preservation and looping work. Cached forever; first play of each game blocks briefly while FFmpeg runs (synchronous `WaitForExit`, an accepted trade-off for the experimental feature — the help text warns it "might be slow"), then later plays are instant cache hits. Service constructed at the composition root and injected into all three `MusicPlaybackService` construction sites; a null service degrades silently to no trailer audio. `.m4a`/`.aac` confirmed in `Constants.SupportedAudioExtensionsLowercase` so the extracted file plays through the existing pipeline. `src/Services/TrailerAudioService.cs`, `src/Services/ITrailerAudioService.cs`, `src/Services/MusicPlaybackService.cs`, `src/UniPlaySong.cs`, `src/Common/Constants.cs`.

- **"Clear trailer-audio cache" button** in **Settings → Cleanup**. MVVM `ClearTrailerAudioCacheCommand` → `plugin.ClearTrailerAudioCache()` → `ITrailerAudioService.ClearCache()` (reuses the service's deletion logic; no duplicated file-walk in the view). Reports files cleared and bytes freed, or a "nothing to clear" message. `src/UniPlaySongSettingsView.xaml`, `src/UniPlaySongSettingsViewModel.cs`, `src/UniPlaySong.cs`.

### Changed

- **Trailer option relabeled and gated behind FFmpeg.** The Experimental-tab radio is now "Stream audio from the game's EML trailer (no-music games only)" with help text describing extraction, the first-play delay, and the FFmpeg/full-trailer requirements. `IsEnabled` binds to a computed `IsTrailerAudioEnabled` (FFmpeg configured **and** `EnableDefaultMusic` on — consistent with the sibling `DefaultMusicSource` radios), with a "Requires FFmpeg" note shown when it's not configured. The settings-open gate uses a cheap `File.Exists` check (matching the `FfmpegStatus` label) rather than spawning `ffmpeg -version`, so opening Settings never stalls; the runtime path independently re-checks availability and degrades to silence if a present-but-broken FFmpeg fails to extract. `src/UniPlaySongSettingsView.xaml`, `src/UniPlaySongSettingsViewModel.cs`.

### Known Issues

- **System still won't auto-suspend/sleep while Playnite is open** (issue #81, still open — a fix is being attempted). The persistent audio device (v1.3.3 architecture) keeps a Windows audio session active, which blocks sleep (UPS shows under `powercfg /requests` as `[DRIVER]`). The v1.5.3 release triggers — idle-teardown timer (`IdleAudioDeviceTeardownMinutes`), release-on-lock (`OnSessionSwitch`), release-on-suspend (`OnPowerModeChanged`) — did **not** resolve it in the field. Per the reporter's latest testing (2026-06-17), the PC never sleeps in any case (foreground+playing, Win+L locked, or idle/not-foreground), and there is no UPS log evidence that the lock/suspend callbacks fire (his own extension logs `OnPowerModeChanged`; UPS logs nothing for the same events). Suggests the release path isn't actually triggering as designed — under investigation. Workaround: fully exit Playnite when stepping away.

## [1.5.4] - 2026-06-16

Portable-install support: the active-theme music fix that didn't resolve on portable Playnite, plus a settings-tab reorganization for two still-maturing options.

### Fixed

- **Active Theme Music silent on portable Playnite installs** (issue #76, confirmed fixed by the reporter and a theme dev on a portable install). `PlayniteThemeHelper` resolved the theme folder and `fullscreenConfig.json` from hardcoded `%AppData%` / `%LocalAppData%`, but portable installs keep their data folder next to the executable on any drive — so the lookup found nothing and the "Use active theme's UPS audio file" source played silence. New `GetPlayniteDataRoots()` yields `_api.Paths.ConfigurationPath` first (the SDK-provided data root, correct for both portable and installed), then the `%AppData%` / `%LocalAppData%` Playnite folders as fallbacks so the built-in Default theme (historically under `%LocalAppData%`) still resolves for installed users. Both `ResolveActiveThemeDirectory()` and the `fullscreenConfig.json` read route through it; Paths access is null/exception guarded and a `HashSet` dedupes when `ConfigurationPath` equals `%AppData%\Playnite`. `src/Common/PlayniteThemeHelper.cs`.

- **FileLogger fallback log paths hardcoded to `%AppData%\Playnite`.** The two fallback log locations (the extension-folder probe and the final fallback) assumed the installed-mode data root, so on portable installs they pointed at the wrong drive. The `FileLogger` constructor now takes the SDK `ConfigurationPath` (threaded from `UniPlaySong.cs`) and derives both fallbacks from it. The primary log path — the DLL's own directory — was already portable-correct, so only the fallbacks change; `%AppData%` remains the last resort when no SDK path is supplied (e.g. a test harness constructing `FileLogger` directly). `src/Common/FileLogger.cs`, `src/UniPlaySong.cs`.

### Changed

- **"Defer to trailer audio" and "Release Audio When Idle" moved to the Experimental tab.** Both are still being ironed out, so the "Defer to Trailer Audio" default-music option (was Playback) and the "Release Audio When Idle" idle-teardown timer (issue #81, was General → Performance) now live under **Settings → Experimental**. The `IdleAudioDeviceTeardownMinutes` reset moved from `ResetGeneralTab_Click` to `ResetExperimentalTab_Click` to match the control's new home. `src/UniPlaySongSettingsView.xaml`, `src/UniPlaySongSettingsView.xaml.cs`.

- **Trailer option relabeled "Stay silent for games with no music."** The old "Defer to trailer audio when no UPS music is present" label overpromised — UPS can't reach into another plugin to play or unmute its trailer; it only suppresses *its own* music on no-music games so the trailer can be heard uncontested. Help text rewritten to say so plainly. Added `GameMusicFileService.HasTrailerVideo()` (checks for EML's `VideoTrailer.mp4` / `VideoMicrotrailer.mp4`) so the debug log records whether a trailer actually exists for a no-music game — diagnostics only, the silence outcome is unchanged. The EML games path is derived from the SDK `ConfigurationPath` (passed in as `emlGamesPath`) so it resolves on portable installs. `src/Services/GameMusicFileService.cs`, `src/Common/Constants.cs`, `src/Services/MusicPlaybackService.cs`.

## [1.5.3] - 2026-06-14

Two theme-integration features, a new default-music source, and a focus-tracking bug fix.

### Added

- **New theme element `UPS_MusicControl_PauseGamePlayDefault`.** Sibling to the existing `UPS_MusicControl`. Where `UPS_MusicControl` pauses everything when `Tag=True`, this new variant swaps the current game's music out for the user's default music (Bundled Ambient, Random Game, Custom Folder — whatever they picked) and restores game music when `Tag=False`. Theme devs can use it to keep background music playing while the user interacts with a custom panel (tag editor, settings sidebar, property pane) without silence or game-track stutter. Multiple instances stack via OR. The equivalent `{PluginSettings}` binding to `ForceDefaultMusicOverride` works too. See `docs/dev_docs/Theme%20Support/THEME_INTEGRATION_GUIDE.md` for the new section between Examples 5 and 6.

- **First-install auto-detection of UPS audio in the active fullscreen theme.** On first run, UPS checks whether the active fullscreen theme ships a `UPS_BackgroundAudio.{mp3,ogg,wav,flac}` file. If yes, the default-music source is auto-switched from Bundled Ambient to Active Theme Music so the theme's audio plays out of the box. Conservative: only when the theme dev explicitly added the UPS file (never silently copies from `background.*`), only when the user is still on the factory-default source (existing user choices are respected on upgrade), and the check runs once — never re-fires when the user switches themes later. Only the active theme is scanned; UPS doesn't enumerate other installed themes.

- **New default-music source: "Defer to trailer audio when no UPS music is present"** (issue #77). When picked, UPS stays silent on games with no UPS songs so the game's trailer audio (via ExtraMetadataLoader or any other plugin that plays a trailer) can be heard uncontested. If no trailer is configured or the relevant plugin isn't installed, the user gets silence — UPS doesn't request the trailer to play, it just doesn't compete with it. Minimum-viable, no-coupling-with-EML implementation: UPS doesn't reach into another plugin's visual tree to force a MediaElement to play, which keeps it resilient to EML's internal changes.

### Fixed

- **Music no longer resumes when Playnite's Keyboard Launcher opens** (issue #79). Symptom: with Playnite minimized in the background and another app in the foreground, pressing the Keyboard Launcher's global hotkey would cause UPS music to resume even though Playnite's main window wasn't actually back in the foreground. Root cause: `Application.Activated` (the WPF event UPS listened to) fires when ANY window owned by the app gets focus — including the Keyboard Launcher overlay, which is a sibling window to the main window. UPS now checks the foreground window handle against the main-window handle before clearing the FocusLoss pause source. This is the same window-handle check that the focus-loss verify timer already does on the symmetric path; the bug was the asymmetry. Reported by @darklinkpower with a video reproducer.

- **Windows can now auto-suspend / sleep while Playnite is open** (issue #81, reported by @darklinkpower). Since v1.3.3 UPS has kept its audio device open for the lifetime of the plugin — a deliberate trade-off that removes a ~70ms freeze and audible click on every game-switch song change — but Windows reads that open device as an active audio session and won't enter sleep (visible as Playnite under `[DRIVER]` in `powercfg /requests`). Two complementary fixes ship in v1.5.3:
  - **Idle teardown (default 5 minutes, configurable).** After the configured minutes with no music playing, UPS closes the audio device so Windows can sleep on schedule; the next track transparently reopens it. Set via **Settings → General → Performance → "Release Audio When Idle"** (range 0–60 minutes; 0 keeps the device open at all times, the pre-v1.5.3 behavior). Implemented for both the SDL2 and NAudio backends.
  - **Explicit power-state opt-out.** UPS now calls `SetThreadExecutionState(ES_CONTINUOUS)` so it never contributes an explicit "keep awake" hint of its own. Always on, no configuration, no downside.

## [1.5.2] - 2026-06-06

Point release covering two distinct issues: a rework of the Active Theme Music option after a reported file-handle-contention bug class, and a fix for the External Audio detector treating a launched game's own audio as an external source — which combined with `KeepPausedAfterExternalAudio` could leave music stuck in a paused state after game exit.

### Fixed

- **Music stuck paused after exiting a windowed game with `KeepPausedAfterExternalAudio` on.** Reported with log evidence by a user playing windowed (not fullscreen) games. Root cause: the External Audio detector ([src/UniPlaySong.cs:2022-2040](src/UniPlaySong.cs#L2022-L2040)) doesn't know anything about game state — it just polls system audio sessions for non-UPS audio output and triggers `PauseSource.ExternalAudio` when it sees any. When a user launched a game while the music was playing, the game's own audio output was correctly identified as "external" (UPS can't tell the difference between Discord and a game), and `ExternalAudio` was stacked on top of `GameStarting`. With windowed games this hit a particularly bad loop: game audio oscillates (brief silence between sound effects → detector flips `_externalAudioDetected = false` → silence ends → flips back to `true` again), and each oscillation triggered the `KeepPausedAfterExternalAudio` sticky-pause early-return. Result: at game-stop time, `RemovePauseSource(GameStarting)` ran but `ExternalAudio` was still in the set, so music never resumed until the user clicked play manually. v1.5.2 adds a single-line gate at the External Audio "detected" branch: if `GameStarting` is currently active, skip adding `ExternalAudio` (the audio is almost certainly the game itself, not a real external source). Gate uses a new `IMusicPlaybackService.HasPauseSource()` peek method ([src/Services/IMusicPlaybackService.cs:26](src/Services/IMusicPlaybackService.cs#L26) + one-line implementation in `MusicPlaybackService.cs`). Doesn't change behavior when no game is running — Discord, Spotify, Zoom calls, etc. still pause UPS the way they always did. Doesn't change behavior when `KeepPausedAfterExternalAudio` is off.

### Changed

- **Active Theme Music source reworked: strict `UPS_BackgroundAudio.{mp3,ogg,wav,flac}` filename, no fallback to `background.*`.** The pre-v1.5.2 implementation scanned the active fullscreen theme's `audio/` folder for `background.{mp3,ogg,wav,flac}` — the *same* file Playnite's built-in SDL player opens in fullscreen mode. Two players, one file handle → file-handle contention, partial reads, looping artifacts, silence, or in the reported reproducer a 4× / second EOF-loop on Aniki ReMake's intentionally-short 0.16s stub. v1.5.2 changes the convention: UPS now ONLY reads `UPS_BackgroundAudio.{mp3,ogg,wav,flac}` from the theme's `audio/` folder. No fallback to `background.*`. Theme developers must add the UPS-named file for the option to work. The radio button label changed to "Use active theme's UPS audio file (advanced — theme support required)". See `docs/dev_docs/Theme%20Support/THEME_INTEGRATION_GUIDE.md` for the updated theme-dev guidance. Code: `src/Common/PlayniteThemeHelper.cs` reworked end-to-end (`FindActiveThemeUpsAudioFile`, `GetActiveThemeStatus`, `CreateUpsAudioFromBackground`, `InvalidateCache`); call sites updated in `src/Services/MusicPlaybackService.cs:474-482` and `:811-826`.

- **New: four-state Settings UI panel for Active Theme UPS Audio.** The radio button now drives a visible status panel beneath it that reflects what UPS finds in the active theme: **Ready** (`UPS_BackgroundAudio.*` found — ✓ Detected), **CanBeCreated** (no UPS file but `background.*` exists — shows a one-click button to copy `background.{ext}` → `UPS_BackgroundAudio.{ext}` in the same folder, preserving extension), **Unsupported** (neither file present — ✗ "ask theme dev to add UPS_BackgroundAudio.*"), or **NotApplicable** (Desktop-only / theme lookup failed — ℹ informational). Status is recomputed on settings-tab open and after a successful copy. New ViewModel surface: `ActiveThemeStatus`, four `IsActiveTheme*` booleans, `ActiveThemeCopyResultMessage`, `CreateUpsAudioFromBackgroundCommand`. New converter: `src/Common/NullToVisibilityConverter.cs`.

- **"Compatibility: Pause on Play (Splash Screen Mode)" checkbox renamed to "Pause on Game Launch".** Same setting, same on/off semantic (pre-1.5.2 behavior preserved). The old label made it sound like a niche Splash Screen-specific compatibility flag, which led some users to disable it without realizing they were also disabling the "stop UPS music when a game launches" behavior entirely — there is no other code path that pauses UPS at game launch. Description rewritten to make the consequence explicit, plus a red warning line: *"Keep this ON for normal UPS behavior. Disabling causes UPS music to keep playing in the background while your game is running. Only disable if you're using UPS in Radio Mode to play random library music over your game while the game's own audio is muted."* The Radio Mode use case is the only legitimate reason to turn this off.

- **Legacy `NativeTheme` default music source paths fully retired.** v1.5.0 deprecated this source (audio overlap with Playnite's own player) and added a silent on-load migration to `BundledPreset`. v1.5.2 takes the remaining cleanup step: the legacy `case DefaultMusicSource.NativeTheme:` handlers in `MusicPlaybackService.cs` no longer probe `background.{ext}` — they're now safe no-ops in case hand-edited settings bypass the migration. The `_nativeMusicPath` field is removed. `SettingsService.ValidateNativeMusicFile` collapsed from ~75 lines to a 6-line silent legacy-flag cleanup. The migration on `UniPlaySong.cs:1744-1748` still runs every startup so nobody actually hits the no-op paths.

### Notes for Theme Developers

If your theme historically shipped `background.mp3` for the v1.5.1-and-earlier Active Theme Music feature, the simplest migration is to ship the same audio twice — once as `background.mp3` (for Playnite's built-in player) and once as `UPS_BackgroundAudio.mp3` (for v1.5.2+ UPS users). The two can be identical bytes, or different tracks entirely; your call. Or rely on your users clicking the new copy-helper button in Settings → Playback. See `docs/dev_docs/Theme%20Support/THEME_INTEGRATION_GUIDE.md` for the full rewrite.

## [1.5.1] - 2026-05-25

Point release focused on a reported game-stop pause-source bug, defensive cleanup of long-lived event subscriptions, and a codebase-wide documentation/doc-comment pass per the project style guide.

### Fixed

- **Music silent after game exit until selection change.** Reported by users running `PauseOnFocusLoss` (often alongside `PauseOnMinimize` / `PauseWhenInSystemTray`). When a game exited via Steam BPM, a fullscreen-borderless launcher, a sound-driver hitch, or any path where focus didn't cleanly return to Playnite, the `FocusLoss` (or `Minimized` / `SystemTray`) pause source could survive past game stop because `OnApplicationActivate` never fired to remove it. Music stayed paused until the user changed selection (which doesn't clear window-state sources via `ClearAllPauseSources` — they're preserved — but does eventually nudge the set clean by other means) or restarted Playnite. `OnGameStopped` in [src/UniPlaySong.cs:487](src/UniPlaySong.cs#L487) now defers a re-poll of window state to the next UI tick via `Dispatcher.BeginInvoke(Background)` and drops any window-state pause source whose corresponding condition (`window.IsActive` / `window.IsVisible` / `WindowState != Minimized`) currently says playback should be allowed. Idempotent and safe: removing a pause source that isn't in the set is a no-op, and we never override genuine user state (if Playnite IS still minimized at game-stop time, `Minimized` stays). Doesn't touch the focus-tracking subsystem itself — the activate/deactivate/verify-timer race the user described remains, but the bug it produces no longer survives the next game stop.

- **Event-handler leak in `MusicControl` (top panel control).** `OnUnloaded` removed the control from the static list but never unsubscribed `_settings.PropertyChanged -= OnSettingsChanged`. Each WPF tree rebuild (theme switch, fullscreen↔desktop mode swap, sidebar collapse/expand) leaked one settings handler. Over a long session this stacked to dozens of duplicate `PropertyChanged` fires per setting change. Fix at [src/Controls/MusicControl.xaml.cs:52-58](src/Controls/MusicControl.xaml.cs#L52-L58).

- **Stacked `Ended` handlers in `GmePreviewPlayer`.** If `Play()` was called twice on the same instance without a `Stop()` in between (rare but possible during rapid preview-button mashing), the `_sampleProvider.Ended` subscription would stack and fire `TrackEnded` multiple times per track end. Defensive `-=` before `+=` at [src/Audio/GmePreviewPlayer.cs:83-86](src/Audio/GmePreviewPlayer.cs#L83-L86).

### Performance

- **`DownloadManager.FindBestAlbumMatch` single-pass source bucketing.** Three sequential `albumsList.Where(a => a.Source == ...).ToList()` passes replaced with a single `foreach` switch into three pre-allocated lists. Saves ~5-15ms per album search on libraries with ~100+ candidate albums; reduces transient `List<Album>` allocations. [src/Downloaders/DownloadManager.cs:467-481](src/Downloaders/DownloadManager.cs#L467-L481).

- **`ExtractSeriesNumbers` regex compile removed.** Replaced `Regex.IsMatch(k, @"^\d{1,2}$") && int.Parse(k) <= 20` with a single `int.TryParse + range check + length check`. Saves ~200µs per call on the hot search path. [src/Downloaders/DownloadManager.cs:574-578](src/Downloaders/DownloadManager.cs#L574-L578).

### Changed

- **Documentation comments simplified across the codebase per `CLAUDE.md` style.** XML `/// <summary>` blocks removed where the method/property/enum-value name was self-documenting; converted to inline `//` lines where the comment carried real information; preserved on public APIs that legitimately need `<param>` / `<returns>` / `<exception>` tags. Touched files: `src/Models/Source.cs`, `src/Models/NormalizationSettings.cs`, `src/Services/GameMusicFileService.cs`, `src/Services/MusicPlayer.cs`, `src/Services/DownloadDialogService.cs`, `src/Services/BatchDownloadService.cs`, `src/Handlers/AmplifyDialogHandler.cs`, `src/Handlers/TrimDialogHandler.cs`, `src/UniPlaySongSettings.cs` (EffectChainPreset enum). No behavior changes.

## [1.5.0] - 2026-05-18

> Detailed release notes (full feature breakdown, module structure, upgrade notes): [v1.5.0 release](https://github.com/aHuddini/UniPlaySong/releases/tag/1.5.0).

Quality-of-life and integration release. Four user-visible features land in this version: a per-game music dashboard with stylized backdrop and color theming, a smooth one-click "calm down" mode for ambient music, a randomize-on-startup option for bundled tracks, and a portable Settings Backup tab for moving your UPS config between machines.

### Added

- **Music Info Card** (right-click a game → Music Info Card) — a per-game stats dialog summarizing the game's music library at a glance: file count, total duration, on-disk size, longest/shortest track, average bitrate, and a sortable format breakdown. Includes a scrollable alphabetical song list with format chip, title, file size, and duration columns. Playlist-aware: HES files with M3U sidecars expand into per-track entries (each M3U track is its own row with a distinct chip), and playlist files contribute to the longest/shortest comparison at the per-track level. Available in both Desktop (right-click menu) and Fullscreen (controller-navigable, B/Back to close) flavors. Dialog opens immediately; metadata reads happen async via `Task.Run` so large folders don't block the UI. Cancels in-flight reads cleanly when the dialog closes. **Visual polish**: the game's icon shows beside the title with a soft `DropShadowEffect` glow tinted to the icon's dominant color (extracted by the same `IconColorExtractor` used in the existing IconGlow feature). A top accent strip, format-chip colors, and a faint card-wide tint layer all inherit the same per-game color so each card feels visually tied to its game. The dialog uses a raw transparent WPF Window (same chrome-less pattern as the toast notifications) with the game's `BackgroundImage` heavily blurred at radius 45 underneath a dark veil for atmosphere without sacrificing text readability. Custom titlebar with drag-to-move + close glyph; ESC also closes. Self-contained module under `src/Features/MusicInfoCard/` — Models, Services (`IMusicStatsProvider` + `MusicStatsService`), Views (Desktop + Fullscreen `UserControl`s), and the public `MusicInfoCardHandler` entry point. Two outside-of-module touchpoints in the rest of the plugin: the handler construction in `UniPlaySong.cs` and the right-click menu wiring.

- **Calm Down Mode** (Fullscreen Extensions menu → Calm Down Mode) — applies a low-pass filter (1500 Hz cutoff) and 0.5× volume attenuation to the live audio output, fading in/out over 1.5 seconds with a smooth S-curve. Useful for late-night browsing when the user wants ambient music gently dialed back without stopping it. Implementation lives on the persistent NAudio mixer chain (between `_mixer` and `_volumeProvider`), so it survives song switches, crossfades, and game-music/default-music handoffs. New `CalmDownProcessor : ISampleProvider` polls `CalmDownModeEnabled` every audio `Read()` call — toggling the setting arms an internal S-curve ramp, no song restart or coordinator plumbing required. Independent of `LiveEffectsEnabled` (sits downstream of the per-song `EffectsChain`). Forces the NAudio backend when toggled on; `CreateMusicPlayer` + the diff-event handler in `OnSettingsServiceChanged` handle the SDL2→NAudio promotion automatically. Four tuning knobs (`CalmDownLowPassCutoffHz=1500f`, `CalmDownVolumeMultiplier=0.5f`, `CalmDownFadeLengthMultiplier=2.0f`, `CalmDownTransitionDurationSeconds=1.5f`) live as settings backing fields for power-user tweaking via the settings JSON.

- **Calm Down Mode as a `{PluginSettings}` theme binding.** Theme authors (Aniki ReMake etc.) can drop a `CheckBoxEx` into their quick-options panel bound to `Path=CalmDownModeEnabled, Mode=TwoWay`. New per-property handler in `OnSettingsServicePropertyChanged` bridges theme writes to the backend-swap decision so SDL2→NAudio promotion fires correctly from both lanes (desktop dialog and `{PluginSettings}` markup). `THEME_INTEGRATION_GUIDE.md` updated with the binding table entry, the example block, and the Aniki paste-in.

- **Randomize bundled track every startup** (Settings → Playback → Bundled Ambient) — when enabled, UPS picks a random bundled preset once at Playnite startup and uses it for the entire session. Game-switches keep the same ambient track for consistency; each new Playnite session rolls a fresh pick so users get variety across sessions without the chaos of per-game-switch re-randomization. The manual preset picker is greyed out while randomization is on so it's clear the manual selection is being ignored. New `RandomizeBundledTrackOnStartup` setting (default false). New `BundledPresetService.GetEffectivePresetFilename(settings)` accessor centralizes the manual-vs-random decision for all consumers.

- **Settings Backup tab** (Settings → Backup) — export your UPS configuration to a portable file and re-import on another machine or after a Playnite reinstall. Two formats:
  - **JSON Export / Import** — portable, re-importable backup. Excludes machine-specific values (tool paths for yt-dlp / FFmpeg, custom default music file/folder paths, custom cookies file, Custom Rotation game IDs) so imports don't overwrite your local-only configuration. Includes a `_meta` header with the source UPS version; imports from a different version prompt a confirm dialog. Same `JsonConvert.SerializeObject` + `PopulateObject` round-trip used by the existing global-reset path.
  - **Markdown Snapshot** — one-way human-readable snapshot for sharing in GitHub issues, Discord support channels, or personal notes. Includes derived stats (total games tracked, games with music, total music storage), tool-path validation status (✓ Found / ✗ Not Found), and a "Diff from defaults" table built via reflection. User-specific path prefixes sanitized to environment placeholders (`%AppData%`, `%UserProfile%`, etc.) so snapshots can be pasted into public discussions without leaking the user's Windows username. Sensitive fields like API keys would be redacted as `*****` (mechanism in place, list grows as features land).
  - Both exports use Playnite SDK file dialogs (`Dialogs.SaveFile`, `Dialogs.SelectFile`) for consistent UI theming.
  - New `src/Services/SettingsBackupService.cs` (static class, ~400 lines) + new Backup tab in `UniPlaySongSettingsView.xaml` + click handlers in the code-behind. Two new public methods on the plugin (`ApplyImportedSettings`, `GetSnapshotStats`).

### Fixed

- **Default music no longer wiped by transient null-selection events** — Fullscreen filter-preset switches, Aniki ReMake tab changes, and Solaris filter buttons all briefly empty Playnite's `SelectedGames`. UPS's `HandleGameSelected(null)` path used to unconditionally call `PlayGameMusic(null)` which fired `FadeOutAndStop` and wiped `_isPlayingDefaultMusic` / `_lastDefaultMusicPath` — destroying in-flight default music that should have been session-persistent. The same null-call also triggered an audible "plays for a second, stops, tries to play again" loop when Playnite re-emitted the selection a beat later. Two-layer guard added: (1) coordinator at `MusicPlaybackCoordinator.cs:158-185` checks `IsPlayingDefaultMusic` + `EnableDefaultMusic==true` and treats null-selection as a no-op when default music should persist; (2) defense-in-depth at `MusicPlaybackService.cs:553-571` so any future caller bypassing the coordinator also gets the guard. Fixes "music stops on custom filter preset," "Aniki tab switch restarts music," "Recent Games preset stops default music" reports.

- **Default music now respects active pause sources during fresh load** — when `EnableMusic=off + EnableDefaultMusic=on` and the user navigated from a theme overlay (welcome hub / login screen) directly to a game card, UPS would load default music and immediately `Play()` + `FadeIn()` even though `ThemeOverlay` was still an active pause source. Result: default music played audibly over the welcome hub. The `ResumeDefaultMusic` path at `MusicPlaybackService.cs:547-571` now checks `_activePauseSources` (excluding the about-to-be-removed `DefaultMusicPreservation` source) before kicking off playback. When other sources are active, the file is loaded but Play/FadeIn is skipped — the existing `RemovePauseSource` resume path at line 280-289 (`IsLoaded && !IsActive` → start with fade-in) picks the music up cleanly once the overlay dismisses. Harmonizes with the symmetric path at line 1055 which already had this gate.

- **Randomize bundled track every startup** — three reliability fixes: (1) toggling the flag now actually triggers a default-music reload (previously missing from the change detector); (2) toggling OFF → ON clears the cached session pick so a fresh random preset rolls (previously reused the stale pick); (3) anti-repeat — the previous session's pick is excluded from the candidate pool when the bundled-preset pool has more than one preset, so consecutive Playnite restarts never hear the same random preset twice in a row. `Random` is now seeded from `Guid.NewGuid().GetHashCode()` to avoid `Environment.TickCount` collision on fast restarts. New `LastRandomizedBundledPreset` setting + `BundledPresetService.SetPersistSettingsCallback` so the anti-repeat memory survives Playnite restart.

### Changed

- **"Use Playnite native theme music" default source deprecated; replaced by bundled "Shades of Orange" preset.** The native-theme source caused audible overlap because UPS and Playnite's built-in audio player both tried to play the same `background.mp3` file simultaneously (especially noticeable on the welcome hub / login screen). v1.5.0 ships "Shades of Orange" by Dave Miles (the same track Playnite's default Fullscreen theme uses, sourced from Zapsplat under their Standard License with attribution) as a bundled preset, mirroring the pattern Crowfeather/Playnite already uses publicly. Users who previously had `DefaultMusicSourceOption == NativeTheme` are silently migrated to `BundledPreset` on settings load (their `SelectedBundledPreset` is left untouched; if blank, falls through to the existing validation block). The `NativeTheme` enum value is marked `[Obsolete]` but the ordinal is preserved so existing serialized settings still deserialize cleanly. The "Use Playnite native theme music" radio button is removed from the Settings UI. The legacy switch cases in `MusicPlaybackService` are kept as safety nets (the migration runs on every startup, so they should never fire in practice). Full attribution: see `NOTICES.txt`. In-plugin credit surfaced via Settings → About → Bundled Music Credits.

### Known Issues

- **Toast notification blur effect broken on Windows 11 (recent update)** — Windows 11 systems no longer see toast notifications with the proper acrylic/blur backdrop. Toasts render with a flat colored tint instead of the frosted-glass effect. Root cause is Microsoft's progressive deprecation of the `SetWindowCompositionAttribute` Win32 API across recent Win11 builds (23H2/24H2/25H2) — the API call still returns success at the OS level but the OS no longer honors it visually. **Windows 10 users are unaffected** and continue to see the proper acrylic blur. A future v1.5.x patch will reimplement the toast pipeline against the newer `DwmSetWindowAttribute(DWMWA_SYSTEMBACKDROP_TYPE)` API to restore real Mica/Acrylic on Win11.

## [1.4.6] - 2026-05-09

> Detailed release notes (test scenarios, full bug context): [v1.4.6-beta release](https://github.com/aHuddini/UniPlaySong/releases/tag/1.4.6-beta). Theme integration deep-dive in [THEME_INTEGRATION_GUIDE.md](docs/dev_docs/Theme%20Support/THEME_INTEGRATION_GUIDE.md).

### Added
- **Theme integration via `{PluginSettings}` markup.** Themes can bind UPS settings (`EnableMusic`, `EnableDefaultMusic`, `RadioModeEnabled`, `PlayOnlyOnGameSelect`) directly from XAML — no custom UPS element required, no theme crash if UPS isn't installed. Validated end-to-end against the [Aniki ReMake](https://github.com/Mike-Aniki/Aniki-ReMake) theme. Replaces an earlier reverted approach that added bindable properties to `UPS_MusicControl` (crashed themes with load-order errors). The legacy `UPS_MusicControl` element remains supported for pause/resume bindings.
- **`Enable Game Music` and `Enable Default Music` toggles** in the Fullscreen Extensions menu (Menu → Extensions → UniPlaySong) — paired so users on themes without custom audio bindings can flip both layers from a controller. Toggle only Game Music off to leave ambient running; toggle both off for full silence.
- **Two Bundled Ambient tracks from Mike Aniki** (Hub OST, Login OST) — composer of the Aniki ReMake theme. Included with explicit permission from Mike Aniki for distribution inside UniPlaySong. Pick from Settings → Playback → Default Music Source → Bundled Ambient. Full attribution and permission record in `NOTICES.txt`.
- **HES (TurboGrafx-16 / PC Engine) chiptune support.** Drop a `.hes` + sibling `.m3u` into a game's music folder; UPS auto-advances through every M3U-listed track. Right-click → Chiptunes → "Split HES Tracks" splits a multi-track HES into per-track files for skip/shuffle. New files: `HesM3uParser.cs`, `HesHeaderPatcher.cs`, `HesSplitHandler.cs`.
- **`IMusicPlaybackService.IsInRadioMode`** API — surfaces existing radio-state for consumers (settings handlers, future dashboard / peak-meter UI).

### Fixed
- **Theme `{PluginSettings}` quick-options framework hardened end-to-end against Aniki ReMake.** Audio toggles bound from a theme now react reliably mid-playback, including when no game card is focused, when an overlay clears, or across game switches. Multiple latent settings-routing edge cases addressed across the playback coordinator, playback service, and per-property settings handlers. Architectural rule codified in `TECHNICAL_REFERENCE.md`: settings and game-selection handlers always route through `PlayGameMusic`, never call `Stop()` directly.

### Documentation / Compliance
- **LGPL §6 compliance for bundled GME** — added `NOTICES.txt`, `docs/dev_docs/features/CHIPTUNE_GME_DLL_BUILD.md` (pinned commit + reproducible build), and committed the GME source tarball at `lib/source/gme-source-1815b97.tar.gz`. Bundled `gme.dll` is unmodified upstream at commit `1815b97`; UPS does not maintain a fork.

## [1.4.5] - 2026-04-23

> Detailed release notes (full context, benchmark numbers, before/after logs): [v1.4.5-beta release](https://github.com/aHuddini/UniPlaySong/releases/tag/1.4.5-beta).

### Added
- **yt-dlp version display in Settings → Downloads** — passive readout next to the path field (e.g. `✓ Found · v2025.12.08`), cached by `(path, mtime)` so in-place yt-dlp updates re-probe correctly.
- **Fullscreen search-variant buttons** — OST / Soundtrack / Music / Theme buttons in `SimpleControllerDialog`'s album-selection step, controller-navigable via D-Pad Left/Right.

### Performance
- **YouTube downloads ~30-50% faster on average.** Bundle of changes: `--sleep-requests` reduced 1.0s → 0.3s on full downloads, `--sleep-interval 1-3` removed entirely (yt-dlp source verification confirmed no automatic fallback), single-pass MP3 encoding promoted to default (was experimental), `--no-progress` + `--no-mtime` always-on, `--concurrent-fragments` bumped 3 → 4, and pre-flight `.writetest` probe removed. Savings stack to ~5s on a typical full song.
- **Previews ~3s faster.** Dropped `--sleep-requests` and `--prefer-free-formats` on the preview path; bundled into the always-on improvements above.
- **Cookie mode produces audio-only streams (~2x faster downloads).** With Firefox/Chrome cookies + Deno installed, yt-dlp negotiates to fmt 251 (opus audio-only DASH) instead of fmt 18 (mp4 video+audio fallback). Setting tooltip updated to mention the speedup and account-activity tradeoff.
- **YouTube search top 20 instead of top 100.** `YouTubeClient.Search` no longer pages through continuation tokens; quality unchanged because `BestAlbumPick` favors top-ranked results.
- **FFmpeg version-check cached per session.** Was running per-download; now once per binary mtime. Saves ~30-50ms/song after the first.
- **Dropped per-song log noise from extensions.log.** ~70% reduction in YouTube-download log volume per song. New format suffix `[fmt N]` on the success line for diagnostic visibility.
- **Removed dead `DownloaderLogger` infrastructure.** ~200 lines deleted across DownloadManager / YouTubeDownloader / UniPlaySong / Constants. The `downloader.log` file was never being created on user systems.
- **Removed experimental "Faster YouTube previews" setting.** Shipped briefly; removed after confirming cookie mode + Deno gives users the same architectural win automatically. Net deletion of plumbing across 7 files.

### Fixed
- **Duplicate `PerformSearch` calls (5x network requests per album selection)** — re-entry guard added in `DownloadDialogViewModel.PerformSearch` (`if (IsSearching) return`). Cause unclear; symptom-fixed via idempotency.
- **Cookie mode + forced `player_client` override broke downloads for users without Deno.** yt-dlp auto-skips android/ios when cookies are present, collapsing to web-only which needs nsig. Fix: drop the `player_client` override entirely on cookie path; yt-dlp picks its own cookie-compatible defaults (web_safari etc.).
- **yt-dlp version label stale after in-place update.** Cache key extended to `(path, mtime)` so replacing `yt-dlp.exe` and re-Browsing the same path triggers a fresh `--version` probe.
- **Rename-fallback's pattern-match pass deleted the file the explicit-extension pass just moved into place.** Surfaced as `FileNotFoundException` whenever yt-dlp produced an extension other than `.mp3`. Guard added so the second pass only runs if the first didn't already produce `path`.
- **"Open Music Folder" spawned a new explorer.exe per click and leaked process handles.** New `Common/ShellHelper.OpenFolderInExplorer` centralizes the 8 call sites; uses `ShellExecuteEx` and disposes the `Process` handle immediately.
- **Back button closed the download dialog mid-download.** BACK now disabled while `IsDownloading`; re-enables on completion.
- **No clean exit after download.** New FINISH button appears once a download succeeds; closes with `DialogResult = true`.

## [1.4.4] - In development

### Added
- **SNES `.spc` advertised as a supported format** — already worked end-to-end via `GmeReader`/libgme; About tab and README now list it.

### Fixed
- **Desktop YouTube preview failed on machines with aggressive `%TEMP%` scanning** — Desktop preview path was writing yt-dlp `.part` files to `%TEMP%`, where Defender quarantined them mid-download. Switched to the same `%AppData%\Roaming\Playnite\ExtraMetadata\UniPlaySong\temp` path Fullscreen already used.
- **yt-dlp preview errors silently suppressed** — preview path was passing `--no-warnings --quiet --no-progress`, hiding bot-detection / missing-JS-runtime / DLL-load errors. Flags removed so stderr surfaces for the error-classification block downstream.
- **Download error dialog pointed to the wrong log** — now explicitly directs users to `%AppData%\Playnite\extensions.log` (where `YouTubeDownloader` actually logs) and lists the three usual failure causes.

## [1.4.3] - 2026-04-19

### Added
- **NSF Track Manager (Desktop)** — right-click game → `Chiptunes → NSF Management`. Splits a multi-track `.nsf` into individual mini-NSFs, with optional preservation to `PreservedOriginals/`. Includes a per-track preview player.
- **NSF Track Manager: Edit Loops tab** — set a per-`.nsf` loop-length override (5–600s) when GME's 150s fallback loops short BGM tracks too many times. Persisted as `nsf-loops.json` in the game's music folder.
- **True Crossfade Mode** — opt-in DJ-style overlap on auto-advance transitions (Radio / pool-based default / RandomizeOnMusicEnd). 1–10s window, default 9s. Forces NAudio backend (SDL2's single music channel can't overlap).
- **Automatic Playback on First Launch (Desktop) setting** — when off, music waits for the user's first manual Play. Once unlocked, stays unlocked for the session (resets on Playnite restart).
- **About tab: `.nsf` listed under supported chiptune formats.**

### Fixed
- **NSF mini-files all played track 0** — `GmeReader` now honors the `starting_song` byte at offset 7 of the NSF header. `NsfHeaderPatcher` preserves the original `total_songs` byte (was being overwritten to 1, breaking GME's track index).
- **Short NSF tracks looped for 2:30 instead of advancing** — `GmeReader.Read()` now checks `gme_track_ended()` and short-circuits EOF when the chip emulator signals end. 2-second minimum guards against false-EOF during chip init.
- **Dialog showed "2:30" for every NSF track** — GME returns 150000ms as its own default for unknown lengths; `NsfTrackRow.DurationDisplay` now shows "—" for that sentinel.
- **Auto-play lock re-engaged after toggling Live Effects / Visualizer / True Crossfade** — `RecreateMusicPlayerForLiveEffects` now snapshots the old service's `UserHasManuallyStartedThisSession` flag onto the new service.
- **Song-end fade didn't re-arm after auto-advance** — `OnMediaEnded`'s auto-advance branches now call `MarkSongStart()` after `LoadAndPlayFile` so the fade timer is rescheduled.

### Changed
- **`NsfPreview` pause source defensively cleared on game switch** — guards against the dialog leaking the source on host-window force-close.
- **Play Music State dropdown** renamed `Desktop`/`Fullscreen` → `Desktop Only`/`Fullscreen Only` for clarity. Description now guides users to disable Desktop auto-playback by selecting "Fullscreen Only".
- **YouTube download diagnostic for PyInstaller DLL load failures** — `YouTubeDownloader` now recognizes `[PYI-*:ERROR] Failed to load Python DLL` and logs the fix: delete the `_internal` folder and re-download the SINGLE-FILE `yt-dlp.exe` (not the zip distribution).

## [1.4.2] - 2026-04-18

### Added
- **Fullscreen Volume Boost setting** — opt-in 0–20% nudge to compensate for Playnite's `BackgroundVolume` slider stacking multiplicatively with `MusicVolume` in Fullscreen. Desktop unaffected.
- **Fullscreen Quick Settings Menu** — Menu → Extensions → UniPlaySong surfaces 5 toggles (Live Effects, Radio Mode, Preview Mode, Play Only on Game Select, Music Only for Installed Games) and 2 sub-menus (Reverb Preset, Default Music Source) as controller-navigable items in Fullscreen.
- **Stay Paused After External Audio (Desktop) setting** — when enabled, UPS won't auto-resume after silence is detected; user must manually resume.

### Fixed
- **~1s of game music played during Fullscreen exit** — late theme-state events fired after `OnApplicationStopped` were routed through `HandleThemeOverlayChange` and started a fresh fade-in. Added `_isShuttingDown` flag; teardown-time events now early-return.

### Changed
- **Persistent default-music track on game switch is now the default** for fresh installs (`DefaultMusicContinueSameSong = true`). Existing configs preserved.
- **New `RandomizeDefaultMusicOnEnd` setting** — when disabled, the current default track loops at EOF instead of rolling a new pool pick. Orthogonal to game-music's auto-advance.
- **Fullscreen Quick Settings Menu** items prefixed with `[UPS]` for clarity, and settings now persist to disk via `SavePluginSettings(clone)` (was in-memory only).

## [1.4.1] - 2026-04-18

### Fixed
- **Play Only on Game Select didn't randomize on first song** — `PlayGameMusic` was updating `_currentGameId` during the List-view prep call, so the follow-up Details-view call saw `isNewGame == false` and skipped randomization. Prep call now skips the gameId update; repeat Details-view entries also force-randomize via a new `forceRandomize` flag.
- **Single-track looping went silent with FadeOutBeforeSongEnd enabled** — fade-out ramp continued running on the audio thread after the loop restart, parking volume at 0. Looping branch now cancels the stale fade and applies a fresh fade-in.
- **GME Pause/Resume: UI freezes, silent music, and stuck audio after jingles** — `libgme` isn't thread-safe; the muted-keep-pulling-samples pause approach forced `gme_seek` on resume, blocking the UI for 6–8s. Three-layer fix: `_gmeLock` serializes native calls, `Pause()` detaches the mixer input for `GmeReader` (freezing the emu in place), `Resume()` has a fast-path skipping the seek when within 100ms. `IMusicPlayer.Resume` gained an `onReady` callback so the fader defers `FadeIn` until audio is actually flowing.
- **Song-end fade leaves silent gap before next song** — fade-out ramp duration defaulted to the 0.3s game-switch fade rather than the 3s pre-EOF window, so volume hit 0 with 2.7s of silence remaining. `MusicFader.FadeOut` now accepts a ramp-length override; `ScheduleSongEndFade` passes its own duration.

### Added
- **Fanfare also celebrates "Beaten" status** — new `CelebrateBeaten` toggle (off by default) lets the completion fanfare fire on "Beaten" in addition to "Completed."
- **Abandoned status jingle + toast** — parallel pipeline to the celebration one, with 10 bundled abandoned-category jingles (Mortal Kombat fatalities, Streets of Rage Game Over, etc.), a muted-palette toast (Tombstone / DuskBlue / Rust / etc.), and a customizable message template.

### Changed
- **Play Only on Game Select uses `OnFullscreenViewChanged` event** instead of a 200ms polling DispatcherTimer. Net −14 lines.
- **Jingle playback extracted to `JingleService`** — `PlayCelebrationSound` and `PlayAbandonedSound` collapsed into a single event-driven dispatcher. `UniPlaySong.cs` shrinks ~100 lines.

### Documentation
- **About Tab: Supported Formats section** added.
- **GME chip-support boundary** documented in `SUPPORTED_FILE_FORMATS.md` (most VGMRips packs decode to silence; broader coverage deferred).

## [1.4.0] - 2026-04-16

### Added
- **Retro Game Music Support (GME)** — UniPlaySong now plays `.vgm` chiptune files (Sega Genesis / Mega Drive) via [Game Music Emu](https://github.com/libgme/game-music-emu). New files: `src/Audio/GmeNative.cs` (P/Invoke layer, 11 `gme_*` functions + helpers), `src/Audio/GmeReader.cs` (WaveStream + ISampleProvider, int16→float32 with 1.5x gain boost). Extension registered in `Constants.cs` and dispatched in `NAudioMusicPlayer.CreateAudioReader()`. Format-aware backend switch: `MusicPlaybackService.LoadAndPlayFileFrom()` raises `OnNeedsPlayerSwitch` when a `.vgm` is encountered on SDL2; `UniPlaySong.HandlePlayerSwitchForFormat()` recreates the player as NAudio using the same pattern as `RecreateMusicPlayerForLiveEffects()`. Native DLLs (`gme.dll` 221 KB LGPL, `z.dll` 77 KB zlib) built as x86 and bundled in `lib/`; `scripts/package_extension.ps1` copies both into the `.pext`. Verified end-to-end on `.vgm` with metadata parsing, YM2612+PSG output, and track transitions.
- **Faster YouTube Previews** — Preview downloads now use `--download-sections "*0:00-0:40"` to download only the first 40 seconds at the protocol level, instead of downloading the full track and trimming with FFmpeg. Reduces bandwidth and wait times.
- **Browser Cookie Support** — Added Chrome, Edge, Brave, and Opera as cookie source options alongside Firefox. All use yt-dlp's `--cookies-from-browser` with the corresponding browser name. `CookieMode` enum expanded; `YouTubeDownloader` uses a switch for browser-to-argument mapping.

### Fixed
- **GME Silent Next-Track** — Removed GME's internal fade (`gme_set_fade`) which overlapped with NAudio's `ScheduleSongEndFade` fader and could leave the next song stuck at volume 0. `GmeReader.Read()` now signals EOF via position tracking (`gme_tell >= play_length`) and lets NAudio's fader own all fade transitions.
- **GME x86 Build** — Rebuilt both `gme.dll` and `z.dll` as 32-bit (Win32) after initial x64 build caused `BadImageFormatException` in Playnite (which runs as a 32-bit process).
- **Source Downloads Consistency** — Cookie mode was missing `--audio-quality 0` (defaulting to 128kbps), `--no-playlist`, and `--extractor-args`. All download modes (no cookies, browser cookies, custom file) now use identical yt-dlp arguments.

### Documentation & Licensing
- **License Attribution: GME + zlib** — `LICENSE` updated with Game Music Emu (LGPL v2.1+, dynamic linking via P/Invoke) and zlib attributions for the new bundled native libraries.
- **Bundled vs External Tools** — `LICENSE`, `README.md` Credits, and `DEPENDENCIES.md` now distinguish redistributed libraries from user-installed tools (yt-dlp, FFmpeg, Deno).
- **New Dev Doc** — Added `docs/dev_docs/SUPPORTED_FILE_FORMATS.md` summarizing supported audio formats with verification status per format.

## [1.3.12] - 2026-04-13

### Fixed
- **Normalization Codec Mismatch** — Normalization always used `libmp3lame` regardless of input format, encoding MP3 data into `.ogg`/`.flac`/`.wav` files. Added `ResolveCodecArgs()` to auto-detect the correct codec from the input file extension. Default changed from `libmp3lame` to `auto`. Added high-quality VBR settings (`-q:a 0` for MP3, `-q:a 6` for OGG) instead of FFmpeg's 128kbps CBR default. Settings UI changed from free-text to dropdown (Auto, MP3, OGG Vorbis, FLAC, WAV).
- **Silence Trim OGG Support** — `AudioTrimService` was missing OGG codec mapping (fell through to `-c:a copy`). Added `-c:a libvorbis -q:a 6` for `.ogg` files, matching the pattern used by all other audio services.
- **External Audio Pause Detection** — "Pause on External Audio" silently failed due to an `InvalidCastException` when creating NAudio's `MMDeviceEnumerator` on a ThreadPool (MTA) thread. Replaced with `AudioSessionDetector` — a direct WASAPI COM interop implementation that bypasses NAudio's COM wrapper entirely.
- **Radio Mode Login/Welcome Screen Bypass** — Radio Mode ignored theme overlay pauses and played immediately on fullscreen startup. Two fixes: (1) `ClearAllPauseSources()` now preserves `ThemeOverlay` so `HandleGameSelected` → `Stop()` doesn't wipe the theme's pause request. (2) The direct `StartRadioPlayback()` call in `OnApplicationStarted` now checks `IsPaused` before starting, respecting active theme overlays.
- **Radio Mode + Installed Games** — Radio Mode and `MusicOnlyForInstalledGames` now work together properly. Installed games play their own music, uninstalled games resume radio from the full pool. `StartRadioPlayback()` now uses `_fader.Switch()` when music is already playing for smooth transitions.

- **Fullscreen Download Dialog Back Navigation (fix attempt)** — Pressing B to go back from song selection to album selection no longer re-searches the network. Uses cached album results instead, preventing misleading "Invalid album selection" error messages. Minor visual/display fix — download functionality is unaffected.

### Changed
- **Theme Compatible Login Skip** — Updated description to clarify this option is only needed for fullscreen themes that don't natively support UPS via `UPS_MusicControl`. Themes with built-in integration (like ANIKI REMAKE) handle login/welcome screen pausing automatically.
- **Tool Path Validation** — yt-dlp and FFmpeg path settings now show validation status ("✓ Found" / "✗ Not found") on settings open. Descriptions updated to clarify paths must point to the actual `.exe` files. yt-dlp description notes that `deno.exe` should be placed in the same folder for YouTube support.

## [1.3.11] - 2026-04-11

### Added
- **Active Theme Music Source** — New default music option: "Use active fullscreen theme's background music (If Available)." Detects the currently active fullscreen theme and plays its bundled `audio/background.mp3` through UPS's own audio pipeline with fade-in, volume control, and proper suppression. Works with themes that use Playnite's standard `background.mp3` convention (e.g. Solaris, Playnite Default). Themes that manage audio through other means (e.g. ANIKI REMAKE) are not supported. Theme ID resolved via reflection on `FullscreenSettingsAPI` with fallback to `fullscreenConfig.json` parsing. Handles both user-installed themes and the built-in default theme.
- **Add Music File** — New menu option to browse and add local audio files to any game. Desktop mode: standard `OpenFileDialog` filtered to `.mp3/.wav/.ogg/.flac`. Fullscreen mode: Material Design controller-friendly file browser (`ControllerAddMusicDialog`) with predefined folder locations (Downloads, Music, Desktop, Documents, current game folder), subfolder navigation, file size display, and full D-pad/shoulder/trigger support. File is copied (not moved) to the game's music directory with duplicate name handling.

### Fixed
- **Skip First Selection Double-Skip** — "Do not play music on startup (Fullscreen)" previously required two game selections instead of one. The skip state was being reset redundantly in `OnApplicationStarted` after already being consumed by the initial auto-select, causing the user's first manual selection to be skipped as well.

### Changed
- **Playnite SDK** — Updated from 6.15.0 to 6.16.0 (Playnite 10.52).

## [1.3.10] - 2026-03-29

### Added
- **External Control via URI Handler** — New `ExternalControlService` enables external tools (Stream Deck, AutoHotkey, PowerShell, desktop shortcuts) to control playback via Playnite's `playnite://uniplaysong/` URI protocol. Supported commands: `play`, `pause`, `playpausetoggle`, `skip`, `restart`, `stop`, `volume/{0-100}`. Invalid commands show Playnite notifications; valid commands execute silently.
- **Bulk Audio Format Conversion** — New `AudioConversionService` + `ConversionDialogHandler` for converting all music files to OGG or MP3 at selectable bitrate (128/192/256 kbps). Parallel processing (up to 3 workers). Temp file pattern (`.converting`) protects originals during FFmpeg execution. Optional backup with `-preconvert` suffix. Completion report shows converted/failed counts and space saved. Located in Settings > Editing > Bulk Actions > Format Conversion.

### Fixed
- **NAudio Restart Song** — `NAudioMusicPlayer.Play(TimeSpan.Zero)` silently skipped seeking to position zero because the guard `startFrom > TimeSpan.Zero` excluded `TimeSpan.Zero` (which equals `default(TimeSpan)`). Songs appeared to restart but continued from the current position. Now always sets `_audioFile.CurrentTime` regardless of the `startFrom` value. Affects any code path calling `RestartCurrentSong()` with Live Effects or Visualizer enabled.
- **NAudio Instant Pause Not Silencing** — `AddPauseSourceImmediate()` called `_musicPlayer.Pause()` without setting volume to 0 first. NAudio's persistent mixer architecture means "logical pause" only sets a flag — the audio chain continues outputting at the last volume level. Now sets `Volume = 0` before logical pause, matching the pattern used by jingle and dashboard pauses. Affects External Audio instant pause when Live Effects or Visualizer is enabled.

### Changed
- **Fullscreen Performance** — `OnGameSelected` visual effects (dynamic color extraction, icon glow, list hover glow, sidebar glow) now gated behind Desktop mode only. Fullscreen game selection is purely coordinator + playback logic — no unnecessary visual tree walks or SkiaSharp rendering.
- **External Audio Poll Timer** — Timer no longer starts unconditionally at plugin load. Only starts when `PauseOnExternalAudio` is enabled; dynamically starts/stops when the setting changes. Eliminates ~1 ThreadPool wake per second for users with the setting disabled (default).
- **Memory Leak Fix** — `Games.ItemUpdated` event now properly unsubscribed in `OnApplicationStopped()`.

## [1.3.9] - 2026-03-28

### Changed
- **Controller Input: SDK Migration** — All 5 controller dialogs (File Picker, Delete Songs, Download, Amplify, Waveform Trim) migrated from XInput polling to Playnite SDK 6.15 event-driven controller input. Supports Xbox, PlayStation, Switch Pro, and generic controllers via SDL2. Zero CPU when idle — no more 30Hz polling loops.
- **Controller Infrastructure** — New `IControllerInputReceiver` interface and stack-based `ControllerEventRouter` for centralized event routing. Nested modal dialogs properly push/pop on the receiver stack.
- **DialogHelper Modals** — Confirmation and message dialogs now use SDK events instead of XInput polling. Yes/No buttons are focus-navigable via D-pad (Playnite's built-in D-pad→keyboard translation).
- **Login Bypass** — Controller login dismiss replaced XInput polling with SDK `OnControllerButtonStateChanged` override.
- **D-Pad Navigation Speed** — Debounce reduced from 300ms to 150ms across all controller dialogs for snappier scrolling.
- **XInputWrapper Removed** — `XInputWrapper.cs` deleted. `ControllerDetectionService` (presence detection) retained separately.

### Fixed
- **Amplify Dialog: Music Not Resuming** — After amplifying a song and closing the dialog, the newly amplified song now continues playing instead of stopping.
- **Delete Dialog: B Button Leak** — Pressing B to close the delete dialog no longer triggers an unwanted delete confirmation popup.
- **OGG Audio Editing** — Amplify and Trim audio features now fully support `.ogg` format. Waveform generators use `OggFileReader` for loading, gain adjustment, and trimming OGG Vorbis files.
- **Confirmation Dialog Buttons** — Yes/No buttons now have rounded corners matching the highlight style.
- **Modal Dialog Controller Restore** — After a confirmation modal closes, the parent dialog's controller input is properly restored via the receiver stack.

### Added
- **Play Only on Game Select [Fullscreen Mode]** — New setting in Playback tab. Default/ambient music plays while browsing the game grid. Game-specific music only plays when you enter a game's detail view (A button). Automatically reverts to default music when returning to the grid. Uses Playnite SDK's `ActiveFullscreenView` (List vs Details) with a 200ms view-change monitor. Desktop mode unaffected. (#75)
- `IControllerInputReceiver` — interface for dialogs receiving SDK controller events
- `ControllerEventRouter` — stack-based router with registration cooldown and `DispatcherPriority.Input` dispatch for modal compatibility
- `OnControllerButtonStateChanged` + `OnDesktopControllerButtonStateChanged` — SDK overrides in UniPlaySong.cs for both Fullscreen and Desktop modes
- Continuous D-pad repeat via `DispatcherTimer` in Amplify (gain adjustment) and Trim (marker movement) dialogs

## [1.3.8] - 2026-03-24

### Fixed
- **OGG Vorbis Playback** — OGG files placed in game music folders were silently ignored. Two issues: `.ogg` was missing from the supported extensions list (dropped during a prior cleanup), and NAudio's `AudioFileReader` falls back to Windows Media Foundation for unknown formats, which fails with `COMException 0xC00D36C4` on systems without an OGG codec. Files are now recognized and play correctly on both SDL2 and NAudio backends.
- **Open Log Folder** — The "Open Log Folder" button in Settings crashed with `DirectoryNotFoundException` on non-standard Playnite installs (e.g. portable installs in `AppData\Local`). The path was hardcoded to `AppData\Roaming\Playnite\Extensions`. Now uses the actual DLL location, which works for any Playnite install type.
- **Music Blocked on Startup** — Transient runtime flags (`ThemeOverlayActive`, `VideoIsPlaying`) could get stuck as `true` if set by a theme during startup, permanently blocking automatic music playback. Now reset to `false` on every launch.
- **External Audio Detection Thread Safety** — Shared state flags between the external audio polling timer (ThreadPool) and the UI thread are now marked `volatile` to prevent stale reads during mode switches or rapid state transitions.

### Added
- **Native OGG Decoding** — New `OggFileReader` wrapper around NVorbis provides codec-independent OGG Vorbis decoding for the NAudio pipeline. No Windows codec or third-party codec pack required. SDL2 already had built-in OGG support via stb_vorbis.
- **NVorbis dependency** — Pure managed OGG Vorbis decoder (79 KB). No native binaries.

### Changed
- **Wallpaper Engine Default Exclusion** — `wallpaper64`, `wallpaper32`, and `webwallpaper32` are now excluded from external audio detection by default. Wallpaper Engine's persistent audio output caused constant pause/resume cycling. Existing users get the new exclusions automatically via settings migration.

## [1.3.7] - 2026-03-15

### Fixed
- **Live Effects Toggle Not Working** — Turning off Live Effects while the Spectrum Visualizer or Peak Meter was enabled had no effect — reverb and other audio effects continued playing. Root cause: the EffectsChain only checked individual effect toggles (ReverbEnabled, etc.) but never checked the master `LiveEffectsEnabled` switch. When NAudio stayed active for the visualizer, effects kept processing. Fix: EffectsChain now bypasses all processing when `LiveEffectsEnabled` is false, regardless of individual effect states.

## [1.3.6] - 2026-03-09

### Added
- **Music Library Dashboard** (Experimental, Desktop only) — Full-page music library browser accessible from the Playnite sidebar. Harmonoid-inspired tabbed interface (Games, Tracks, Artists, Genres, Stats) with persistent now-playing bar. Game card grid with icons, song counts, and durations. Game detail view with track listing and Play All. Search filtering. Independent NAudioMusicPlayer decoupled from main playback via `PauseSource.Dashboard`. Radio mode for library-wide shuffle. Expanded now-playing overlay with large cover art and transport controls. Audio-reactive game card glow. Player lazily created and fully disposed when dashboard closes. Enable in Settings → Experimental.
- **Fade Out Before Song End** — When Radio Mode or Randomize on Song End is active, a configurable fade-out (1–5s, default 3s) starts before the song finishes naturally, creating a smooth transition instead of an abrupt cut. Works with both SDL2 and NAudio backends. Setting: Playback tab.
- **Icon Glow** (Experimental, Desktop only) — Adds a multi-layer neon glow effect around the selected game's icon. The glow color is automatically extracted from the game icon using HSV-based color analysis. Two rendering layers: a SkiaSharp pre-rendered outer glow image behind the icon, plus a WPF DropShadowEffect inner halo on the icon itself. When Live Effects/Visualizer is active (NAudio backend), the glow reacts to music in real-time using bass FFT energy, adaptive gain control, common mode subtraction, three-stage cascaded smoothing, spectral flux onset detection, and a fast punch signal for beat responsiveness. When NAudio is not active, falls back to a gentle sine-wave pulse animation (configurable speed) or static glow. Settings: Experimental tab — Glow Intensity, Glow Size, Pulse Speed, Audio Sensitivity, with a dedicated Reset button.
- **List Icon Glow** (Experimental, Desktop only) — Applies glow effects to game icons in Playnite's list/grid view. The selected game gets a full SkiaSharp-rendered glow wrapped behind the icon, while hovered games get a lightweight DropShadowEffect. Glow colors are extracted from each game's icon art. Includes a "Subtle" mode option for softer glow values. Fade-in (150ms) and fade-out (120ms) animations prevent visual flicker during game selection changes. Independent toggle from the main Icon Glow reactor. Settings: Experimental tab.
- **Sidebar Glow Presets** (Experimental, Desktop only) — 22 audio-reactive animation presets for the sidebar area behind game icons. All presets use `CompositionTarget.Rendering` (~60fps) with delta-time normalization for frame-rate independence. Audio energy sourced from `VisualizationDataProvider.GetLevels()` (NAudio) with EMA smoothing (fast attack/slow decay), sine-wave fallback when NAudio is unavailable. Shared canvas injection pattern (`InjectEffectCanvas`/`RemoveEffectCanvas`) wraps the original sidebar child in a Grid with a Canvas overlay. Game icon colors extracted via `IconColorExtractor` tint all effects. Presets:
  - **Original 4:** Breathing (opacity pulse), Glow Bars (VU meter fill), Plasma Grid (color wash), Pixel Grid (pixelated cells)
  - **Iteration 2 (8):** Rain Drops (digital rain columns), Waveform (oscillating sine), Fire (bottom-up flame cells), Starfield (rising sparks), Ripple (concentric rings), Aurora (flowing horizontal bands), Heartbeat (EKG scrolling line with time accumulator), Waterfall (spectrogram color bands with time accumulator)
  - **Shader-inspired (6):** Nebula (Lissajous point cloud), DNA Helix (double helix with 3D depth from cos), DNA Helix Bloom (helix + RadialGradientBrush halos), Matrix (green character rain streaks), Laser (16 converging rainbow beams from ShaderToy WdscR4), Pulse Waves (4 layered glowing sine waves from Guyver shader)
  - **Shader-inspired iteration 2 (4):** Voronoi (glowing vertical polyline distorted by Voronoi noise hash), Equalizer Grid (4×20 bar grid with nested sine-driven widths), Snow (5-layer parallax snowfall with sine drift), Neon Line (smooth vertical beam with 1/abs glow)
  - Settings: Experimental tab → Sidebar Glow → Mode dropdown.

### Improved
- **Pause on External Audio** — Fixed potential reliability issues with external audio detection. Audio device COM object now properly disposed each poll tick (prevents stale session data and COM reference leaks). Individual audio sessions are now error-isolated — a bad session (crashed process, driver issue) no longer aborts the entire scan. Added diagnostic logging for COM and per-session errors to aid troubleshooting.

## [1.3.5] - 2026-03-08

### Improved
- **Open Music Folder** - When "Open Music Folder" is selected for a game with no existing music folder, a Yes/No dialog now asks if you want to create the folder and open it in Explorer. Previously showed a static info popup with the raw folder path. Selecting Yes creates the folder and opens it immediately; No cancels silently.
- **Create Music Folders for All Games** - New bulk action in Settings → Editing. Creates a music folder for every game in the library that doesn't have one yet. Reports how many folders were created on completion.
- **Game Folder Breadcrumbs** - Each game music folder now contains a `[Game Name].txt` file identifying the game by name and ID. Created automatically on folder creation, on "Open Music Folder" for existing folders, and retroactively for all existing folders via the bulk action. Makes raw folder browsing readable without needing to cross-reference GUIDs.
- **Game Index File** - Running "Create Music Folders for All Games" generates a `_game-index.txt` in the parent `Games/` directory listing all games with music folders and their IDs, sorted alphabetically.
- **Open Game Index** - New button in Settings → Editing → File Management opens `_game-index.txt` directly in the default text editor. Shows a helpful prompt if the index hasn't been generated yet. The "Original File Management" section has been renamed to "File Management".

### Added
- **Localization Infrastructure** - Foundation for community translation support. Implements WPF `ResourceDictionary` locale loading at startup (`LoadLocalization()`): detects system locale, tries to load a matching `Localization/{locale}.xaml` file compiled into the assembly, falls back to `en_US.xaml`. `ResourceProvider.GetString(key)` helper provides safe fallback to the key name if a string is missing. English reference file (`src/Localization/en_US.xaml`) defines the canonical key contract with ~30 seed strings. String extraction from C# dialogs and XAML labels is deferred until a translator is available. See `docs/archive/plans/2026-03-08-localization-plan.md` for the full extraction plan.

## [1.3.4] - 2026-03-07

### Notice
GitHub suspended this account in February 2026 without notice or explanation. The account has since been restored. Out of an abundance of caution, and following discussion with the Playnite developer, certain features have been removed to minimize potential liabilities. A Gitea mirror has been established at [gitea.com/aHuddini/UniPlaySong](https://gitea.com/aHuddini/UniPlaySong) as a permanent backup.

### Removed
- **Download Sources** - Download sources have been removed to avoid potential DMCA issues.
- **Bulk Download** - "Download Music for All Games" button removed from Settings → Downloads.
- **Search Hints Online Updates** - The search hints database no longer checks for or downloads online updates. A bundled database is included with the extension, or you can load a custom database file via Settings → Search.

### Added
- **Game Property Filter** - Play game-specific music only for games matching certain platforms, genres, or sources. Configure via Settings → Playback → Game Property Filter. Uses OR logic across all selected criteria — a game matches if it belongs to any selected platform, genre, or source. Games that don't match fall through to default music.
- **Filter Mode** - Play game-specific music only when a Playnite filter is active. When enabled, switching to unfiltered ("All") view falls through to default music; applying any filter (platform, completion status, genre, custom preset, etc.) restores game-specific playback. Covers both criteria-based filters and Playnite's built-in quick-filter presets (Recently Played, Most Played). Configure via Settings → Playback.
- **Radio Mode** - Continuous background music from a fixed pool, ignoring game selection entirely. Four sources: Full Library (shuffles every song in your library), Custom Folder, Custom Game Rotation, and Completion Status Pool. Overrides both game-specific and default music while active. Skip and Now Playing work as expected. Configure via Settings → Playback → Play Methods.

### Changed
- **External Audio Pause Default** - "Pause on external audio" is now disabled by default. Previously enabled by default, which surprised new users with music stopping when launching games that played audio. Can be re-enabled in Settings → Pauses.

## [1.3.3] - 2026-02-22

### Fixed (Critical — NAudio Audio Pipeline)
- **Audio Artifact Eliminated** - Resolved a longstanding tremolo/stutter/doppler audio artifact that occurred when Live Effects or Visualizer was enabled. This artifact was unknowingly present since Live Effects were introduced in v1.1.4, manifesting as audible flutter during game switching and pause/resume. Root cause: the fader applied ~60 discrete volume steps/second via a `System.Timers.Timer`, and the EffectsChain's reverb feedback loops amplified the rate-of-change discontinuities at each step boundary into audible tremolo.
- **Per-Sample Volume Ramping** - Replaced timer-based discrete volume stepping with `SmoothVolumeSampleProvider`, which applies volume changes per-sample on the audio thread (44,100+ increments/second). Zero discontinuities through reverb, zero timer jitter, zero rate-of-change artifacts.
- **Logical Pause (NAudio)** - `WaveOutEvent` now stays running during pause (outputting silence at volume 0) instead of using `Pause()`/`Play()`. The old approach caused stale pre-rendered buffer blips on resume because NAudio pre-renders audio buffers. Position is saved on pause and restored on resume so the song doesn't drift while paused.
- **Fader Stall Recovery** - Short audio clips (sound effects, jingles) that reach EOF during a fade-out ramp no longer permanently freeze the fader and break all playback controls. The fader now detects when the audio thread has stopped processing samples and force-completes pending switch/pause/stop actions.
- **Pause Respected on Song End** - Music no longer silently auto-advances to the next song while paused. With logical pause, `WaveOutEvent` reaches EOF at volume 0 and fires `MediaEnded`; this is now properly ignored when paused.
- **MusicFader Rewrite** - The fader timer no longer steps volume directly. It monitors the audio-thread ramp for completion and dispatches phase transitions (stop/play for song switches, pause actions, etc.). This eliminates all timer-driven volume artifacts.
- **Short Track EOF During Pause** - Short songs that reached EOF while logically paused (volume 0, still in mixer) would stall the fader permanently. The mixer auto-removes inputs on EOF, but `IsActive` still returned true because `_logicallyPaused` wasn't cleared. Fixed: `OnSongEnded` clears logical pause state; `Resume()` re-adds to mixer if song was auto-removed.
- **Interrupted Song Switch** - If a pause source (e.g., game starting) arrived during a mid-fade song switch, the pause overwrote the fader's pending action, orphaning the new song load. Fixed: `MusicFader.HasPendingPlayAction` detects orphaned loads; `RemovePauseSource` executes them on resume.

### Fixed
- **Default Music Pool Sources — Media Controls** - Skip, Now Playing display, and Song Progress bar now work correctly when Custom Folder (Playlist), Random Game, or Custom Game Rotation is selected as the default music source. Previously these controls were non-functional or showed stale data with pool-based sources.

### Added
- **Persistent Mixer Architecture** - NAudio backend now uses a single `WaveOutEvent` + `MixingSampleProvider` that lives for the lifetime of the player. Songs are swapped via `AddMixerInput()`/`RemoveMixerInput()` instead of creating and destroying a `WaveOutEvent` per song. Eliminates the ~70ms UI-thread freeze from Windows audio API calls on every game switch.
- **Configurable Fade Curves** - Five fade curve types, independently selectable for fade-in and fade-out via Experimental settings: Linear, Quadratic, Cubic, S-Curve, and Logarithmic. Default: Quadratic fade-in, Cubic fade-out.

### Changed
- **Fade Duration Slider** - Refined range from 0.05–10s to 0.10–5s with finer 0.05s snap-to-tick granularity. Wider slider (200px), cleaner labels, and an informational note about how Live Effects influence fade perception.
- **Fade Duration Constants** - `MinFadeDuration` 0.05→0.10, `MaxFadeDuration` 10.0→5.0.

### Performance
- **Zero-Cost Song Switching (NAudio)** - Close + Load + Play now takes **0ms** with the persistent mixer (was ~70ms per game switch). Song preloading during fade-out further eliminates AudioFileReader construction time.
- **Deferred Song Switch Execution** - Song switch completion (Close + Load + Play) is deferred to a `Dispatcher.BeginInvoke(Background)` frame so the fader timer tick doesn't block the UI thread.

## [1.3.2] - 2026-02-20

### Added
- **Global Media Key Control** (Experimental) — Win32 `RegisterHotKey` for global Play/Pause / Next / Previous / Stop. Works when Playnite isn't focused.
- **Taskbar Thumbnail Media Controls** (Experimental) — Previous/Play-Pause/Next buttons in the Windows taskbar preview pane via WPF `TaskbarItemInfo`. Desktop only.
- **Auto-Cleanup Empty Folders** — empty game music directories removed after deletion (also cleans up `.primarysong.json` leftovers).
- **M3U Playlist Export** — per-game / multi-game / library-wide export to extended M3U with `#EXTINF` entries and absolute paths.
- **Extended Default Music Sources** — Custom Folder, Random Game, Custom Game Rotation. New "Continue Same Song" toggle keeps the same default track across game switches.

### Changed
- **Settings tabs reorganized** — pauses moved to dedicated "Pauses" tab, "Audio Editing" → "Editing".
- **Several features graduated from Experimental** — Taskbar Thumbnail Media Controls, Random Game Picker Music, Celebration Toast, External Audio Detection, Idle/AFK Pause, System Lock Pause.
- **Per-Tab Reset Buttons** — each settings tab has a "Reset to Defaults" button. Tool paths preserved on reset.
- **Better out-of-box defaults** — fresh installs now ship with media controls, now playing display, auto-tagging, song randomization, default music preset, live effects (Rehearsal), spectrum visualizer, external-audio pausing, and completion celebration enabled.
- **Bundled Default Music** — preset files renamed; PS2 Menu Ambience added as a fourth option.
- **Style preset tuning** — Rehearsal updated to Reverb-first chain with -1dB makeup gain; all presets capped at 1dB max to prevent clipping.
- **Global Settings Reset rewritten** to use JSON deep clone instead of manual property copying (was missing properties).

### Fixed
- **Play button clears stale pause sources** (Idle, ExternalAudio, SystemLock) on resume. Stale sources previously could persist after long idle or lock/unlock cycles.
- **System Unlock clears idle state** — fixes music not resuming after lock/unlock when idle detection was active.
- **Random Picker music kept playing on close (SDL2 mode)** — deferred playback raced with the close handler. Added `IsActive` guard.
- **Default music skipped for uninstalled games after Live Effects toggle** — player recreation used `forceReload: true` which bypassed the `MusicOnlyForInstalledGames` filter. Changed to `forceReload: false`.
- **Settings silently reset on dialog interactions** — `CreateSettingsWithUpdate` only cloned ~30 of 180 properties; Browse/Select buttons silently zeroed everything else. Now uses JSON deep clone.

## [1.3.1] - 2026-02-18

### Added
- **Auto-Pause on External Audio** (Experimental) — pauses when another app produces audio (NAudio CoreAudioApi session enumeration). Configurable debounce, instant-pause toggle, and exclusion list (OBS excluded by default).
- **Auto-Pause on Idle / AFK** (Experimental) — pauses after no keyboard/mouse input for a configurable timeout (1–60 min, default 15). Win32 `GetLastInputInfo` polling. Doesn't detect gamepad input.
- **Stay Paused on Focus Restore** ([#69](https://github.com/aHuddini/UniPlaySong/issues/69)) — when enabled, music stays paused after alt-tabbing back; press Play to resume. Atomic `ConvertPauseSource(FocusLoss → Manual)` avoids resume blip.
- **Random Game Picker Music** (Experimental) — plays music for each game shown in Playnite's random picker dialog. Restores previous game's music on cancel.
- **Ignore Brief Focus Loss (Alt-Tab)** — only pauses if you actually switch apps. Detects the task-switcher window (`ForegroundStaging` on Win11) and waits for the overlay to resolve.

### Improved
- **Enhanced Library Statistics** (Experimental) — added Average Song Length, Total Playtime, ID3 Tag count, Bitrate Distribution, and Reducible Track Size cards (TagLib# background scan).
- **Settings UI** — General tab gets dedicated "Pause Scenarios" and "Top Panel Display" sections.

### Fixed
- **Focus-loss fade artifact** — reversing a mid-fade-out (quick alt-tab back) caused a volume jump because the fade-in calculation used the old fade-out start time. Fix: backdate the start time so the fade-in continues smoothly from current volume.

## [1.3.0] - 2026-02-16

### Added
- **Completion Fanfare** — celebration jingle on "Completed" status. 11 retro presets, system-beep / preset / custom-file source options. Enabled by default with Streets of Rage Level Clear.
- **Jingle Live Effects** — jingles play through NAudio when Live Effects mode is on, so reverb/filters apply. Main music pauses during the jingle and auto-resumes.
- **Song Count Badge in Menu** — single-game right-click header shows `(N songs)`; submenu has `[ N songs | size ]` info line.
- **Default Music Indicator** — optional `[Default]` prefix in Now Playing when default/fallback music is playing.
- **Experimental Settings Tab.**
- **Celebration Toast Notification** (Experimental) — gold-glow popup on game completion. Auto-dismisses after 6s.
- **Auto-Pause on System Lock** (Experimental) — pauses on Win+L (SessionSwitch event), resumes on unlock.
- **Song Progress Indicator** (Experimental) — thin progress bar in the Desktop top panel. Four configurable positions; 1s timer (not per-frame).
- **Enhanced Library Statistics** (Experimental) — card-grid layout with games-with-music, total songs/storage, format distribution, top-5 games.

### Fixed
- **Play/Pause icon flicker on song transition** — `OnSongChanged` fired before the new song started playing.
- **Skip while paused left play button stuck in paused state** — `PauseSource.Manual` was preserved by `ClearAllPauseSources()`; skip now explicitly removes it.
- **Skip delay when paused** — was running a full fade-out on silence; now loads immediately when already paused.
- **Now Playing text delay on skip** — `OnSongChanged` now fires immediately on skip so title/visualizer/progress update instantly.
- **Skip crossfade smoother** — uses `Switch()` (with preloading) instead of `FadeOutAndStop()` when playing.

### Performance
- **Song progress bar uses 1-second `DispatcherTimer`** instead of `CompositionTarget.Rendering` 60fps loop.
- **NowPlayingPanel** embedded progress bar no longer keeps the 60fps render loop alive when not scrolling/fading.

## [1.2.11] - 2026-02-15

### Added
- **Bundled Default Music Presets** - Three ambient tracks now ship with the plugin, selectable via dropdown in Settings → Playback. New installs default to a bundled preset instead of requiring a custom file path. Existing users are migrated automatically based on their current default music settings
- **Installed Games Only** - New playback setting to only play game-specific music for installed games. Uninstalled games fall back to default music (or silence if default music is off). Disabled by default — enable in Settings → Playback. Reactively re-evaluates music when a game's install state changes in Playnite
- **Hide Now Playing for Default Music** - New sub-option under "Show Now Playing" that collapses the Now Playing panel when no game-specific music is playing (default music active). Settings → General

### Performance
- **Song List Caching** - Directory scans cached in-memory with smart invalidation after file operations. Opt-in toggle in General Settings → Performance
- **Native Music Path Caching** - Cached native music file path at startup instead of scanning per game selection
- **Parallel File Deletions** - Bulk delete operations (Delete All Music, Delete Long Songs) now run in parallel

### Fixed
- **Shuffle Duplicate Sequences** - Fixed identical "random" songs when rapidly switching games in shuffle mode
- **Song Cache Invalidation** - Music now appears immediately after file changes without needing to re-select the game

## [1.2.10] - 2026-02-13

### Fixed (Critical)
- **Fullscreen Performance** - Fixed remaining lag on themes like ANIKI Remake. Desktop-only visualizer components (spectrum visualizer, now playing panel, song metadata service) were being initialized in fullscreen mode where they're never displayed. These are now properly skipped in fullscreen.
- **Native Music Suppression** - Reduced suppression to a single call at startup (matching PlayniteSounds pattern), removing redundant suppress calls from `OnApplicationStarted` and `RecreateMusicPlayerForLiveEffects`.

## [1.2.9] - 2026-02-13

### Added
- **Stop After Song Ends** ([#67](https://github.com/aHuddini/UniPlaySong/issues/67)) — toggle to play songs once without looping or advancing.

### Fixed
- **Fullscreen lag with themes like ANIKI Remake** — eliminated the native-music-suppression polling timer; suppression now fires once at startup.

### Backend
- **Visualizer FFT paused in fullscreen** via `VisualizationDataProvider.GlobalPaused`.

### Removed
- One-time migration code for suppress-native-music setting (v1.2.8 migration; all users migrated).

## [1.2.8] - 2026-02-09

### Fixed
- **Native Music Conflict** - Playnite's vanilla background music could play simultaneously with UniPlaySong when "Use Native Music as Default" was enabled, causing audio overlap with themes like ANIKI Remake
  - "Suppress Playnite Native Background Music" is now independent of Default Music settings
  - Moved to General Settings under "Enable Music" with a clear warning when disabled
  - Existing users are migrated to have suppression enabled

### Removed
- Removed one-time migration code for visualizer defaults and color theme reorder (v1.2.6 migrations — all users migrated)

## [1.2.7] - 2026-02-08

### Fixed (Critical)
- **Spectrum Visualizer Not Responding** - Visualizer bars were completely static for all users without Live Effects enabled. The SDL2 player (default when Live Effects are off) had no visualization data tap, so the visualizer received no audio data ([#66](https://github.com/aHuddini/UniPlaySong/issues/66))
  - NAudio pipeline is now used whenever the visualizer is enabled, regardless of Live Effects setting
  - Visualizer toggle no longer greyed out when Live Effects are off
  - Toggling the visualizer on/off no longer requires a Playnite restart — takes effect immediately

## [1.2.6] - 2026-02-08

### Added
- **Pause on Play (Splash Screen Compatibility)** ([#61](https://github.com/aHuddini/UniPlaySong/issues/61)) — pauses music when clicking Play before the splash screen appears; resumes when the game closes. Database-level game-state detection so it's plugin-load-order independent.

### Fixed
- **Top panel media-control button styling** — corrected font size, removed bold weight that distorted IcoFont symbols, theme-adaptive margins.

### Improved
- **Settings reorganized** — new "Playback" tab; "Audio Normalization" → "Audio Editing", "Search Cache" → "Search". "Open Log Folder" button added under Troubleshooting. Spectrum Visualizer no longer labeled Experimental.
- **Now Playing display** simplified to song title + artist (removed duration/timestamp).
- **Now Playing performance** ([#55](https://github.com/aHuddini/UniPlaySong/issues/55)) — ticker animation capped at 60fps, reducing GPU usage on high-refresh monitors.
- **Spectrum Visualizer overhaul** — enabled by default with Punchy preset + Dynamic (Game Art) colors. 12 new static themes (Synthwave / Ember / Abyss / Solar / Vapor / Frost / Aurora / Coral / Plasma / Toxic / Cherry / Midnight) and 3 Dynamic themes that sample colors from game artwork (Game Art V1, Alt Algo with center-weighted sampling, Vibrant Vibes). Color themes decoupled from presets. Replaced duplicate Terminal theme with Vapor.

## [1.2.5] - 2026-02-07

### Added
- **Audio-Reactive Spectrum Visualizer (Desktop)** — real-time FFT bars with 6 color themes (Classic, Neon, Sunset, Ocean, Fire, Ice), 5 tuning presets, and per-band controls. Best in Harmony / Vanilla themes.
- **Style Presets** — 15+ one-click effect combinations: Huddini styles (Rehearsal, Bright Room, Retro Radio, Lo-Bit, Slowed Dream, Cave Lake, Honey Room), clean presets (Clean Boost, Warm FM Radio, Bright Airy, Concert Live), and character presets (Telephone, Muffled Next Room, Lo-Fi Chill, Slowed Reverb).

### Improved
- **Logging cleanup** — 234 debug logs removed from `extension.log` (89% reduction) during normal operation.
- **Desktop media controls** — tighter button spacing (~24px closer).

### Fixed
- **Music + video audio playing simultaneously after opening/closing settings** — `MediaElementsMonitor` now updates the settings reference; runtime state (`VideoIsPlaying`, `ThemeOverlayActive`) no longer persisted; double-fire property handlers eliminated.
- **Stuck pause** when disabling "Pause on Minimize / Focus Loss / System Tray" while their pause source was active.

## [1.2.4] - 2026-01-30

### Added
- **Auto-Delete Music on Game Removal** - Music files are now automatically cleaned up when games are removed from Playnite ([#59](https://github.com/aHuddini/UniPlaySong/issues/59))
- **Clean Up Orphaned Music** - New cleanup tool removes music folders for games no longer in your library

### Changed
- **Playnite SDK** updated to version 6.15.0

### Fixed
- **Fullscreen Background Music Volume** - Playnite's volume slider now controls UniPlaySong playback in real-time ([#62](https://github.com/aHuddini/UniPlaySong/issues/62))
- **Now Playing GPU Usage** - Fixed animation causing permanent GPU usage when app loses focus ([#55](https://github.com/aHuddini/UniPlaySong/issues/55))
- **Audio Stuttering During Video Playback** - Fixed music repeatedly pausing during trailer/video playback ([#58](https://github.com/aHuddini/UniPlaySong/issues/58), [#60](https://github.com/aHuddini/UniPlaySong/pull/60)) - Credit: @rovri
- **Media Controls After Live Effects Toggle** - Fixed play/pause and skip buttons becoming unresponsive after toggling live effects ([#56](https://github.com/aHuddini/UniPlaySong/issues/56))
- **Manual Pause Not Respected on Game Switch** - Pressing pause then switching games now properly stays paused

## [1.2.3] - 2026-01-18

### Added
- **Bulk Delete Music (Multi-Select)** — select 2+ games → right-click → UniPlaySong → "Delete Music (All)". Auto-stops playback if a currently-playing game is in the selection.

### Improved
- **Safer Playnite restart handling** — settings requiring restart now use Playnite's built-in mechanism.

### Fixed
- **Window-state pause settings at startup** ([#51](https://github.com/aHuddini/UniPlaySong/issues/51), [#27](https://github.com/aHuddini/UniPlaySong/issues/27)) — music no longer plays briefly when Playnite launches minimized / in tray; correctly auto-plays when restored.

## [1.2.2] - 2026-01-17

### Performance
- **Search Cache** - 90% smaller cache files with automatic migration from old format

## [1.2.1] - 2026-01-17

### Added
- **Now Playing Display (Desktop)** — current song title/artist/duration in the top panel with scrolling text for long titles. Click to open the music folder.
- **Show Now Playing / Show Media Controls toggles** in Settings → General (both off by default; requires Playnite restart).

## [1.2.0] - 2026-01-15

### Added
- **Desktop Top Panel Media Controls** ([#5](https://github.com/aHuddini/UniPlaySong/issues/5)) — Play/Pause + Skip buttons in Playnite's top panel. Skip greys out at 30% opacity when only one song is available.

## [1.1.9] - 2026-01-13

### Added
- **Theme Integration (UPS_MusicControl)** ([#43](https://github.com/aHuddini/UniPlaySong/issues/43)) — `PluginControl` for theme developers to pause/resume music via XAML Tag bindings. New `PauseSource.ThemeOverlay` and `PauseSource.Video` for independent pause tracking. See [Theme Integration Guide](docs/dev_docs/Theme%20Support/THEME_INTEGRATION_GUIDE.md). Designed for ANIKI REMAKE compatibility.

### Credits
- Thanks to **Mike Aniki** for guidance and ANIKI REMAKE testing.

## [1.1.8] - 2026-01-11

### Added
- **Toast Notifications** for controller-mode operations — custom Windows API blur, color-coded accent bars (green/red/blue), smooth fade animations.

### Changed
- **Controller-Mode dialogs** replaced with toast notifications.

### Fixed
- **Settings persistence** — critical bug where settings changes weren't saved.
- **Controller-mode dialog handling** in Fullscreen.
- **NAudio default music crash** with live effects enabled.

## [1.1.7] - 2026-01-10

### Fixed
- **UI Performance** - Fixed progress dialog freezing with large game counts

## [1.1.6] - 2026-01-10

### Added
- **Search Hints Database** management section in Settings; hints stored in `AutoSearchDatabase` folder in extension data.

### Changed
- Renamed "User Hint" → "UPS Hint" throughout the UI.
- Added "GOG Cut" to game-name suffix stripping.

## [1.1.5] - 2026-01-09

### Added
- **Search Hints Backend** — dual-source (bundled curated + user-editable) game-name resolution. Provides direct album/playlist links for problematic games. Supports fuzzy / base-name / exact lookups.
- **Delete Long Songs** cleanup tool — finds and removes songs longer than 10 minutes (catches accidentally added full albums or podcasts).
- **Import from PlayniteSound & Delete** — clean migration that imports music then removes PlayniteSound originals.

## [1.1.4] - 2026-01-07

### Added
- **Live Effects: Audacity-Compatible Reverb** — libSoX/Freeverb algorithm. Ships 18 Audacity presets (Acoustic, Ambience, Vocal I/II, Bathroom, Cathedral, Big Cave, etc.) + 7 UniPlaySong environment presets (Living Room, Home Theater, Jazz Club, Night Club, Concert Hall, etc.). New parameters: Reverberance, Tone Low/High, Stereo Width. Wet Gain range extended to +10 dB.
- **Live Effects: Effect Chain Ordering** — 6 preset orderings.
- **Live Effects: Advanced Reverb Tuning** — expert-mode algorithm controls.
- **Amplify Audio** — waveform-based gain adjustment editor.
- Repair Music Folder option in Fullscreen mode context menu
- Music status tags: Games are now tagged with "[UPS] Has Music" or "[UPS] No Music" for easy filtering in Playnite ([#18](https://github.com/aHuddini/UniPlaySong/issues/18))

### Changed
- Live Effects reverb algorithm now uses Reverberance (not Room Size) for feedback calculation, matching Audacity behavior

### Fixed
- Room size slider changes now apply in real-time during playback
- Stop() no longer incorrectly triggers MediaEnded event in NAudio player
- Music now properly restarts when toggling Live Effects on/off

## [1.1.3] - 2026-01-02

### Added
- Pause music when in system tray ([#27](https://github.com/aHuddini/UniPlaySong/issues/27))
- Parallel bulk normalization: Audio normalization now processes up to 3 files in parallel ([#25](https://github.com/aHuddini/UniPlaySong/issues/25))
- Parallel bulk silence trimming
- Dialog windows now appear in Windows taskbar (Desktop mode) ([#28](https://github.com/aHuddini/UniPlaySong/issues/28))

### Changed
- Simplified bulk normalization progress dialog ([#26](https://github.com/aHuddini/UniPlaySong/issues/26))
- FFmpeg path setting consolidated to Audio Editing tab only ([#30](https://github.com/aHuddini/UniPlaySong/issues/30))

### Fixed
- Dialog windows getting "lost" when switching to other programs in Desktop mode ([#28](https://github.com/aHuddini/UniPlaySong/issues/28))

## [1.1.2] - 2026-01-01

### Added
- Precise Trim (Waveform Editor): Visual waveform-based audio trimming with draggable start/end markers
- Factory Reset & Cleanup Tools: New settings tab (Settings → Cleanup)
- Audio Repair Tool: Fix problematic audio files by re-encoding to 48kHz stereo format

### Changed
- "Pause when minimized" is now enabled by default for new installations ([#20](https://github.com/aHuddini/UniPlaySong/issues/20))
- Desktop context menu reorganized with "Audio Processing" and "Audio Editing" submenus

### Fixed
- Music not playing after adding files to game (required restart before)

## [1.1.1] - 2025-12-15

### Added
- Individual Song Processing: Normalize or silence-trim individual songs from context menu ([#16](https://github.com/aHuddini/UniPlaySong/issues/16))
- Open Preserved Folder button in Normalization settings ([#16](https://github.com/aHuddini/UniPlaySong/issues/16))

### Changed
- Removed redundant per-game buttons from Normalization tab (use context menu instead)
- Renamed trim options to "Silence Trim" for clarity

### Fixed
- PreservedOriginals path now opens correct backup location

## [1.1.0] - 2025-12-01

### Added
- Pause music on focus loss option ([#4](https://github.com/aHuddini/UniPlaySong/issues/4))
- Pause music on minimize option ([#4](https://github.com/aHuddini/UniPlaySong/issues/4))

### Fixed
- Music Play State settings (Never/Desktop/Fullscreen/Always) now work reliably ([#4](https://github.com/aHuddini/UniPlaySong/issues/4))
- "Set Primary Song (PC Mode)" file picker now opens in game's music directory

### Changed
- Debug logging now respects the toggle setting
- Initialization errors surface properly instead of silently failing

## [1.0.9] - 2025-11-15

### Added
- PlayniteSound Migration: Bidirectional import/export between PlayniteSound and UniPlaySong
- New Migration tab in settings

### Changed
- Reorganized context menu with logical groupings

## [1.0.8] - 2025-11-01

### Added
- Debug Logging toggle to reduce log verbosity ([#3](https://github.com/aHuddini/UniPlaySong/issues/3))
- Customizable Trim Suffix
- Long Audio File Warning (>10 minutes)
- Automatic Filename Sanitization

### Fixed
- Topmost windows blocking other apps in Desktop mode ([#8](https://github.com/aHuddini/UniPlaySong/issues/8))
- Preview threading InvalidOperationException
- FFmpeg process deadlock during normalization/trimming
- Normalization in non-English locales (decimal separator issues)
- MP4 files being renamed to MP3

### Changed
- All trim features labeled as "Silence Trimming"
- Improved progress tracking with succeeded/skipped/failed distinction

## [1.0.7] - 2025-10-15

### Added
- Silence Trimming: Remove leading silence from audio files using FFmpeg with configurable threshold and duration

## [1.0.6] - 2025-10-01

### Added
- Audio Normalization using EBU R128 standard with customizable settings
- Fullscreen Controller Support for music management
- Native Music Integration with Playnite's built-in background music

### Changed
- Enhanced native music suppression reliability
- Better theme compatibility for fullscreen modes

## [1.0.5] - 2025-09-15

### Added
- Native Music Control option to use or suppress Playnite's native music

## [1.0.4] - 2025-09-01

### Added
- Primary Song System to set which song plays first
- Universal Fullscreen Support for any Playnite theme
- Improved file dialogs and error handling

### Fixed
- Music not stopping when switching to games without music
- Music not playing when switching back to games with music
- File locking issues when selecting music files
