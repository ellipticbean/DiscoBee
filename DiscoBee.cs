namespace MusicBeePlugin
{
  using MusicBeePlugin.Covers;
  using MusicBeePlugin.Discord;
  using MusicBeePlugin.UI;
  using MusicBeePlugin.Util;
  using System;
  using System.Collections.Generic;
  using System.Diagnostics;
  using System.Globalization;
  using System.IO;
  using System.Text;
  using System.Text.RegularExpressions;
  using System.Threading.Tasks;
  using System.Timers;
  using System.Windows.Forms;
  using Timer = System.Timers.Timer;

  public partial class Plugin
  {
    private const string PluginName = "DiscoBee";
    private const int VersionMajor = 1;
    private const int VersionMinor = 0;
    private const int VersionRevision = 0;

    /// <summary>Icons used when a custom Discord app (without uploaded assets) is configured.</summary>
    private const string IconBaseUrl = "https://raw.githubusercontent.com/ellipticbean/DiscoBee/main/Resources/Icons/";

    private const int MaxTextBytes = 128;
    private const char PadChar = '\u2800'; // braille blank: invisible, but not stripped as whitespace

    private MusicBeeApiInterface _mbApiInterface;
    private readonly PluginInfo _about = new PluginInfo();
    private DiscordIpcClient _discord;
    private CoverArtResolver _covers;
    private LayoutHandler _layoutHandler;
    private Settings _settings;
    private SettingsWindow _settingsWindow;
    private string _workingDir;

    private readonly Timer _updateTimer = new Timer(350) { AutoReset = false };
    private readonly Timer _seekTimer = new Timer(2000) { AutoReset = true };
    private readonly object _updateLock = new object();

    // what was sent last, for the status window and seek detection
    private long _sentStartMs = -1;
    private string _lastCoverInfo = "nothing played yet";

    public PluginInfo Initialise(IntPtr apiInterfacePtr)
    {
      _mbApiInterface = new MusicBeeApiInterface();
      _mbApiInterface.Initialise(apiInterfacePtr);
      _about.PluginInfoVersion = PluginInfoVersion;
      _about.Name = PluginName;
      _about.Description = "Shows what you're playing in MusicBee on your Discord profile, with album covers";
      _about.Author = "Raven (based on DiscordBee by Stefan Lengauer)";
      _about.TargetApplication = "";
      _about.Type = PluginType.General;
      _about.VersionMajor = VersionMajor;
      _about.VersionMinor = VersionMinor;
      _about.Revision = VersionRevision;
      _about.MinInterfaceVersion = MinInterfaceVersion;
      _about.MinApiRevision = MinApiRevision;
      _about.ReceiveNotifications = ReceiveNotificationFlags.PlayerEvents | ReceiveNotificationFlags.TagEvents;
      _about.ConfigurationPanelHeight = 0; // MusicBee calls Configure() which opens our own window

      _workingDir = Path.Combine(_mbApiInterface.Setting_GetPersistentStoragePath(), PluginName);
      Directory.CreateDirectory(_workingDir);
      Log.Init(Path.Combine(_workingDir, "DiscoBee.log"));

      _settings = Settings.GetInstance(Path.Combine(_workingDir, "DiscoBee.settings"));
      _settings.SettingChanged += SettingChangedCallback;
      Log.Verbose = _settings.DetailedLog;
      Log.Info($"DiscoBee {GetVersionString()} starting (MusicBee API revision {_mbApiInterface.ApiRevision})");

      _covers = new CoverArtResolver(Path.Combine(_workingDir, "covers.json"))
      {
        Mode = (CoverSource)_settings.CoverSource,
        HostKind = (UploadHostKind)_settings.UploadHost,
      };

      _discord = new DiscordIpcClient { ApplicationId = _settings.DiscordAppId };

      // Match least number of chars possible but min 1
      _layoutHandler = new LayoutHandler(new Regex("\\[([^[]+?)\\]"));

      AddToolsMenu();

      _updateTimer.Elapsed += (s, e) => UpdatePresence();
      _seekTimer.Elapsed += SeekTimerElapsed;
      _seekTimer.Start();

      return _about;
    }

    private void AddToolsMenu()
    {
      try
      {
        var menu = (ToolStripMenuItem)_mbApiInterface.MB_AddMenuItem($"mnuTools/{PluginName}", null, null);
        menu.DropDown.Items.Add("Settings...", null, (s, e) => Configure(IntPtr.Zero));
        menu.DropDown.Items.Add("Status...", null, (s, e) => ShowStatus());
        menu.DropDown.Items.Add(new ToolStripSeparator());
        menu.DropDown.Items.Add("Find this album's cover again", null, (s, e) => RefreshCurrentCover());
        menu.DropDown.Items.Add("Reconnect to Discord", null, (s, e) =>
        {
          _discord.Reconnect();
          RequestUpdate();
        });
        menu.DropDown.Items.Add("Clear cover cache", null, (s, e) => ClearCoverCache());
        menu.DropDown.Items.Add(new ToolStripSeparator());
        menu.DropDown.Items.Add("Open log file", null, (s, e) => OpenLog());
      }
      catch (Exception ex)
      {
        Log.Error("Could not add the Tools menu", ex);
      }
    }

    public string GetVersionString() => $"{VersionMajor}.{VersionMinor}.{VersionRevision}";

    public bool Configure(IntPtr panelHandle)
    {
      if (_settingsWindow == null || _settingsWindow.IsDisposed)
      {
        _settingsWindow = new SettingsWindow(this, _settings);
      }
      _settingsWindow.Show();
      _settingsWindow.BringToFront();
      return true;
    }

    // called by MusicBee when the user clicks Apply or Save in the MusicBee Preferences screen.
    public void SaveSettings()
    {
      _settings.Save();
    }

    // MusicBee is closing the plugin (plugin is being disabled by user or MusicBee is shutting down)
    public void Close(PluginCloseReason reason)
    {
      Log.Info("Closing (" + reason + ")");
      _seekTimer.Stop();
      _updateTimer.Stop();
      _covers?.Save();
      _discord?.Dispose();
    }

    // uninstall this plugin - clean up any persisted files
    public void Uninstall()
    {
      try
      {
        _settings.Delete();
        Directory.Delete(_workingDir, true);
      }
      catch
      {
        // ignored
      }
    }

    public void ReceiveNotification(string sourceFileUrl, NotificationType type)
    {
      switch (type)
      {
        case NotificationType.PluginStartup:
        case NotificationType.TrackChanged:
        case NotificationType.PlayStateChanged:
        case NotificationType.NowPlayingArtworkReady:
          RequestUpdate();
          break;
        case NotificationType.TagsChanged:
          if (string.Equals(sourceFileUrl, _mbApiInterface.NowPlaying_GetFileUrl(), StringComparison.OrdinalIgnoreCase))
          {
            RequestUpdate();
          }
          break;
        case NotificationType.VolumeLevelChanged:
        case NotificationType.VolumeMuteChanged:
          // fires very often while dragging the slider, only matters if a text shows the volume
          if (UsesPlaceholder("Volume"))
          {
            RequestUpdate();
          }
          break;
      }
    }

    private void RequestUpdate()
    {
      if (!_updateTimer.Enabled)
      {
        _updateTimer.Start();
      }
    }

    private void SettingChangedCallback(object sender, Settings.SettingChangedEventArgs e)
    {
      switch (e.SettingProperty)
      {
        case nameof(Settings.DiscordAppId):
          Log.Info("Discord App ID changed to " + _settings.DiscordAppId);
          _discord.ApplicationId = _settings.DiscordAppId;
          break;
        case nameof(Settings.CoverSource):
          _covers.Mode = (CoverSource)_settings.CoverSource;
          break;
        case nameof(Settings.UploadHost):
          _covers.HostKind = (UploadHostKind)_settings.UploadHost;
          break;
        case nameof(Settings.DetailedLog):
          Log.Verbose = _settings.DetailedLog;
          break;
      }
      RequestUpdate();
    }

    private bool UsesPlaceholder(string name)
    {
      var token = "[" + name + "]";
      return _settings.PresenceDetails.Contains(token) || _settings.PresenceState.Contains(token)
        || _settings.LargeImageText.Contains(token) || _settings.SmallImageText.Contains(token)
        || (_settings.ShowButton && (_settings.ButtonLabel.Contains(token) || _settings.ButtonUrl.Contains(token)));
    }

    public Dictionary<string, string> GenerateMetaDataDictionary(string fileUrl = null)
    {
      var ret = new Dictionary<string, string>(Enum.GetNames(typeof(MetaDataType)).Length + Enum.GetNames(typeof(FilePropertyType)).Length);

      foreach (MetaDataType elem in Enum.GetValues(typeof(MetaDataType)))
      {
        ret[elem.ToString()] = string.IsNullOrWhiteSpace(fileUrl) ? _mbApiInterface.NowPlaying_GetFileTag(elem) : _mbApiInterface.Library_GetFileTag(fileUrl, elem);
      }
      foreach (FilePropertyType elem in Enum.GetValues(typeof(FilePropertyType)))
      {
        ret[elem.ToString()] = string.IsNullOrWhiteSpace(fileUrl) ? _mbApiInterface.NowPlaying_GetFileProperty(elem) : _mbApiInterface.Library_GetFileProperty(fileUrl, elem);
      }
      ret["Extension"] = Path.GetExtension(string.IsNullOrWhiteSpace(fileUrl) ? _mbApiInterface.NowPlaying_GetFileUrl() ?? "" : fileUrl).TrimStart('.').ToUpper();
      ret["PlayState"] = _mbApiInterface.Player_GetPlayState().ToString();
      ret["Volume"] = Convert.ToInt32(_mbApiInterface.Player_GetVolume() * 100.0f).ToString();

      return ret;
    }

    #region Presence

    private void UpdatePresence()
    {
      lock (_updateLock)
      {
        try
        {
          UpdatePresenceCore();
        }
        catch (Exception ex)
        {
          Log.Error("Updating the presence failed", ex);
        }
      }
    }

    private void UpdatePresenceCore()
    {
      var playState = _mbApiInterface.Player_GetPlayState();
      var fileUrl = _mbApiInterface.NowPlaying_GetFileUrl();

      if (playState == PlayState.Loading || playState == PlayState.Undefined)
      {
        return; // another PlayStateChanged follows
      }

      var notPlaying = playState == PlayState.Paused || playState == PlayState.Stopped;
      if (string.IsNullOrEmpty(fileUrl) || (notPlaying && !_settings.UpdatePresenceWhenStopped))
      {
        Log.Debug("Clearing presence (" + playState + ")");
        _sentStartMs = -1;
        _discord.SetActivity(null);
        return;
      }

      var meta = GenerateMetaDataDictionary();
      string Render(string template) => _layoutHandler.Render(template, meta, _settings.Separator);

      var listening = _settings.ActivityType == 0;
      var activity = new Dictionary<string, object>
      {
        { "type", listening ? 2 : 0 },
      };
      if (_settings.StatusDisplay == 1 || _settings.StatusDisplay == 2)
      {
        activity["status_display_type"] = _settings.StatusDisplay;
      }

      PutText(activity, "details", Render(_settings.PresenceDetails));
      PutText(activity, "state", Render(_settings.PresenceState));

      // time / progress bar (Discord wants unix milliseconds)
      _sentStartMs = -1;
      if (playState == PlayState.Playing && _settings.ShowTime)
      {
        var position = Math.Max(0, _mbApiInterface.Player_GetPosition());
        var duration = _mbApiInterface.NowPlaying_GetDuration();
        var start = UnixNowMs() - position;
        var timestamps = new Dictionary<string, object>();
        if (listening || !_settings.ShowRemainingTime)
        {
          timestamps["start"] = start;
        }
        if (duration > 0 && (listening || _settings.ShowRemainingTime))
        {
          timestamps["end"] = start + duration;
        }
        if (timestamps.Count > 0)
        {
          activity["timestamps"] = timestamps;
          _sentStartMs = start;
        }
      }

      // "(3 of 12)"
      if (int.TryParse(Render(_settings.PresenceTrackNo), NumberStyles.Integer, CultureInfo.InvariantCulture, out var trackNo)
        && int.TryParse(Render(_settings.PresenceTrackCnt), NumberStyles.Integer, CultureInfo.InvariantCulture, out var trackCount)
        && trackNo > 0 && trackCount >= trackNo)
      {
        activity["party"] = new Dictionary<string, object> { { "id", "discobee" }, { "size", new[] { trackNo, trackCount } } };
      }

      if (!_settings.TextOnly)
      {
        var cover = GetCoverUrl(meta);
        if (cover != null && cover.Length > 256)
        {
          Log.Debug("Cover URL too long for Discord, using the logo: " + cover);
          cover = null;
        }
        var assets = new Dictionary<string, object>
        {
          { "large_image", cover ?? LogoImage() },
        };
        PutText(assets, "large_text", Render(_settings.LargeImageText));

        var showIcon = _settings.ShowPlayState && !(playState == PlayState.Playing && _settings.ShowOnlyNonPlayingState);
        if (showIcon)
        {
          assets["small_image"] = StateIcon(playState);
          PutText(assets, "small_text", Render(_settings.SmallImageText));
        }
        activity["assets"] = assets;
      }

      if (_settings.ShowButton)
      {
        var url = _layoutHandler.RenderUrl(_settings.ButtonUrl, meta, '\\');
        var label = FitText(_settings.ButtonLabel, 32);
        if (ValidationHelpers.ValidateUri(url) && url.Length <= 512 && label != null)
        {
          activity["buttons"] = new object[] { new Dictionary<string, object> { { "label", label }, { "url", url } } };
        }
        else
        {
          Log.Debug("Button skipped, invalid url: " + url);
        }
      }

      _discord.SetActivity(activity);
    }

    /// <summary>Returns a cover URL, waiting briefly for a lookup; a slow lookup updates the presence when done.</summary>
    private string GetCoverUrl(Dictionary<string, string> meta)
    {
      if (_covers.Mode == CoverSource.Off)
      {
        _lastCoverInfo = "covers are turned off";
        return null;
      }

      meta.TryGetValue(nameof(MetaDataType.Artist), out var artist);
      meta.TryGetValue(nameof(MetaDataType.AlbumArtist), out var albumArtist);
      meta.TryGetValue(nameof(MetaDataType.Album), out var album);
      meta.TryGetValue(nameof(MetaDataType.TrackTitle), out var title);
      var query = new CoverQuery(artist, albumArtist, album, title);

      if (_covers.TryGetCached(query, out var cached))
      {
        _lastCoverInfo = cached == null ? $"{query}: no cover, showing the logo" : $"{query}: {cached.Url} (from {cached.Source})";
        return cached?.Url;
      }

      var artwork = _covers.NeedsArtwork ? _mbApiInterface.NowPlaying_GetArtwork() : null;
      var task = _covers.ResolveAsync(query, artwork);
      try
      {
        if (task.Wait(TimeSpan.FromMilliseconds(1500)))
        {
          var result = task.Result;
          _lastCoverInfo = result == null ? $"{query}: no cover found, showing the logo" : $"{query}: {result.Url} (from {result.Source})";
          return result?.Url;
        }
      }
      catch (AggregateException ex)
      {
        Log.Error("Cover lookup failed", ex.InnerException);
        return null;
      }

      _lastCoverInfo = $"{query}: still looking...";
      task.ContinueWith(t =>
      {
        if (t.Status == TaskStatus.RanToCompletion && t.Result != null)
        {
          RequestUpdate(); // the answer is cached now
        }
      }, TaskScheduler.Default);
      return null;
    }

    private string LogoImage()
    {
      if (!string.IsNullOrWhiteSpace(_settings.LogoImageUrl))
      {
        return _settings.LogoImageUrl;
      }
      return _settings.UsesDefaultAppId ? "logo" : IconBaseUrl + "MusicBee_Logo.png";
    }

    private string StateIcon(PlayState state)
    {
      string name;
      switch (state)
      {
        case PlayState.Paused:
          name = "pause";
          break;
        case PlayState.Stopped:
          name = "stop";
          break;
        default:
          name = "play";
          break;
      }
      // the default app has these uploaded as assets, custom apps get the same images by URL
      return _settings.UsesDefaultAppId ? name : IconBaseUrl + name + "_white.png";
    }

    private static void PutText(Dictionary<string, object> target, string key, string value)
    {
      var fitted = FitText(value, MaxTextBytes);
      if (fitted != null)
      {
        target[key] = fitted;
      }
    }

    /// <summary>
    /// Discord rejects texts shorter than 2 or longer than 128 characters (and the whole presence with them),
    /// so pad short ones and cut long ones at a character boundary.
    /// </summary>
    internal static string FitText(string value, int maxBytes)
    {
      if (string.IsNullOrWhiteSpace(value))
      {
        return null;
      }
      value = value.Trim();
      if (value.Length < 2)
      {
        value += PadChar;
      }
      if (Encoding.UTF8.GetByteCount(value) <= maxBytes)
      {
        return value;
      }

      const string ellipsis = "\u2026";
      var budget = maxBytes - Encoding.UTF8.GetByteCount(ellipsis);
      var sb = new StringBuilder();
      var used = 0;
      for (var i = 0; i < value.Length; i++)
      {
        var len = char.IsHighSurrogate(value[i]) && i + 1 < value.Length ? 2 : 1;
        var bytes = Encoding.UTF8.GetByteCount(value.Substring(i, len));
        if (used + bytes > budget)
        {
          break;
        }
        sb.Append(value, i, len);
        used += bytes;
        i += len - 1;
      }
      return sb.ToString().TrimEnd() + ellipsis;
    }

    private static long UnixNowMs() => (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;

    /// <summary>MusicBee sends no event when you seek, so compare the clock with the player every 2s.</summary>
    private void SeekTimerElapsed(object sender, ElapsedEventArgs e)
    {
      var sent = _sentStartMs;
      if (sent < 0 || _updateTimer.Enabled)
      {
        return;
      }
      try
      {
        if (_mbApiInterface.Player_GetPlayState() != PlayState.Playing)
        {
          return;
        }
        var actualStart = UnixNowMs() - _mbApiInterface.Player_GetPosition();
        if (Math.Abs(actualStart - sent) > 2500)
        {
          Log.Debug("Seek detected, updating the time");
          RequestUpdate();
        }
      }
      catch
      {
        // ignored
      }
    }

    #endregion

    #region Tools menu

    public void OpenLog()
    {
      try
      {
        if (Log.FilePath == null)
        {
          return;
        }
        if (!File.Exists(Log.FilePath))
        {
          File.WriteAllText(Log.FilePath, "");
        }
        Process.Start(new ProcessStartInfo(Log.FilePath) { UseShellExecute = true });
      }
      catch (Exception ex)
      {
        MessageBox.Show("Could not open the log file:\n" + Log.FilePath + "\n\n" + ex.Message, PluginName);
      }
    }

    private void ShowStatus()
    {
      var sb = new StringBuilder();
      sb.AppendLine(_discord.IsConnected
        ? "Discord: connected" + (_discord.ConnectedUser != null ? " as " + _discord.ConnectedUser : "")
        : "Discord: not connected (is the Discord desktop app running?)");
      sb.AppendLine("App ID: " + _settings.DiscordAppId + (_settings.UsesDefaultAppId ? " (default \"MusicBee\" app)" : " (your own app)"));
      if (!string.IsNullOrEmpty(_discord.LastError))
      {
        sb.AppendLine();
        sb.AppendLine("Last problem: " + _discord.LastError);
      }
      sb.AppendLine();
      sb.AppendLine("Current cover: " + _lastCoverInfo);
      sb.AppendLine("Covers in cache: " + _covers.CachedCount);
      sb.AppendLine();
      sb.AppendLine("Log file: " + Log.FilePath);
      MessageBox.Show(sb.ToString(), PluginName + " status", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void RefreshCurrentCover()
    {
      var meta = GenerateMetaDataDictionary();
      meta.TryGetValue(nameof(MetaDataType.Artist), out var artist);
      meta.TryGetValue(nameof(MetaDataType.AlbumArtist), out var albumArtist);
      meta.TryGetValue(nameof(MetaDataType.Album), out var album);
      meta.TryGetValue(nameof(MetaDataType.TrackTitle), out var title);
      var query = new CoverQuery(artist, albumArtist, album, title);
      var removed = _covers.Forget(query, _mbApiInterface.NowPlaying_GetArtwork());
      Log.Info($"Forgot {removed} cached cover entries for \"{query}\"");
      RequestUpdate();
    }

    private void ClearCoverCache()
    {
      var answer = MessageBox.Show("Forget all cached album covers? They'll be looked up again as songs play.", PluginName, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
      if (answer == DialogResult.Yes)
      {
        _covers.ClearCache();
        Log.Info("Cover cache cleared");
        RequestUpdate();
      }
    }

    #endregion
  }
}
