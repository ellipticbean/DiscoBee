namespace MusicBeePlugin.Util
{
  using System;
  using System.IO;
  using System.Text;

  /// <summary>
  /// Tiny file logger. Writes to DiscoBee.log next to the settings file so problems
  /// (Discord rejecting a presence, a cover lookup failing, ...) can actually be seen.
  /// </summary>
  internal static class Log
  {
    private const long MaxBytes = 1024 * 1024;
    private static readonly object Sync = new object();
    private static string _path;
    private static int _writesSinceCheck;

    public static string FilePath => _path;

    /// <summary>When false, Debug() lines are skipped.</summary>
    public static bool Verbose { get; set; }

    public static void Init(string path)
    {
      _path = path;
      try
      {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
          Directory.CreateDirectory(dir);
        }
        Rotate();
      }
      catch
      {
        // logging must never break the plugin
      }
    }

    public static void Debug(string message)
    {
      if (Verbose)
      {
        Write("DEBUG", message);
      }
    }

    public static void Info(string message) => Write("INFO ", message);

    public static void Warn(string message) => Write("WARN ", message);

    public static void Error(string message, Exception ex = null)
    {
      Write("ERROR", ex == null ? message : $"{message}: {ex.GetType().Name}: {ex.Message}");
    }

    private static void Write(string level, string message)
    {
      var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}";
      System.Diagnostics.Debug.WriteLine(line, "DiscoBee");

      if (_path == null)
      {
        return;
      }

      lock (Sync)
      {
        try
        {
          if (++_writesSinceCheck >= 200)
          {
            _writesSinceCheck = 0;
            Rotate();
          }
          File.AppendAllText(_path, line + Environment.NewLine, Encoding.UTF8);
        }
        catch
        {
          // ignored
        }
      }
    }

    private static void Rotate()
    {
      var info = new FileInfo(_path);
      if (info.Exists && info.Length > MaxBytes)
      {
        var old = _path + ".old";
        if (File.Exists(old))
        {
          File.Delete(old);
        }
        File.Move(_path, old);
      }
    }
  }
}
