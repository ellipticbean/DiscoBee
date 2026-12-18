namespace MusicBeePlugin
{
  using System;
  using System.Collections.Generic;
  using System.IO;
  using System.Reflection;
  using System.Runtime.Serialization;
  using System.Xml;

  // fields are written via reflection (SetIfChanged) and by the DataContractSerializer
#pragma warning disable CS0649
  [DataContract]
  public class Settings
  {
    /// <summary>The Discord application DiscordBee registered. Its name is "MusicBee" and it has logo/play/pause/stop assets.</summary>
    public const string DefaultDiscordAppId = "409394531948298250";

    private string FilePath { get; set; }
    public bool IsDirty { get; private set; }

    public static readonly IReadOnlyDictionary<string, string> defaults = new Dictionary<string, string>()
    {
      {"Separator", "./-_"},
      {"LargeImageText", "[Album]"},
      {"SmallImageText", "[PlayState]"},
      {"PresenceState", "[Artist]"},
      {"PresenceDetails", "[TrackTitle]"},
      {"PresenceTrackCnt", "[TrackCount]"},
      {"PresenceTrackNo", "[TrackNo]"},
      {"ButtonLabel", "View on Last.fm"},
      {"ButtonUrl", "https://www.last.fm/music/[Artist]/_/[TrackTitle]"},
      {"DiscordAppId", DefaultDiscordAppId},
      {"LogoImageUrl", ""},
    };

    public event EventHandler<SettingChangedEventArgs> SettingChanged;

    // Only user-changed values are stored; null means "use the default".

    #region Settings

    [DataMember] private string _separator;

    public string Separator
    {
      get => _separator ?? defaults["Separator"];
      set => SetIfChanged("_separator", value);
    }

    [DataMember] private string _largeImageText;

    public string LargeImageText
    {
      get => _largeImageText ?? defaults["LargeImageText"];
      set => SetIfChanged("_largeImageText", value);
    }

    [DataMember] private string _smallImageText;

    public string SmallImageText
    {
      get => _smallImageText ?? defaults["SmallImageText"];
      set => SetIfChanged("_smallImageText", value);
    }

    [DataMember] private string _presenceState;

    public string PresenceState
    {
      get => _presenceState ?? defaults["PresenceState"];
      set => SetIfChanged("_presenceState", value);
    }

    [DataMember] private string _presenceDetails;

    public string PresenceDetails
    {
      get => _presenceDetails ?? defaults["PresenceDetails"];
      set => SetIfChanged("_presenceDetails", value);
    }

    [DataMember] private string _presenceTrackCnt;

    public string PresenceTrackCnt
    {
      get => _presenceTrackCnt ?? defaults["PresenceTrackCnt"];
      set => SetIfChanged("_presenceTrackCnt", value);
    }

    [DataMember] private string _presenceTrackNo;

    public string PresenceTrackNo
    {
      get => _presenceTrackNo ?? defaults["PresenceTrackNo"];
      set => SetIfChanged("_presenceTrackNo", value);
    }

    [DataMember] private string _discordAppId;

    public string DiscordAppId
    {
      get => string.IsNullOrWhiteSpace(_discordAppId) ? defaults["DiscordAppId"] : _discordAppId;
      set => SetIfChanged("_discordAppId", string.IsNullOrWhiteSpace(value) || value == DefaultDiscordAppId ? null : value.Trim());
    }

    public bool UsesDefaultAppId => DiscordAppId == DefaultDiscordAppId;

    [DataMember] private string _logoImageUrl;

    /// <summary>Optional https image shown when there's no cover. Empty = built-in logo.</summary>
    public string LogoImageUrl
    {
      get => _logoImageUrl ?? defaults["LogoImageUrl"];
      set => SetIfChanged("_logoImageUrl", string.IsNullOrWhiteSpace(value) ? null : value.Trim());
    }

    [DataMember] private bool? _updatePresenceWhenStopped;

    public bool UpdatePresenceWhenStopped
    {
      get => _updatePresenceWhenStopped ?? true;
      set => SetIfChanged("_updatePresenceWhenStopped", (bool?)value);
    }

    [DataMember] private bool? _showTime;

    public bool ShowTime
    {
      get => _showTime ?? true;
      set => SetIfChanged("_showTime", (bool?)value);
    }

    [DataMember] private bool? _showRemainingTime;

    public bool ShowRemainingTime
    {
      get => _showRemainingTime ?? false;
      set => SetIfChanged("_showRemainingTime", (bool?)value);
    }

    [DataMember] private bool? _textOnly;

    public bool TextOnly
    {
      get => _textOnly ?? false;
      set => SetIfChanged("_textOnly", (bool?)value);
    }

    [DataMember] private bool? _showPlayState;

    public bool ShowPlayState
    {
      get => _showPlayState ?? true;
      set => SetIfChanged("_showPlayState", (bool?)value);
    }

    [DataMember] private bool? _showOnlyNonPlayingState;

    public bool ShowOnlyNonPlayingState
    {
      get => _showOnlyNonPlayingState ?? true;
      set => SetIfChanged("_showOnlyNonPlayingState", (bool?)value);
    }

    [DataMember] private int? _coverSource;

    /// <summary>0 = online lookup then upload, 1 = upload only, 2 = online lookup only, 3 = off.</summary>
    public int CoverSource
    {
      get => _coverSource ?? 0;
      set => SetIfChanged("_coverSource", (int?)value);
    }

    [DataMember] private int? _uploadHost;

    /// <summary>0 = Catbox (permanent), 1 = Litterbox (72 hours).</summary>
    public int UploadHost
    {
      get => _uploadHost ?? 0;
      set => SetIfChanged("_uploadHost", (int?)value);
    }

    [DataMember] private int? _activityType;

    /// <summary>0 = "Listening to", 1 = "Playing".</summary>
    public int ActivityType
    {
      get => _activityType ?? 0;
      set => SetIfChanged("_activityType", (int?)value);
    }

    [DataMember] private int? _statusDisplay;

    /// <summary>What follows "Listening to" in the member list: 0 = app name, 1 = state line, 2 = details line.</summary>
    public int StatusDisplay
    {
      get => _statusDisplay ?? 1;
      set => SetIfChanged("_statusDisplay", (int?)value);
    }

    [DataMember] private bool? _detailedLog;

    public bool DetailedLog
    {
      get => _detailedLog ?? false;
      set => SetIfChanged("_detailedLog", (bool?)value);
    }

    [DataMember] private string _buttonLabel;

    public string ButtonLabel
    {
      get => string.IsNullOrEmpty(_buttonLabel) ? defaults["ButtonLabel"] : _buttonLabel;
      set => SetIfChanged("_buttonLabel", value == defaults["ButtonLabel"] ? null : value);
    }

    [DataMember] private string _buttonUrl;

    public string ButtonUrl
    {
      get => string.IsNullOrEmpty(_buttonUrl) ? defaults["ButtonUrl"] : _buttonUrl;
      set => SetIfChanged("_buttonUrl", value == defaults["ButtonUrl"] ? null : value);
    }

    [DataMember] private bool? _showButton;

    public bool ShowButton
    {
      get => _showButton ?? false;
      set => SetIfChanged("_showButton", (bool?)value);
    }

    #endregion

    public static Settings GetInstance(string filePath)
    {
      Settings newSettings;

      try
      {
        newSettings = Load(filePath);
      }
      catch (Exception e) when (e is IOException || e is XmlException || e is InvalidOperationException || e is SerializationException)
      {
        newSettings = new Settings();
      }

      newSettings.FilePath = filePath;

      return newSettings;
    }

    /// <summary>Stores the raw field value; fires SettingChanged when the effective value changes.</summary>
    private void SetIfChanged(string fieldName, object rawValue)
    {
      var field = GetType().GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Instance);
      var prop = field == null ? null : GetType().GetProperty(GetPropertyNameForField(field.Name), BindingFlags.Instance | BindingFlags.Public);
      if (field == null || prop == null)
      {
        return;
      }

      var oldRaw = field.GetValue(this);
      if (Equals(oldRaw, rawValue))
      {
        return;
      }

      var oldEffective = prop.GetValue(this, null);
      field.SetValue(this, rawValue);
      IsDirty = true;
      var newEffective = prop.GetValue(this, null);

      if (!Equals(oldEffective, newEffective))
      {
        OnSettingChanged(new SettingChangedEventArgs
        {
          SettingProperty = prop.Name,
          OldValue = oldEffective,
          NewValue = newEffective
        });
      }
    }

    private static string GetPropertyNameForField(string field)
    {
      if (field.StartsWith("_"))
      {
        string tmp = field.Remove(0, 1);
        return tmp[0].ToString().ToUpper() + tmp.Substring(1);
      }
      return null;
    }

    public void Save()
    {
      if (!IsDirty)
      {
        return;
      }

      var dir = Path.GetDirectoryName(FilePath);
      if (dir != null && !Directory.Exists(dir))
      {
        Directory.CreateDirectory(dir);
      }

      using (var writer = XmlWriter.Create(FilePath))
      {
        var serializer = new DataContractSerializer(GetType());
        serializer.WriteObject(writer, this);
        writer.Flush();
      }
      IsDirty = false;
    }

    private static Settings Load(string filePath)
    {
      using (var stream = File.OpenRead(filePath))
      {
        var serializer = new DataContractSerializer(typeof(Settings));
        return serializer.ReadObject(stream) as Settings ?? throw new InvalidOperationException("empty settings file");
      }
    }

    /// <summary>Resets every setting to its default (fires change events), keeps the file path.</summary>
    public void Clear()
    {
      foreach (var field in GetType().GetFields(BindingFlags.NonPublic | BindingFlags.Instance))
      {
        if (field.Name.StartsWith("_") && field.GetCustomAttribute<DataMemberAttribute>() != null)
        {
          SetIfChanged(field.Name, null);
        }
      }
    }

    public void Delete()
    {
      if (File.Exists(FilePath))
      {
        File.Delete(FilePath);
      }
    }

    protected virtual void OnSettingChanged(SettingChangedEventArgs e)
    {
      SettingChanged?.Invoke(this, e);
    }

    public class SettingChangedEventArgs : EventArgs
    {
      public string SettingProperty { get; set; }
      public object OldValue { get; set; }
      public object NewValue { get; set; }
    }
  }
#pragma warning restore CS0649
}
