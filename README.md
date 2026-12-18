# DiscoBee

A MusicBee plugin that shows what you're playing on your Discord profile, with album covers that actually load.

| Playing | Paused |
|---|---|
| ![Discord activity card reading "Listening to DiscoBee", with the album cover, song, artist, album and a progress bar](Screenshots/playing.png) | ![The same activity card while paused, with a pause icon on the cover](Screenshots/paused.png) |
| The cover, song, artist and album, with a live progress bar. | When you pause, a pause icon appears on the cover and the progress bar goes away. |

In the member list and DMs, the artist (or the song, if you prefer) shows right under your name:

![Member list entry showing Raven listening to Blue Öyster Cult](Screenshots/member-list.png)

**[Download the latest release](https://github.com/ellipticbean/DiscoBee/releases/latest)**

DiscoBee is a fork of [DiscordBee](https://github.com/sll552/DiscordBee) by Stefan Lengauer (Apache 2.0). The settings window and placeholder system come from DiscordBee. The Discord connection and the album cover handling are rewritten.

## What's different from DiscordBee

- **Album covers without Imgur.** DiscoBee first looks the cover up by artist and album on iTunes, then Deezer, then MusicBrainz/Cover Art Archive. If none of them has it, it uploads MusicBee's own artwork (shrunk to 512px) to [Catbox](https://catbox.moe) or Litterbox (deleted after 72 hours). Discord loads the image straight from that link, so nothing has to be registered with Discord. Results are cached in `covers.json`, so each album is only looked up once.
- **"Listening to" with a progress bar**, like Spotify, instead of "Playing". You can switch back to "Playing" if you prefer it.
- **Member list text.** You choose what follows "Listening to" in the member list: the app name, the artist, or the song.
- **Time bar fixed.** DiscordBee sent the time in seconds where Discord expects milliseconds, which is most likely why its time bar broke after Discord's late-2024 update.
- **Seeking updates the time.** MusicBee sends no event when you seek, so DiscoBee checks the position every 2 seconds.
- **New Discord connection code** that replaces the outdated library. It reconnects on its own when Discord restarts, and Discord's error messages are written to a log file you can open.
- **One DLL with no extra files.** It doesn't need Newtonsoft, RestSharp or DiscordRPC.
- **Tools → DiscoBee menu** with Status, *Find this album's cover again*, Reconnect to Discord, Clear cover cache, and Open log file.

## Install

1. Download `DiscoBee.zip` from the [latest release](https://github.com/ellipticbean/DiscoBee/releases/latest). Right-click it → **Properties** → tick **Unblock** → OK. Do this *before* extracting, or Windows may block the DLL.
2. Close MusicBee.
3. If DiscordBee is installed, remove it from the MusicBee `Plugins` folder: delete `mb_DiscordBee.dll` and the `DiscordBee` folder.
4. Copy `mb_DiscoBee.dll` into the `Plugins` folder. It's usually `C:\Program Files (x86)\MusicBee\Plugins`, or the `Plugins` folder inside a portable MusicBee.
   *Microsoft Store version:* use **Edit → Preferences → Plugins → Add Plugin** and pick the zip instead.
5. Start MusicBee and play something.

DiscoBee now shows up under **Edit → Preferences → Plugins**, where **Configure...** opens its settings:

![MusicBee Preferences, Plugins page, with DiscoBee and its Configure button highlighted](Screenshots/plugins.png)

If nothing shows up in Discord, go to **User Settings → Activity Privacy** and make sure **Share your detected activities with others** is on. You need the Discord desktop app; the browser version can't show activities from other programs.

## Settings

![The DiscoBee settings window](Screenshots/settings.png)

Open the settings with **Edit → Preferences → Plugins → DiscoBee → Configure** or **Tools → DiscoBee → Settings...**.

The top half looks like the Discord activity card. Each field accepts placeholders like `[TrackTitle]`, `[Artist]` and `[Album]`. Click **Placeholders** to list every tag of the playing song, including virtual tags.

| Option | What it does |
|---|---|
| Activity type | "Listening to" (progress bar) or "Playing" |
| Member list shows | What follows "Listening to" in the member list: app name, line 2, or line 1 |
| Album covers | *Look up online, then upload* (default) · *Upload my artwork only* · *Look up online only* · *Off* |
| Upload covers to | Catbox (permanent) or Litterbox (72 hours) |
| Discord App ID | Empty = the default app, shown as "MusicBee". See below to show your own name |
| Logo image URL | An https image to show when there's no cover |

### Show "DiscoBee" (or any name) instead of "MusicBee"

The name above the activity is the name of the Discord *application*.

1. Go to <https://discord.com/developers/applications>, click **New Application**, and name it whatever you want displayed (e.g. `DiscoBee`).
2. Copy the **Application ID** and paste it into DiscoBee's settings.

You don't have to upload any art assets. DiscoBee loads covers and play/pause icons by link.

## Troubleshooting

- **Tools → DiscoBee → Status...** shows whether DiscoBee is connected to Discord, the last error Discord reported, and where the current cover came from.

  ![The DiscoBee status window: connected as Raven, the current cover found on Deezer, 15 covers cached, and the log file location](Screenshots/status.png)

- **Tools → DiscoBee → Open log file** opens the log. Tick *Detailed log* in the settings to see every message sent to Discord.
- **Wrong or missing cover:** use *Find this album's cover again*. Albums with unusual tags can be set to *Upload my artwork only*.
- Settings, the cover cache and the log are stored in `%AppData%\MusicBee\DiscoBee` (or the portable MusicBee's `AppData` folder).

## Privacy

Online lookups send the artist and album name to Apple (iTunes), Deezer and MusicBrainz. Uploads put the cover image on catbox.moe at an unlisted but public link. Choose *Look up online only* if you never want anything uploaded.

## Building

- **Windows:** `dotnet build -c Release` (or open `DiscoBee.sln` in Visual Studio). The plugin is `bin\Release\net48\mb_DiscoBee.dll`.
- **Linux:** `./build.sh` (needs `dotnet-sdk-8.0` and `mono-devel`). Tests: `./tests/run.sh`.
- **Releases:** GitHub Actions builds every push. When a push to `main` has a new version number (`VersionMajor`/`VersionMinor`/`VersionRevision` in `DiscoBee.cs`), it publishes a release with `DiscoBee.zip`, using that version's section of `CHANGELOG.md` as the notes.

## License

Apache License 2.0, the same as DiscordBee. See `LICENSE` and `NOTICE`.
