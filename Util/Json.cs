namespace MusicBeePlugin.Util
{
  using System.Collections;
  using System.Collections.Generic;
  using System.Globalization;
  using System.Web.Script.Serialization;

  /// <summary>
  /// Thin wrapper around the JSON serializer that ships with .NET Framework,
  /// so the plugin needs no extra DLLs. Parsed objects come back as
  /// Dictionary&lt;string, object&gt; and object[].
  /// </summary>
  internal static class Json
  {
    private static JavaScriptSerializer NewSerializer()
    {
      return new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 64 };
    }

    public static string Serialize(object value) => NewSerializer().Serialize(value);

    public static object Parse(string json) => string.IsNullOrWhiteSpace(json) ? null : NewSerializer().DeserializeObject(json);

    /// <summary>Walks a path of object keys, returns null when anything along the way is missing.</summary>
    public static object Get(object node, params string[] path)
    {
      var current = node;
      foreach (var key in path)
      {
        if (!(current is IDictionary<string, object> dict) || !dict.TryGetValue(key, out current))
        {
          return null;
        }
      }
      return current;
    }

    public static string GetString(object node, params string[] path)
    {
      var value = Get(node, path);
      if (value == null)
      {
        return null;
      }
      return value is string s ? s : string.Format(CultureInfo.InvariantCulture, "{0}", value);
    }

    public static int GetInt(object node, int fallback, params string[] path)
    {
      var value = Get(node, path);
      if (value == null)
      {
        return fallback;
      }
      try
      {
        return System.Convert.ToInt32(value, CultureInfo.InvariantCulture);
      }
      catch
      {
        return fallback;
      }
    }

    public static IEnumerable<object> GetArray(object node, params string[] path)
    {
      var value = Get(node, path);
      if (value is IEnumerable list && !(value is string) && !(value is IDictionary<string, object>))
      {
        foreach (var item in list)
        {
          yield return item;
        }
      }
    }
  }
}
