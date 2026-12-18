// Smoke tests that run without MusicBee, Discord or Windows:
//   ./tests/run.sh
// A fake MusicBee API feeds the real Plugin code, and a fake Discord sits on the other end of
// the IPC "pipe", so the JSON that would reach Discord is checked end to end.
namespace DiscoBee.Tests
{
  using MusicBeePlugin;
  using MusicBeePlugin.Covers;
  using MusicBeePlugin.Discord;
  using MusicBeePlugin.Util;
  using System;
  using System.Collections.Concurrent;
  using System.Collections.Generic;
  using System.IO;
  using System.Linq;
  using System.Reflection;
  using System.Text;
  using System.Text.RegularExpressions;
  using System.Threading;

  internal static class Program
  {
    private static int _passed;
    private static int _failed;

    private static void Check(bool ok, string what)
    {
      if (ok)
      {
        _passed++;
        Console.WriteLine("  ok   " + what);
      }
      else
      {
        _failed++;
        Console.WriteLine("  FAIL " + what);
      }
    }

    private static int Main()
    {
      var tmp = Path.Combine(Path.GetTempPath(), "discobee-tests-" + Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(tmp);
      Log.Init(Path.Combine(tmp, "test.log"));
      Log.Verbose = true;

      Run("text matching", TextMatching);
      Run("text fitting", TextFitting);
      Run("layout", Layout);
      Run("settings", () => SettingsRoundTrip(tmp));
      Run("cover lookup", () => CoverLookup(tmp));
      Run("artwork resize", ArtworkResize);
      Run("ipc protocol", IpcProtocol);
      Run("plugin end to end", () => PluginEndToEnd(tmp));

      Console.WriteLine();
      Console.WriteLine($"{_passed} passed, {_failed} failed");
      Console.WriteLine("log: " + Path.Combine(tmp, "test.log"));
      return _failed == 0 ? 0 : 1;
    }

    private static void Run(string name, Action test)
    {
      Console.WriteLine(name);
      try
      {
        test();
      }
      catch (Exception ex)
      {
        _failed++;
        Console.WriteLine("  FAIL threw " + ex);
      }
    }

    private static void TextMatching()
    {
      Check(TextMatch.Normalize("Sigur Rós") == "sigur ros", "diacritics removed");
      Check(TextMatch.Normalize("The Beatles") == "beatles", "leading 'the' dropped");
      Check(TextMatch.Normalize("In Rainbows (Disk 2)") == "in rainbows", "bracket qualifiers dropped");
      Check(TextMatch.Normalize("Abbey Road - Remastered 2019") == "abbey road", "remaster suffix dropped");
      Check(TextMatch.Normalize("(What's the Story) Morning Glory?") == "morning glory", "leading brackets dropped");
      Check(TextMatch.Normalize("[Untitled]") == "untitled", "all-bracket title kept");
      Check(TextMatch.Normalize("宇多田ヒカル") == "宇多田ヒカル", "japanese kept");
      Check(TextMatch.Similarity(TextMatch.Normalize("OK Computer"), TextMatch.Normalize("OK Computer OKNOTOK 1997 2017")) >= 0.82, "containment matches");
      Check(TextMatch.Similarity(TextMatch.Normalize("Kid A"), TextMatch.Normalize("Amnesiac")) < 0.5, "different albums differ");
      Check(TextMatch.ArtistSimilarity("Beyoncé feat. JAY-Z", "Beyoncé") >= 0.9, "featured artist ignored");
      Check(TextMatch.ArtistSimilarity("Daft Punk", "Daft Punk & Pharrell Williams") >= 0.72, "duo credit accepted");
      Check(TextMatch.ArtistSimilarity("Daft Punk", "Justice") < 0.72, "other artist rejected");
      Check(TextMatch.IsVarious("Various Artists"), "various artists detected");
    }

    private static string Fit(string s, int max)
    {
      var m = typeof(Plugin).GetMethod("FitText", BindingFlags.NonPublic | BindingFlags.Static);
      return (string)m.Invoke(null, new object[] { s, max });
    }

    private static void TextFitting()
    {
      Check(Fit("", 128) == null, "empty -> omitted");
      Check(Fit("   ", 128) == null, "whitespace -> omitted");
      Check(Fit("X", 128) == "X\u2800", "single char padded to 2");
      Check(Fit("Hello", 128) == "Hello", "normal text unchanged");
      var long1 = new string('a', 300);
      var f1 = Fit(long1, 128);
      Check(Encoding.UTF8.GetByteCount(f1) <= 128 && f1.EndsWith("\u2026"), "long ascii cut to 128 bytes with ellipsis");
      var emoji = string.Concat(Enumerable.Repeat("🎵日本", 60));
      var f2 = Fit(emoji, 128);
      Check(Encoding.UTF8.GetByteCount(f2) <= 128, "multibyte cut to 128 bytes");
      Check(!f2.Any(c => char.IsSurrogate(c)) || f2.Where(char.IsHighSurrogate).Count() == f2.Where(char.IsLowSurrogate).Count(), "no broken surrogate pairs");
      Check(Fit("A very long button label that goes on", 32).Length <= 32, "button label <= 32");
    }

    private static void Layout()
    {
      var layout = new LayoutHandler(new Regex("\\[([^[]+?)\\]"));
      var values = new Dictionary<string, string> { { "Artist", "Radiohead" }, { "Album", "" }, { "TrackTitle", "Nude" } };
      Check(layout.Render("[Artist] - [Album]", values, "./-_") == "Radiohead", "empty placeholder and separator removed");
      Check(layout.Render("[TrackTitle]", values, "./-_") == "Nude", "simple render");
      var url = layout.RenderUrl("https://www.last.fm/music/[Artist]/_/[TrackTitle]", new Dictionary<string, string> { { "Artist", "AC/DC" }, { "TrackTitle", "T.N.T." } }, '\\');
      Check(url == "https://www.last.fm/music/AC%2FDC/_/T.N.T.", "url placeholders encoded: " + url);
    }

    private static void SettingsRoundTrip(string tmp)
    {
      var path = Path.Combine(tmp, "s.settings");
      var s = Settings.GetInstance(path);
      Check(s.ActivityType == 0 && s.ShowTime && s.ShowPlayState && s.ShowOnlyNonPlayingState, "defaults");
      Check(s.UsesDefaultAppId, "default app id");
      var changed = new List<string>();
      s.SettingChanged += (o, e) => changed.Add(e.SettingProperty);
      s.CoverSource = 2;
      s.DiscordAppId = "123456789012345678";
      s.PresenceDetails = "[Artist]";
      s.ShowTime = true; // same as default -> stored but no change event
      Check(changed.SequenceEqual(new[] { "CoverSource", "DiscordAppId", "PresenceDetails" }), "change events: " + string.Join(",", changed));
      s.Save();

      var loaded = Settings.GetInstance(path);
      Check(loaded.CoverSource == 2 && loaded.DiscordAppId == "123456789012345678" && loaded.PresenceDetails == "[Artist]" && !loaded.UsesDefaultAppId, "values survive save/load");
      loaded.Clear();
      Check(loaded.CoverSource == 0 && loaded.UsesDefaultAppId && loaded.PresenceDetails == "[TrackTitle]", "restore defaults");
      loaded.DiscordAppId = "";
      Check(loaded.UsesDefaultAppId, "empty app id means default");
      File.WriteAllText(path, "garbage");
      Check(Settings.GetInstance(path).ActivityType == 0, "corrupt settings file falls back to defaults");
    }

    private const string ITunesRadiohead = @"{""resultCount"":3,""results"":[
      {""wrapperType"":""collection"",""collectionType"":""Album"",""artistName"":""Vitamin String Quartet"",""collectionName"":""The String Quartet Tribute to Radiohead's In Rainbows"",""artworkUrl100"":""https://is1-ssl.mzstatic.com/image/thumb/Music/v4/aa/tribute/100x100bb.jpg""},
      {""wrapperType"":""collection"",""collectionType"":""Album"",""artistName"":""Radiohead"",""collectionName"":""In Rainbows (Disk 2)"",""artworkUrl100"":""https://is1-ssl.mzstatic.com/image/thumb/Music/v4/bb/disk2/100x100bb.jpg""},
      {""wrapperType"":""collection"",""collectionType"":""Album"",""artistName"":""Radiohead"",""collectionName"":""In Rainbows"",""artworkUrl100"":""https://is1-ssl.mzstatic.com/image/thumb/Music125/v4/cc/inrainbows/100x100bb.jpg""}]}";

    private const string DeezerHit = @"{""data"":[{""id"":1,""title"":""Ágætis byrjun"",""cover_big"":""https://cdn-images.dzcdn.net/images/cover/abc/500x500-000000-80-0-0.jpg"",""artist"":{""name"":""Sigur Rós""}}],""total"":1}";

    private static void CoverLookup(string tmp)
    {
      var requested = new ConcurrentQueue<string>();
      Http.FakeResponder = url =>
      {
        requested.Enqueue(url);
        if (url.Contains("itunes.apple.com") && url.Contains("Radiohead"))
        {
          return ITunesRadiohead;
        }
        if (url.Contains("itunes.apple.com"))
        {
          return @"{""resultCount"":0,""results"":[]}";
        }
        if (url.Contains("api.deezer.com") && url.Contains("Sigur"))
        {
          return DeezerHit;
        }
        if (url.Contains("api.deezer.com"))
        {
          return @"{""data"":[],""total"":0}";
        }
        if (url.Contains("musicbrainz.org"))
        {
          return @"{""release-groups"":[]}";
        }
        throw new InvalidOperationException("unexpected url " + url);
      };

      try
      {
        var cachePath = Path.Combine(tmp, "covers.json");
        var resolver = new CoverArtResolver(cachePath) { Mode = CoverSource.OnlineOnly };

        var radiohead = new CoverQuery("Radiohead", "Radiohead", "In Rainbows", "Nude");
        Check(!resolver.TryGetCached(radiohead, out _), "not cached at first");
        var r1 = resolver.ResolveAsync(radiohead, null).Result;
        Check(r1 != null && r1.Url.EndsWith("/inrainbows/600x600bb.jpg") && r1.Source == "iTunes", "iTunes picks the real album, 600px: " + r1?.Url);

        var sigur = new CoverQuery("Sigur Ros", "", "Agaetis Byrjun", "Svefn-g-englar");
        var r2 = resolver.ResolveAsync(sigur, null).Result;
        Check(r2 != null && r2.Source == "Deezer" && r2.Url.Contains("dzcdn"), "falls back to Deezer, diacritics-insensitive: " + r2?.Url);

        var unknown = new CoverQuery("Nobody", "", "Unreleased Demos", "Track 1");
        var r3 = resolver.ResolveAsync(unknown, null).Result;
        Check(r3 == null, "nothing found -> null (logo)");
        Check(resolver.TryGetCached(unknown, out var neg) && neg == null, "not-found is cached so it isn't searched again");

        var noAlbum = new CoverQuery("Radiohead", "", "", "Nude");
        Check(noAlbum.Key.StartsWith("track|"), "no album tag -> track lookup key");

        var various = new CoverQuery("Daft Punk", "Various Artists", "Now 100", "x");
        Check(various.IsVarious && various.SearchArtist == "Daft Punk" && various.Key == "album|various|now 100", "compilation key");

        resolver.Save();
        var reloaded = new CoverArtResolver(cachePath) { Mode = CoverSource.OnlineOnly };
        var countBefore = requested.Count;
        Check(reloaded.TryGetCached(radiohead, out var cachedHit) && cachedHit.Url == r1.Url, "cache survives restart");
        Check(requested.Count == countBefore, "cached answer needs no network");

        Check(reloaded.Forget(radiohead, null) >= 1 && !reloaded.TryGetCached(radiohead, out _), "Forget removes the album");

        var off = new CoverArtResolver(Path.Combine(tmp, "off.json")) { Mode = CoverSource.Off };
        Check(off.TryGetCached(radiohead, out var offResult) && offResult == null, "Off mode never looks anything up");
      }
      finally
      {
        Http.FakeResponder = null;
      }
    }

    private static void ArtworkResize()
    {
      using (var bmp = new System.Drawing.Bitmap(1400, 1200))
      using (var ms = new MemoryStream())
      {
        using (var g = System.Drawing.Graphics.FromImage(bmp))
        {
          g.Clear(System.Drawing.Color.OrangeRed);
        }
        bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
        var b64 = Convert.ToBase64String(ms.ToArray());
        var bytes = ArtworkImage.Decode(b64);
        var jpeg = ArtworkImage.ToJpeg(bytes);
        using (var img = System.Drawing.Image.FromStream(new MemoryStream(jpeg)))
        {
          Check(img.Width == 512 && img.Height == 439, $"resized to fit 512px keeping ratio ({img.Width}x{img.Height})");
          Check(img.RawFormat.Guid == System.Drawing.Imaging.ImageFormat.Jpeg.Guid, "encoded as jpeg");
        }
        Check(ArtworkImage.Hash(bytes) == ArtworkImage.Hash(ArtworkImage.Decode(b64)), "stable hash");
        Check(ArtworkImage.Decode("not base64!!") == null && ArtworkImage.Decode("") == null, "bad artwork ignored");
      }
    }

    private static void IpcProtocol()
    {
      using (var discord = new FakeDiscord())
      using (var client = new DiscordIpcClient { PipeFactory = discord.Open, ApplicationId = "409394531948298250" })
      {
        Check(discord.WaitFor(() => client.IsConnected, 5000), "handshake -> connected");
        Check(discord.HandshakeJson.Contains("\"client_id\":\"409394531948298250\"") && discord.HandshakeJson.Contains("\"v\":1"), "handshake payload");
        Check(client.ConnectedUser == "Raven", "user from READY");

        client.SetActivity(new Dictionary<string, object> { { "details", "One" } });
        Check(discord.WaitFor(() => discord.Activities.Count >= 1, 4000), "activity sent");
        for (var i = 2; i <= 6; i++)
        {
          client.SetActivity(new Dictionary<string, object> { { "details", "Update" + i } });
        }
        Thread.Sleep(2500);
        Check(discord.Activities.Count <= 3 && discord.Activities.Last().Contains("\"Update6\""), $"5 rapid updates coalesced, newest wins ({discord.Activities.Count} sent)");
        Check(discord.Activities.Last().Contains("\"cmd\":\"SET_ACTIVITY\"") && discord.Activities.Last().Contains("\"pid\":"), "command shape");

        discord.RejectNext = "child \"activity\" fails because [child \"details\" fails]";
        client.SetActivity(new Dictionary<string, object> { { "details", "Three" } });
        Check(discord.WaitFor(() => client.LastError != null, 4000) && client.LastError.Contains("child"), "Discord error is surfaced: " + client.LastError);

        Check(discord.Ping() && discord.WaitFor(() => discord.PongReceived, 3000), "ping answered with pong");

        client.SetActivity(null);
        Check(discord.WaitFor(() => discord.Activities.Last().Contains("\"activity\":null"), 4000), "clear sends activity:null");

        // Discord restarts: connection drops, client reconnects and re-sends the current activity
        client.SetActivity(new Dictionary<string, object> { { "details", "Four" } });
        discord.WaitFor(() => discord.Activities.Last().Contains("Four"), 4000);
        var before = discord.Activities.Count;
        discord.DropConnection();
        Check(discord.WaitFor(() => discord.Connections >= 2 && discord.Activities.Count > before, 10000), "reconnects after Discord restarts and re-sends");
        Check(discord.Activities.Last().Contains("Four"), "re-sent activity is current");
      }

      using (var discord = new FakeDiscord { RefuseHandshake = true })
      using (var client = new DiscordIpcClient { PipeFactory = discord.Open, ApplicationId = "1" })
      {
        Check(discord.WaitFor(() => client.LastError != null, 5000) && client.LastError.Contains("Invalid Client ID"), "bad app id reported: " + client.LastError);
        Check(!client.IsConnected, "not connected with bad id");
      }

      using (var client = new DiscordIpcClient { PipeFactory = i => null, ApplicationId = "409394531948298250" })
      {
        client.SetActivity(new Dictionary<string, object> { { "details", "x" } });
        Thread.Sleep(300);
        Check(!client.IsConnected, "Discord not running -> just waits, no crash");
      }
    }

    private static void PluginEndToEnd(string tmp)
    {
      Http.FakeResponder = url => url.Contains("itunes") ? ITunesRadiohead : @"{""data"":[],""release-groups"":[]}";
      var state = MusicBeePlugin.Plugin.PlayState.Playing;
      var tags = new Dictionary<MusicBeePlugin.Plugin.MetaDataType, string>
      {
        { MusicBeePlugin.Plugin.MetaDataType.TrackTitle, "Nude" },
        { MusicBeePlugin.Plugin.MetaDataType.Artist, "Radiohead" },
        { MusicBeePlugin.Plugin.MetaDataType.AlbumArtist, "Radiohead" },
        { MusicBeePlugin.Plugin.MetaDataType.Album, "In Rainbows" },
        { MusicBeePlugin.Plugin.MetaDataType.TrackNo, "3" },
        { MusicBeePlugin.Plugin.MetaDataType.TrackCount, "10" },
      };

      var api = new MusicBeePlugin.Plugin.MusicBeeApiInterface
      {
        NowPlaying_GetFileTag = field => tags.TryGetValue(field, out var v) ? v : "",
        NowPlaying_GetFileProperty = p => "",
        NowPlaying_GetFileUrl = () => @"C:\Music\Radiohead\In Rainbows\03 Nude.flac",
        NowPlaying_GetDuration = () => 255000,
        NowPlaying_GetArtwork = () => "",
        Player_GetPlayState = () => state,
        Player_GetPosition = () => 60000,
        Player_GetVolume = () => 0.75f,
      };

      using (var discord = new FakeDiscord())
      {
        var plugin = new Plugin();
        var settings = Settings.GetInstance(Path.Combine(tmp, "e2e.settings"));
        var covers = new CoverArtResolver(Path.Combine(tmp, "e2e-covers.json")) { Mode = CoverSource.OnlineOnly };
        var client = new DiscordIpcClient { PipeFactory = discord.Open, ApplicationId = settings.DiscordAppId };
        Set(plugin, "_mbApiInterface", api);
        Set(plugin, "_settings", settings);
        Set(plugin, "_covers", covers);
        Set(plugin, "_discord", client);
        Set(plugin, "_layoutHandler", new LayoutHandler(new Regex("\\[([^[]+?)\\]")));
        var update = typeof(Plugin).GetMethod("UpdatePresenceCore", BindingFlags.NonPublic | BindingFlags.Instance);

        object SendAndGetActivity()
        {
          var count = discord.Activities.Count;
          update.Invoke(plugin, null);
          discord.WaitFor(() => discord.Activities.Count > count, 5000);
          Thread.Sleep(50);
          return Json.Get(Json.Parse(discord.Activities.Last()), "args", "activity");
        }

        discord.WaitFor(() => client.IsConnected, 5000);
        var a = SendAndGetActivity();
        Console.WriteLine("  sent: " + Json.Serialize(a));
        Check(Json.GetInt(a, -1, "type") == 2, "Listening to");
        Check(Json.GetInt(a, -1, "status_display_type") == 1, "member list shows the state line (artist)");
        Check(Json.GetString(a, "details") == "Nude" && Json.GetString(a, "state") == "Radiohead", "details = title, state = artist");
        var start = Convert.ToInt64(Json.Get(a, "timestamps", "start"));
        var end = Convert.ToInt64(Json.Get(a, "timestamps", "end"));
        var nowMs = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds;
        Check(Math.Abs(nowMs - 60000 - start) < 5000, "start timestamp in milliseconds, accounts for position");
        Check(end - start == 255000, "end - start = track length (progress bar)");
        Check(Json.GetString(a, "assets", "large_image").EndsWith("/inrainbows/600x600bb.jpg"), "cover url from lookup");
        Check(Json.GetString(a, "assets", "large_text") == "In Rainbows", "album as hover text");
        Check(Json.Get(a, "assets", "small_image") == null, "no play icon while playing (default)");
        var party = Json.GetArray(a, "party", "size").Select(Convert.ToInt32).ToArray();
        Check(party.SequenceEqual(new[] { 3, 10 }), "party 3 of 10");
        Check(Json.Get(a, "buttons") == null, "no button by default");

        state = MusicBeePlugin.Plugin.PlayState.Paused;
        a = SendAndGetActivity();
        Check(Json.Get(a, "timestamps") == null, "paused: no timestamps");
        Check(Json.GetString(a, "assets", "small_image") == "pause" && Json.GetString(a, "assets", "small_text") == "Paused", "paused: pause asset + text");

        settings.DiscordAppId = "123456789012345678";
        client.ApplicationId = settings.DiscordAppId;
        discord.WaitFor(() => client.IsConnected, 8000);
        a = SendAndGetActivity();
        Check(Json.GetString(a, "assets", "small_image").StartsWith("https://") && Json.GetString(a, "assets", "small_image").EndsWith("pause_white.png"), "custom app: icons by URL");

        settings.ShowButton = true;
        settings.ActivityType = 1;
        settings.ShowRemainingTime = true;
        settings.StatusDisplay = 0;
        tags[MusicBeePlugin.Plugin.MetaDataType.TrackTitle] = "X";
        state = MusicBeePlugin.Plugin.PlayState.Playing;
        a = SendAndGetActivity();
        Check(Json.GetInt(a, -1, "type") == 0, "Playing type");
        Check(Json.Get(a, "status_display_type") == null, "app name: status_display_type omitted");
        Check(Json.Get(a, "timestamps", "start") == null && Json.Get(a, "timestamps", "end") != null, "playing + remaining: end only");
        Check(Json.GetString(a, "details") == "X\u2800", "1-char title padded");
        var button = Json.GetArray(a, "buttons").FirstOrDefault();
        Check(Json.GetString(button, "url") == "https://www.last.fm/music/Radiohead/_/X" && Json.GetString(button, "label") == "View on Last.fm", "button rendered");

        settings.UpdatePresenceWhenStopped = false;
        state = MusicBeePlugin.Plugin.PlayState.Paused;
        var countBefore = discord.Activities.Count;
        update.Invoke(plugin, null);
        Check(discord.WaitFor(() => discord.Activities.Count > countBefore && discord.Activities.Last().Contains("\"activity\":null"), 5000), "paused + 'keep showing' off: presence cleared");

        settings.UpdatePresenceWhenStopped = true;
        settings.TextOnly = true;
        a = SendAndGetActivity();
        Check(Json.Get(a, "assets") == null, "text only: no images");

        client.Dispose();
      }
      Http.FakeResponder = null;
    }

    private static void Set(object target, string field, object value)
    {
      var f = target.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance) ?? throw new MissingFieldException(field);
      f.SetValue(target, value);
    }
  }

  /// <summary>Stands in for the Discord desktop app on the other end of the IPC pipe.</summary>
  internal sealed class FakeDiscord : IDisposable
  {
    private DuplexPipe _current;
    private volatile bool _disposed;

    public List<string> Activities { get; } = new List<string>();
    public string HandshakeJson { get; private set; } = "";
    public int Connections { get; private set; }
    public bool PongReceived { get; private set; }
    public bool RefuseHandshake { get; set; }
    public string RejectNext { get; set; }

    public Stream Open(int index)
    {
      if (_disposed || index != 0 || (_current != null && !_current.Closed))
      {
        return null;
      }
      var pipe = new DuplexPipe();
      _current = pipe;
      Connections++;
      new Thread(() => Serve(pipe)) { IsBackground = true }.Start();
      return pipe.ClientEnd;
    }

    private void Serve(DuplexPipe pipe)
    {
      try
      {
        while (!_disposed)
        {
          var (op, json) = DiscordIpcClient.ReadFrameAsync(pipe.ServerEnd).Result;
          switch ((int)op)
          {
            case 0:
              HandshakeJson = json;
              if (RefuseHandshake)
              {
                Write(pipe, 2, "{\"code\":4000,\"message\":\"Invalid Client ID\"}");
                pipe.Close();
                return;
              }
              Write(pipe, 1, "{\"cmd\":\"DISPATCH\",\"evt\":\"READY\",\"data\":{\"v\":1,\"user\":{\"id\":\"1\",\"username\":\"raven\",\"global_name\":\"Raven\"}}}");
              break;
            case 1:
              lock (Activities)
              {
                Activities.Add(json);
              }
              var nonce = Json.GetString(Json.Parse(json), "nonce");
              if (RejectNext != null)
              {
                var msg = RejectNext;
                RejectNext = null;
                Write(pipe, 1, Json.Serialize(new Dictionary<string, object> { { "cmd", "SET_ACTIVITY" }, { "evt", "ERROR" }, { "nonce", nonce }, { "data", new Dictionary<string, object> { { "code", 4000 }, { "message", msg } } } }));
              }
              else
              {
                Write(pipe, 1, "{\"cmd\":\"SET_ACTIVITY\",\"evt\":null,\"data\":{},\"nonce\":\"" + nonce + "\"}");
              }
              break;
            case 4:
              PongReceived = true;
              break;
          }
        }
      }
      catch
      {
        // pipe closed
      }
    }

    public bool Ping()
    {
      var pipe = _current;
      if (pipe == null)
      {
        return false;
      }
      Write(pipe, 3, "{\"ping\":1}");
      return true;
    }

    public void DropConnection() => _current?.Close();

    private static void Write(DuplexPipe pipe, int op, string json)
    {
      var payload = Encoding.UTF8.GetBytes(json);
      var buf = new byte[8 + payload.Length];
      BitConverter.GetBytes(op).CopyTo(buf, 0);
      BitConverter.GetBytes(payload.Length).CopyTo(buf, 4);
      payload.CopyTo(buf, 8);
      pipe.ServerEnd.Write(buf, 0, buf.Length);
    }

    public bool WaitFor(Func<bool> condition, int ms)
    {
      var until = DateTime.UtcNow.AddMilliseconds(ms);
      while (DateTime.UtcNow < until)
      {
        bool ok;
        lock (Activities)
        {
          ok = condition();
        }
        if (ok)
        {
          return true;
        }
        Thread.Sleep(20);
      }
      return false;
    }

    public void Dispose()
    {
      _disposed = true;
      _current?.Close();
    }
  }

  /// <summary>Two connected in-memory streams, like both ends of a named pipe.</summary>
  internal sealed class DuplexPipe
  {
    private readonly ByteQueue _toServer = new ByteQueue();
    private readonly ByteQueue _toClient = new ByteQueue();

    public DuplexPipe()
    {
      ClientEnd = new End(this, _toClient, _toServer);
      ServerEnd = new End(this, _toServer, _toClient);
    }

    public Stream ClientEnd { get; }
    public Stream ServerEnd { get; }
    public bool Closed { get; private set; }

    public void Close()
    {
      Closed = true;
      _toServer.Close();
      _toClient.Close();
    }

    private sealed class ByteQueue
    {
      private readonly Queue<byte> _bytes = new Queue<byte>();
      private bool _closed;

      public void Write(byte[] buffer, int offset, int count)
      {
        lock (_bytes)
        {
          if (_closed)
          {
            throw new IOException("pipe closed");
          }
          for (var i = 0; i < count; i++)
          {
            _bytes.Enqueue(buffer[offset + i]);
          }
          Monitor.PulseAll(_bytes);
        }
      }

      public int Read(byte[] buffer, int offset, int count)
      {
        lock (_bytes)
        {
          while (_bytes.Count == 0 && !_closed)
          {
            Monitor.Wait(_bytes);
          }
          var n = 0;
          while (n < count && _bytes.Count > 0)
          {
            buffer[offset + n++] = _bytes.Dequeue();
          }
          return n;
        }
      }

      public void Close()
      {
        lock (_bytes)
        {
          _closed = true;
          Monitor.PulseAll(_bytes);
        }
      }
    }

    private sealed class End : Stream
    {
      private readonly DuplexPipe _owner;
      private readonly ByteQueue _in;
      private readonly ByteQueue _out;

      public End(DuplexPipe owner, ByteQueue input, ByteQueue output)
      {
        _owner = owner;
        _in = input;
        _out = output;
      }

      public override bool CanRead => true;
      public override bool CanSeek => false;
      public override bool CanWrite => true;
      public override long Length => throw new NotSupportedException();
      public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
      public override void Flush() { }
      public override int Read(byte[] buffer, int offset, int count) => _in.Read(buffer, offset, count);
      public override void Write(byte[] buffer, int offset, int count) => _out.Write(buffer, offset, count);
      public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
      public override void SetLength(long value) => throw new NotSupportedException();

      protected override void Dispose(bool disposing)
      {
        _owner.Close();
        base.Dispose(disposing);
      }
    }
  }
}
