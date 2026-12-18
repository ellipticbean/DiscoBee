# Changelog

## 1.0.0

First release of DiscoBee, a fork of DiscordBee 3.1.0.

**Install:** download `DiscoBee.zip` below, right-click it → Properties → tick **Unblock**, then follow `INSTALL.txt` inside. If you used DiscordBee, remove `mb_DiscordBee.dll` and the `DiscordBee` folder from MusicBee's Plugins folder first.

- Album covers work again: DiscoBee looks the cover up on iTunes, Deezer and MusicBrainz, and uploads MusicBee's own artwork to Catbox when there's no match. Covers are cached. Imgur is no longer used.
- "Listening to" activity with a progress bar. "Playing" is still available.
- You choose what the member list shows after "Listening to": the app name, the artist or the song.
- The time bar works again (times are now sent in milliseconds), and seeking within a song updates it.
- New Discord connection that reconnects by itself when Discord restarts and logs any error Discord reports.
- Tools → DiscoBee menu: Status, Find this album's cover again, Reconnect to Discord, Clear cover cache, Open log file.
- A single DLL with no extra files or dependencies.
