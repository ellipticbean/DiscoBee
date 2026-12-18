namespace MusicBeePlugin.Covers
{
  using MusicBeePlugin.Util;
  using System;
  using System.Collections.Generic;
  using System.IO;
  using System.Linq;

  /// <summary>
  /// Persistent key -> URL cache (covers.json). An entry with an empty URL means
  /// "looked it up, nothing found" and keeps the plugin from searching again on every play.
  /// </summary>
  internal sealed class CoverCache
  {
    private readonly object _sync = new object();
    private readonly string _path;
    private Dictionary<string, Entry> _entries = new Dictionary<string, Entry>();
    private bool _dirty;
    private DateTime _lastSave = DateTime.MinValue;

    public CoverCache(string path)
    {
      _path = path;
      Load();
    }

    public int Count
    {
      get
      {
        lock (_sync)
        {
          return _entries.Count;
        }
      }
    }

    public bool TryGet(string key, out Entry entry)
    {
      lock (_sync)
      {
        if (_entries.TryGetValue(key, out entry))
        {
          if (entry.ExpiresUtc > DateTime.UtcNow)
          {
            return true;
          }
          _entries.Remove(key);
          _dirty = true;
        }
      }
      entry = null;
      return false;
    }

    public void Set(string key, string url, string source, TimeSpan lifetime)
    {
      lock (_sync)
      {
        _entries[key] = new Entry { Url = url ?? "", Source = source ?? "", ExpiresUtc = DateTime.UtcNow + lifetime };
        _dirty = true;
      }
      SaveIfDue();
    }

    public int RemoveWhere(Func<string, bool> predicate)
    {
      int removed;
      lock (_sync)
      {
        var keys = _entries.Keys.Where(predicate).ToList();
        foreach (var key in keys)
        {
          _entries.Remove(key);
        }
        removed = keys.Count;
        _dirty |= removed > 0;
      }
      Save();
      return removed;
    }

    public void Clear()
    {
      lock (_sync)
      {
        _entries.Clear();
        _dirty = true;
      }
      Save();
    }

    private void SaveIfDue()
    {
      if (DateTime.UtcNow - _lastSave > TimeSpan.FromSeconds(30))
      {
        Save();
      }
    }

    public void Save()
    {
      string json;
      lock (_sync)
      {
        if (!_dirty)
        {
          return;
        }
        var now = DateTime.UtcNow;
        var data = _entries.Where(e => e.Value.ExpiresUtc > now).ToDictionary(
          e => e.Key,
          e => (object)new Dictionary<string, object>
          {
            { "url", e.Value.Url },
            { "src", e.Value.Source },
            { "exp", e.Value.ExpiresUtc.Ticks },
          });
        json = Json.Serialize(data);
        _dirty = false;
        _lastSave = DateTime.UtcNow;
      }

      try
      {
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, json);
        if (File.Exists(_path))
        {
          File.Delete(_path);
        }
        File.Move(tmp, _path);
      }
      catch (Exception ex)
      {
        Log.Error("Could not save cover cache", ex);
      }
    }

    private void Load()
    {
      try
      {
        if (!File.Exists(_path))
        {
          return;
        }
        var parsed = Json.Parse(File.ReadAllText(_path)) as IDictionary<string, object>;
        if (parsed == null)
        {
          return;
        }
        var now = DateTime.UtcNow;
        foreach (var item in parsed)
        {
          long ticks;
          try
          {
            ticks = Convert.ToInt64(Json.Get(item.Value, "exp"));
          }
          catch
          {
            continue;
          }
          var expires = new DateTime(ticks, DateTimeKind.Utc);
          if (expires <= now)
          {
            continue;
          }
          _entries[item.Key] = new Entry
          {
            Url = Json.GetString(item.Value, "url") ?? "",
            Source = Json.GetString(item.Value, "src") ?? "",
            ExpiresUtc = expires,
          };
        }
        Log.Info($"Loaded {_entries.Count} cached covers");
      }
      catch (Exception ex)
      {
        Log.Error("Cover cache unreadable, starting fresh", ex);
        _entries = new Dictionary<string, Entry>();
      }
    }

    internal sealed class Entry
    {
      public string Url { get; set; }
      public string Source { get; set; }
      public DateTime ExpiresUtc { get; set; }
      public bool Found => !string.IsNullOrEmpty(Url);
    }
  }
}
