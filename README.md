# Tokyo Music

<img width="1878" height="901" alt="image" src="https://github.com/user-attachments/assets/5e6097e9-4cf1-4f17-85b0-4590f93c3fda" />

A music-only web client for Jellyfin. No video, no TV, no "Continue Watching" —
just albums, artists, songs, playlists and a player, in the Tokyo Night
(night variant) palette.

Plain ES modules and CSS. No build step, no framework, no dependencies.

---

## Quick start

```bash
./serve.py                      # http://localhost:8097
./serve.py --port 9000          # different port
```

Open it, enter your Jellyfin address, and sign in with a password or Quick
Connect. The session is stored in `localStorage` and survives reloads.

Opening `index.html` directly off disk will **not** work — ES modules require
`http://`. Always serve it.

---

## Deploying to the Jellyfin box

The app is static and talks to Jellyfin from the browser, so it does not have to
live on the Jellyfin server — but putting it there means anything that can reach
Jellyfin can reach the app.

It is deliberately **not** installed into `/usr/share/jellyfin/web`. That
directory is root-owned and is replaced wholesale on every Jellyfin package
upgrade, which would silently delete the app. Instead it runs as its own tiny
service on port 8097.

**1. Configure** — tell the deploy script where the server is mounted locally
and which user to install as. This file is gitignored, so your hostnames stay
local:

```bash
cp deploy/config.env.example deploy/config.env
$EDITOR deploy/config.env
```

Every setting can be passed as an environment variable instead, e.g.
`MOUNT=/mnt/media REMOTE_USER=bob ./deploy/deploy.sh`.

**2. Copy the files** (from your workstation, over the mount):

```bash
./deploy/deploy.sh
```

**3. Install the service** (once, on the server, needs sudo):

```bash
ssh <user>@<jellyfin-host> 'sudo bash ~/tokyo-music/deploy/server-setup.sh'
```

Then browse to `http://<jellyfin-host>:8097`.

Updating later is just `./deploy/deploy.sh` followed by
`sudo systemctl restart tokyo-music` — or nothing at all, since files are read
per request and the server sends `Cache-Control: no-cache`.

```bash
systemctl status tokyo-music
journalctl -u tokyo-music -f
```

### Why a separate port works

Jellyfin ships `Access-Control-Allow-Origin: *`, so the browser is happy to call
`:8096` from a page served on `:8097`. Verified against 10.11.11.

### Serving over HTTPS

If you put this behind a TLS reverse proxy, Jellyfin must also be reachable over
HTTPS — a secure page cannot call a plain-HTTP API. Point both through the same
proxy.

### Default server address

The sign-in screen guesses the Jellyfin address from where the page is served.
To override that for a deployment, copy `config.example.js` to `config.js`
(gitignored) and set `defaultServer`; `{hostname}` expands to the page's
hostname. It is a plain script, so it can branch on `location`, as the example
does for a public copy on `:444`. `deploy.sh` copies it and never deletes a
`config.js` that only exists on the server.

---

## Layout

| Path | Purpose |
|---|---|
| `index.html` | Shell; loads optional `config.js`, then `js/app.js` as a module |
| `manifest.webmanifest`, `sw.js` | Install metadata and the app-shell service worker |
| `css/tokyonight.css` | Palette and design tokens |
| `css/app.css` | Layout and components |
| `js/api.js` | Jellyfin client, scoped to audio |
| `js/player.js` | Audio engine: queue, shuffle, repeat, preloading, saved queue, reporting |
| `js/lyrics.js` | Lyric parsing and the fullscreen lyrics panel |
| `js/shell.js` | Sidebar, topbar, player bar, queue panel |
| `js/ui.js` | Cards, track lists, menus, modals, toasts |
| `js/views/` | One module per screen |
| `js/router.js` | Hash routing with per-navigation `AbortController` |
| `serve.py` | Static server |
| `deploy/` | systemd unit template and install scripts |
| `tools/` | import and tag maintenance scripts |
| `bin/tokyo-music` | runs `tools/tokyo-music.py` with the project venv; symlink it into `PATH` |
| `tests/` | `make test` runs everything; browser tests skip without Chromium |

Everything is audio-scoped at the API layer: queries are restricted to
`MusicAlbum` / `MusicArtist` / `Audio` and to your music libraries, and
playlists are filtered to `MediaType: Audio`. Video cannot appear.

## Getting new music in (`tokyo-music`)

`tokyo-music` runs the whole path from an artist list to the library, with the
library clean-up tools applied on the way in. Link it once:

```bash
ln -s "$PWD/bin/tokyo-music" ~/.local/bin/tokyo-music
```

```bash
# Everything lives in ~/lucida: artists.txt, album-lists/, downloads/, archive/
# 1. Add Amazon artist URLs to ~/lucida/artists.txt (album URLs go straight
#    into any .txt file in ~/lucida/album-lists/ instead)
tokyo-music discover          # one list per artist in album-lists/, titles as comments
#    Review the lists: releases flagged "ALTERNATE EDITION" are the same album
#    in another edition; delete the lines you don't want.
tokyo-music download          # lucida fetches every list into downloads/
tokyo-music download --retry  # only what the last run failed
tokyo-music import            # dry run: repairs, genres, discs, destinations
tokyo-music import --apply    # write tags, copy into the library, clean up downloads/
```

- **discover** names each list after the artist's Amazon ID, so re-running it
  only discovers new artists (`--refresh` redoes existing ones;
  `--all-releases` adds EPs and singles).
- **download** needs lucida.to's Cloudflare `cf_clearance` cookie and the
  User-Agent it was issued to. The cookie is read from your Firefox profile, so
  when it has expired, visit https://lucida.to in Firefox and run the command
  again; the User-Agent is derived from the installed Firefox (`firefox`,
  `firefox-bin` or `firefox-esr`) unless `user_agent` is set in the config. Lists are archived after a clean run.
- **import** repairs Ogg files with a broken last page, sets genres and box-set
  disc numbers from Deezer (gaps filled from the artist's albums in Jellyfin,
  then MusicBrainz), warns about folders holding two editions, and then runs
  `import-music.py` with the settled artist spellings
  (`tools/artist-canonical.json` merged with `~/.config/tokyo-music/canonical.json`).
  Covers and lyrics are copied with the audio, albums already in the library
  are skipped and left in `downloads/`, Jellyfin rescans, and emptied folders and
  lucida reports are cleared from `downloads/`. Tag writes are logged under
  `~/.config/tokyo-music/import-undo/` for `fix-from-deezer.py --undo`.

Paths and the Jellyfin URL can be changed in `~/.config/tokyo-music/config.json`;
the keys are listed at the top of `tools/tokyo-music.py`.

## Importing new music (`tools/import-music.py`)

`tools/import-music.py` provides a repeatable inbox-to-library workflow. It
reads embedded tags, normalises conservative multi-artist conventions, rejects
missing or conflicting metadata, and plans an `Artist/Album/original-file`
destination. A multi-artist compilation with no album artist is filed under
`Various Artists` without changing its deliberately empty `ALBUMARTIST` tag.
Leading ASCII dots are removed from destination folder/file names so Jellyfin
can index them: the album tag `...And Justice for All` is preserved, while its
folder is named `And Justice for All`.

It is always a dry run first:

```bash
tools/import-music.py ~/Music/inbox
```

Review every destination, then copy and verify the files and ask Jellyfin to
scan. Put the token in the environment rather than the command line so it does
not appear in shell history:

```bash
export JELLYFIN_TOKEN='<api-key>'
tools/import-music.py ~/Music/inbox --apply \
  --jellyfin-url http://jellyfin.bush.home.arpa:8096
```

The library defaults to `/mnt/servers/jellyfin/srv/music/library`; override it
with `--library`. Add `--move` only when you want successfully verified source
files removed. Existing destinations, filename collisions, unreadable files,
and missing `ARTIST`, `ALBUM`, or `TITLE` tags abort the whole import before it
writes anything; with `--skip-existing`, albums already in the library are
skipped instead. Covers (`cover.jpg`, `folder.jpg`) and per-track lyrics
(`.lrc`) are copied along with the audio. Use `--canonical canonical.json` for established spelling
corrections and `--fix-encoding` for the same conservative encoding repair as
the maintenance tool.

The plan also warns, without blocking the import, about albums that will play
out of order in Jellyfin: track numbers that repeat with no disc numbers set
(see below), or two files with the same disc and track number.

## Fixing multi-disc albums (`tools/fix-disc-numbers.py`)

Some rippers restart track numbers on each disc of a box set but never write
`DISCNUMBER`. Jellyfin sorts by disc, then track, so every disc collapses onto
disc 1 and the album plays all the track 1s, then all the track 2s. The
filenames normally still carry the real order (`01.` … `13.` … `088.`).

The tool takes each album folder in filename order and starts a new disc
wherever the track number drops back. It only writes when that order can be
proven: every filename numbered and strictly increasing, every disc starting at
track 1. Folders with some disc tags, clashing disc tags, two rips mixed
together, or unnumbered filenames are listed for a human and left alone.
Single-disc albums are never touched.

```bash
tools/fix-disc-numbers.py /mnt/servers/jellyfin/srv/music/library          # dry run
tools/fix-disc-numbers.py <library> --apply --limit 5                      # a few first
tools/fix-disc-numbers.py <library> --apply --jellyfin-url https://<host>  # then the rest
tools/fix-disc-numbers.py --undo disc-number-undo.json                     # reverse
```

It only adds disc tags to files that have none, so instead of full copies it
records every write in `disc-number-undo.json` (saved after each album) and
`--undo` removes exactly what it added. Each file is re-read after writing and
the run stops if the audio properties (length, sample rate, FLAC stream MD5)
changed. `--backup-dir` keeps full copies too, which is slow over a network
mount. With `--jellyfin-url` the changed albums are refreshed with
`replaceAllMetadata` and the library is rescanned; the token is read from
`--token`, `$JELLYFIN_TOKEN` or `~/.config/tokyo-music/jellyfin-token`.

## Genres and box sets from Deezer (`tools/fix-from-deezer.py`)

Ripped files often have no genre, or the store's genre names in another
language, and some box sets cannot be put in order from their filenames (the
folders `fix-disc-numbers.py` reports as ambiguous). This tool matches each
album folder to one album in Deezer's public catalogue, by UPC or by ISRC, and
uses it only when that album holds most of the folder's ISRCs
(`--min-coverage`, default 0.8). No account or key is needed.

- **Genres**: every file in a matched folder gets the Deezer album's genres, so
  the whole library uses one set of names. Unmatched folders keep their genre,
  translated to the same names; values that are not genres (`Germany`,
  `Divers`) are dropped. Edit `GENRE_MAP` in the script to change the mapping.
- **Discs**: only for folders with no disc tags whose track numbers repeat, and
  only when every file is on the matched Deezer album; disc and track come from
  Deezer's layout. Repeats on a single-disc album are duplicate copies and are
  left alone.
- **Albums with no genre at all** (`--fill-missing`): take the genres the
  artist's other albums have (the most common set; Various Artists excluded),
  so run it on the whole library. Artists with no such album are looked up on
  MusicBrainz, the album's release group first, then the artist, and its tags
  are mapped onto Deezer's names through `MB_RULES`. `--no-musicbrainz` keeps
  it to the library.
- **Ogg files with a broken tail** (a partial last page, as some downloads
  have) cannot be tagged; they are listed and skipped.

```bash
tools/fix-from-deezer.py /mnt/servers/jellyfin/srv/music/library --report plan.json  # dry run
tools/fix-from-deezer.py <library> --apply --jellyfin-url https://<host>
tools/fix-from-deezer.py "<library>/Artist/Album" --apply --no-genres                # discs only
tools/fix-from-deezer.py <library> --fill-missing --report plan.json                 # + artist/MusicBrainz
tools/fix-from-deezer.py --undo deezer-undo.json
```

Deezer answers are cached in `deezer-cache.json` (MusicBrainz in
`musicbrainz-cache.json`), so the `--apply` run after a
dry run does not ask again. Writes are recorded in `deezer-undo.json` and
verified exactly as `fix-disc-numbers.py` does.

## Filling missing artwork

`tools/fill-missing-artwork.py` searches Jellyfin's configured remote image
providers for Primary images only where artwork is currently missing. It
handles artists, albums, or both, and uses the dedicated remote-image download
API so existing curated artwork is never refreshed or replaced.

The command reads `JELLYFIN_TOKEN` first, then falls back to the restricted
token file at `~/.config/tokyo-music/jellyfin-token`:

```bash
tools/fill-missing-artwork.py artists              # dry run
tools/fill-missing-artwork.py artists --probe --limit 10
tools/fill-missing-artwork.py artists --apply
tools/fill-missing-artwork.py albums --apply
tools/fill-missing-artwork.py both --apply --limit 25
```

Artist searches first use Jellyfin's configured image provider. If it returns
no result, the tool conservatively follows an exact MusicBrainz artist match to
its explicit Wikidata record and uses the record's Wikimedia Commons image.
Ambiguous names are skipped rather than guessed. The source URL, MusicBrainz
ID, and Wikidata ID are retained in the JSON report. Disable this fallback with
`--fallback none`, or target specific artists with repeatable exact names:

```bash
tools/fill-missing-artwork.py artists --probe --name Skillet
tools/fill-missing-artwork.py artists --apply --name Skillet --name "DC Talk"
```

MusicBrainz requests are kept at least 1.1 seconds apart and transient service
errors are retried. Set `--user-agent` if you deploy your own copy and want its
contact URL reflected in requests.

Image uploads use Jellyfin's Base64 request-body format. Connection failures
are reported per artist after bounded retries, allowing the sweep to continue.

The URL defaults to `http://jellyfin.bush.home.arpa:8096`. Searches use
whichever artist and album image providers are enabled there. The tool reports
which items received art, which had no provider match, and writes details to
`artwork-report.json`. Start with a small `--limit` before processing the entire
library.

Add `--move` to an `artists` or `albums` apply run to quarantine items for which
the provider returns no image:

```bash
tools/fill-missing-artwork.py albums --probe --move --limit 10
tools/fill-missing-artwork.py albums --apply --move --limit 10
```

Jellyfin paths below `/srv/music/library` are mapped onto the local SSHFS mount
at `/mnt/servers/jellyfin/srv/music/library` and moved, with their relative
folder structure intact, under `/mnt/servers/jellyfin/srv/music/review`.
Existing destinations, stale paths, and paths outside the configured library
abort the move phase. `--move` cannot be combined with `both`, because artist
and album directory paths can overlap.

Known orphaned database items below the obsolete `/jellyfin/Music` prefix are
excluded before provider searches. Override `--stale-prefix` only if the server
was migrated from a different path.

To inventory every regular file that is not named with a case-insensitive
`.flac` suffix—including cover images and text files—run:

```bash
tools/list-non-flac.py
tools/list-non-flac.py /another/music/path
```

Paths go to standard output and an extension summary goes to standard error,
so the results can be redirected without mixing in the summary.

For a LibreOffice-compatible track spreadsheet, use `--csv`. Spreadsheet mode
automatically excludes cover images, text files, and other sidecars, and adds
embedded artist, album artist, album, title, track, date, format, and size
columns when Mutagen can read them:

```bash
.venv/bin/python tools/list-non-flac.py --csv non-flac-tracks.csv
libreoffice non-flac-tracks.csv
```

Before database cleanup, `tools/backup-jellyfin.sh` can be streamed to the
server and run with sudo. It briefly stops Jellyfin, archives
`/var/lib/jellyfin` and `/etc/jellyfin`, verifies the archive, and restarts the
service through an exit trap:

```bash
ssh -t jellyfin.bush.home.arpa 'sudo bash -s' < tools/backup-jellyfin.sh
```

---

## Features

**Browse** — Home, Albums, Artists, Songs, Genres, Favorites, Playlists, plus
album/artist/genre/playlist detail pages. Sorting is per-view and remembered.
Large lists page in on scroll.

Search matches song/album titles and includes the songs and albums of matching
artists, with up to 24 results per section. Open the artist page for its catalog.

**Play** — Persistent player bar, queue panel with drag-to-reorder, shuffle,
three repeat modes, seek, volume, and OS media-key support via the Media Session
API. Playback is reported to Jellyfin, so play counts, resume and "recently
played" stay in sync with your other clients.

Consecutive tracks play back to back: the next track starts buffering in a
second audio element 30 seconds before the current one ends and takes over the
moment it finishes. This removes the network wait between tracks; it is not
sample-accurate gapless, so a few milliseconds of silence can remain. Tracks
that need a transcode are not preloaded, because a second transcode for the
same device can make Jellyfin end the one that is playing.

The queue, current track, position, shuffle order and "From …" context are
saved in `localStorage` and restored, paused, on the next load. They belong to
the signed-in user and server, are kept when a session expires, and are cleared
by signing out.

**Lyrics** — Press `Y`, or the microphone button in the fullscreen player, to
show lyrics beside the artwork. Synced (LRC) lyrics highlight and follow the
current line, and clicking a line seeks to it; scrolling by hand pauses the
follow for a few seconds. Plain lyrics are shown as text. Lyrics come from
Jellyfin, so they must exist as embedded tags, `.lrc`/`.txt` sidecar files, or
from a lyrics plugin.

**Install** — The app ships a web manifest and a service worker, so Chromium
browsers offer to install it as a standalone window (account menu → **Install
app**, or the address-bar icon). This needs HTTPS or `localhost`: on a plain
`http://host:8097` address the browser will not offer it. The worker is
network-first and only handles the app's own files, never Jellyfin requests, so
redeploys still appear on the next load, and the app can open while offline.

**Playlists** — Create, rename, delete, add, remove, and drag to reorder.
Ctrl-click and shift-click select multiple tracks for bulk actions.

Open a playlist and click **Edit playlist** to rename it or change its visibility.
The same editor is available from a playlist card's right-click menu and the
playlist's More menu. **Public** means visible to all signed-in server users;
**Private** retains access for the owner and people explicitly invited through
Jellyfin. This switch does not remove invitations or bypass library permissions.
Only owners and invited editors can save; other viewers get read-only settings.
Nothing changes until Save is clicked, and existing playlists are not changed
automatically by deploying the frontend.

The editor uses Jellyfin 10.11.11's [playlist-specific update endpoint](https://github.com/jellyfin/jellyfin/blob/v10.11.11/Jellyfin.Api/Controllers/PlaylistsController.cs)
with only changed `Name`/`IsPublic` fields. It omits `Ids` and `Users` so edits
preserve song order, duplicates, entry IDs, and explicit invitations. The
[update DTO](https://github.com/jellyfin/jellyfin/blob/v10.11.11/Jellyfin.Api/Models/PlaylistDtos/UpdatePlaylistDto.cs)
keeps omitted fields unchanged. Tests: `node tests/test_playlist_settings.mjs`;
with the local server on port 8099,
`CHROME_BIN=/path/to/chromium node tests/test_playlist_browser.cjs` tests the real
editor against a mock server without touching users' playlists.

**Quality** — Streams original quality by default (FLAC direct-plays in Chrome
and Firefox). The `ORIG` chip in the player bar caps the bitrate and lets the
server transcode instead.

### Keyboard

| Key | Action |
|---|---|
| `Space` / `K` | Play or pause |
| `←` / `→` | Seek 5s (`Shift` 30s) |
| `J` / `L` | Seek 10s |
| `N` / `P` | Next / previous |
| `↑` / `↓` | Volume |
| `M` | Mute |
| `S` / `R` | Shuffle / repeat |
| `Q` | Queue panel |
| `F` | Fullscreen player |
| `Y` | Lyrics (fullscreen player) |
| `/` | Search |
| `?` | Shortcut list |

The enlarged volume fader is centered on **0 dB (original audio level)**. Click
the `0 dB` label to reset to center. Left attenuates smoothly to silence, with
gentle adjustments near center; right requests up to **+6 dB** boost. The readout
shows decibels rather than percent. Wheel/arrow adjustments use 1% of fader
travel; hold `Shift` for 0.25%. Dragging continues outside the control, and
canceled gestures keep their last position. Scrolling up while muted unmutes.

Click the dB readout to enter an exact value (for example, `-36`, `0`, or `+3`).
Enter or leaving the field applies a valid entry; Escape cancels. Numeric entry
accepts **−96 through +6 dB**. Invalid values, including `34`, do not change the
level; Enter displays a range warning. The mute button still gives silence.
Below 981 px wide, a volume button opens the full control above the player;
Escape or clicking outside closes it. Neighboring controls have 42 px buttons,
and seek/volume sliders share 8 px tracks and 36 px interaction areas.

Audio gain changes are smoothed over 25 ms. At/below 0 dB, a clean audio path
bypasses compression (with a 6 ms alignment delay). Boost uses native Web Audio
peak compression and up to 1.3 dB safety trim; the readout is requested gain
before protection, not a guaranteed increase in loudness. Already-loud tracks
may be limited instead of getting louder. This is not a true-peak limiter and
cannot repair already-distorted recordings or overdriven speakers/OS output.
Choose your comfortable OS/speaker level with the fader at 0 dB.

Saved settings from the previous cubic curve migrate by output gain, avoiding
a sudden increase on refresh (old maximum becomes the new center). Browsers
without Web Audio fall back to attenuation/unity without boost. Processing uses
native audio nodes and works on the existing HTTP LAN origin, with Jellyfin's
CORS-enabled audio streams. See the [Web Audio specification](https://www.w3.org/TR/webaudio-1.0/)
for gain, media-element routing, and compressor behavior.

Volume regression checks: `node tests/test_player_volume.mjs` and
`node tests/test_volume_entry.mjs`. Run `python3 serve.py --bind 127.0.0.1 --port 8099`
then `CHROME_BIN=/path/to/chromium node tests/test_volume_browser.cjs` for browser
checks of audio, dragging, numeric entry, and the compact popover. The
`tests/volume-browser.html` fixture exercises the real browser audio graph and
player bar; its `renderAudio()` and `checkPlayback()` helpers support offline
signal and media-playback checks without accessing the music library.

---

## Keeping tags clean (`tools/fix-artist-tags.py`)

Most "Jellyfin split my artist" problems are a tagging convention, not a
Jellyfin bug. Rippers commonly write several artists into one string:

```
ARTIST=Breaking Benjamin; Valora
```

Jellyfin does not split on `;`, `/` or `feat.`, so that whole string becomes
its own artist. Every new combination adds another phantom entry, and a
polluted `ALBUMARTIST` splits the album off from the rest of the discography.
**Every fresh import brings the problem back**, so this needs to be part of
the import routine rather than a one-off cleanup.

```bash
pip install mutagen                     # once, a venv is fine

tools/fix-artist-tags.py /srv/music/library                    # dry run
tools/fix-artist-tags.py /srv/music/library --apply     --canonical canonical.json --fix-encoding     --jellyfin-url http://<host>:8096 --token <api-key>
```

It is a dry run unless `--apply` is given, backs up every file it touches,
writes an `undo.json`, and is idempotent.

| Flag | Purpose |
|---|---|
| `--apply` | actually write; otherwise it only reports |
| `--canonical FILE` | JSON map of `{"wrong name": "right name"}` for spellings you have settled on |
| `--split-map FILE` | exact JSON map of ambiguous compound names to artist arrays |
| `--fix-encoding` | repair UTF-8 text that was decoded as CP1251 (`JГіnsi` → `Jónsi`) |
| `--jellyfin-url` / `--token` | refresh the affected albums and rescan afterwards |
| `--media-root` / `--server-root` | path translation when the library is mounted elsewhere |
| `--refresh-only` | skip tag work; just make Jellyfin re-read a path |
| `--feat-in-title` | for WMA, keep the primary artist and credit guests in the title |
| `--report-duplicates` | list duplicate-looking artist records in Jellyfin; changes nothing |

Deliberate limits, each learned the hard way:

- **`&` and `,` are never split.** `Mumford & Sons` is one artist and no
  heuristic can distinguish that from a collaboration. Handle those by hand.
- **WMA is never split.** Multi-value ASF tags come back as a single value and
  Jellyfin drops every artist but the first, which is worse than leaving it.
  Move the featured artist into the track title instead.
- **An empty `ALBUMARTIST` is left empty.** It usually means a compilation;
  filling it in from one track's artist splits the album in two.
- **Jellyfin needs telling.** A plain library scan will not overwrite metadata
  it already holds. The affected albums need a refresh with
  `replaceAllMetadata=true`, *then* a scan — and the refreshes are async, so
  scanning too early silently does nothing. The tool sequences this for you.
- **Loose files** sitting directly in an artist folder belong to an album record
  with no directory, so the tool refreshes changed tracks individually as well.

### Finding duplicates the tag pass cannot fix

```bash
tools/fix-artist-tags.py . --report-duplicates \
    --jellyfin-url http://<host>:8096 --token <key>
```

Some duplicates are not tag problems at all. Jellyfin keeps artist records
around that no longer match anything, and it matches artist names
case-insensitively, so a leftover never looks orphaned and no scan prunes it.
The report lists three kinds: byte-identical names, the same artist under
different spellings, and names that are several artists joined together.

Identical names are the easy ones to miss — grouping by a normalised key and
reporting only when the spellings differ hides them completely, because the set
of spellings has size one.

Each record is labelled `library` or `metadata-stub` by its `Path`. A stub under
`/var/lib/jellyfin/metadata/artists/` is a leftover and `DELETE /Items/{id}` is
safe, even though `CanDelete` reports false. **A record pointing into the media
library is real music — deleting that can take the files with it.** Check the
path before deleting anything, and confirm a library-backed record with the same
name will survive.

### Preventing it at source

Better still, tag correctly on import. [MusicBrainz Picard](https://picard.musicbrainz.org/)
writes proper multi-value artist tags, and [beets](https://beets.io/) has an
`ftintitle` plugin that moves featured artists out of the artist field and into
the title. Either avoids the problem entirely.

---

## Notes on real Jellyfin libraries

Behaviour found while testing against a live 10.11.11 server. These are the
reasons parts of the code look the way they do:

- **Jellyfin never marks albums as played.** `Filters=IsPlayed` on `MusicAlbum`
  always returns zero, even when the tracks have play counts in the hundreds.
  The "Jump back in" and "On repeat" rows are therefore built from track-level
  play data and rolled up into albums client-side.
- **Artists must come from `/Artists/AlbumArtists`.** Querying
  `IncludeItemTypes=MusicArtist` returned only 2 items on the test library,
  because artist metadata lives on the tracks rather than in dedicated artist
  folders. The aggregate endpoint returned all 270.
- **`TotalRecordCount` is not trustworthy.** Playlist queries over-report it
  (says 3, returns 1); favorite-artist queries under-report it (says 0, returns
  1). Every count shown in the UI for those views comes from the returned array
  length instead.
- **Favorite artists only surface through `/Artists/AlbumArtists`.**
  `/Items?IncludeItemTypes=MusicArtist&Filters=IsFavorite` returned nothing, for
  the same reason plain artist browsing does. The Favorites view queries both and
  merges by id, so it works either way.
- **Some albums have blank names.** Real libraries contain albums whose `Name`
  is empty or pure whitespace; they render as "Unknown album" rather than as an
  invisible title.
- An image tag is only valid for the item it belongs to — pairing a track id
  with its album's image tag returns 404. Tracks without embedded art fall back
  to the album id *and* the album's tag together.
- **Metadata providers fight your tags, and win at album level.** A default
  music library fetches `MusicAlbum` and `MusicArtist` metadata from MusicBrainz
  and TheAudioDB while `Audio` stays tags-only. The provider's spelling lands on
  the album record and Jellyfin then creates a *second* artist for it — so
  tracks tagged `blink-182` sat under an album credited to `blink‐182` with a
  U+2010 typographic hyphen, and `Angels and Airwaves` gained an
  `Angels & Airwaves` twin. Clearing the metadata fetchers for those two types
  (leaving the image fetchers alone, so artwork still downloads) makes tags
  authoritative and stops it recurring.
- **Artists often have a Backdrop or Logo but no Primary image.** A card that
  asks only for `Primary` then renders an empty placeholder even though Jellyfin
  holds artwork. Two things help: an image-only refresh
  (`metadataRefreshMode=None&imageRefreshMode=FullRefresh`) fetches missing art
  *without* touching names, so it is safe even with the metadata fetchers off;
  and `bestImageUrl` falls back through image types. Logo is skipped
  deliberately — it is usually a wide transparent image that crops badly into a
  circular card.
- **Tags mangled by a bad decode can be repaired losslessly.** Text written as
  UTF-8 but read as CP1251 shows up as Cyrillic soup (`JГіnsi` for `Jónsi`).
  `s.encode("cp1251").decode("utf-8")` reverses it. Guard the repair by
  requiring the result to contain no Cyrillic, so genuinely Cyrillic names are
  left alone. Such names also block artwork lookup, since no provider can match
  them.
- **Duplicate artist records cannot be pruned through the API.** Jellyfin's
  artist lookup is case-insensitive, so a leftover record differing only by case
  resolves to the same albums and never looks orphaned. Refreshes and scans
  won't remove it and `DELETE /Items` refuses. The client therefore collapses
  them for display — see `dedupeArtists` in `js/api.js`. It is lossless: grouped
  records return identical content. The survivor is chosen by `Path`, since the
  leftovers live under `/var/lib/jellyfin/metadata/artists/` while the record
  reflecting the library points at a media path — which conveniently picks the
  spelling your tags actually use.

---

## Troubleshooting

**"Could not reach …"** — Check the address includes the port (`http://<jellyfin-host>:8096`)
and that you are on the same network.

**Track won't play, format unsupported** — Chromium builds without proprietary
codecs may refuse some files. Set the quality chip to 320 kbps to force the
server to transcode (HLS/AAC where the browser plays HLS natively, MP3
otherwise). Seeking within a progressive MP3 transcode may be limited.

**Signed out unexpectedly** — The token was revoked server-side (Dashboard →
Devices). Sign in again. Note that changing your Jellyfin password revokes the
tokens of *every* client, not just this one.

---

## License

Copyright (C) 2026 Aaron Bush

This program is free software: you can redistribute it and/or modify it under
the terms of the GNU General Public License as published by the Free Software
Foundation, either version 3 of the License, or (at your option) any later
version.

This program is distributed in the hope that it will be useful, but WITHOUT ANY
WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A
PARTICULAR PURPOSE. See the [GNU General Public License](LICENSE) for more
details.

Tokyo Music is an independent client and is not affiliated with or endorsed by
the Jellyfin project. The Tokyo Night palette originates from
[folke/tokyonight.nvim](https://github.com/folke/tokyonight.nvim).
