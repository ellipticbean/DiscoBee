namespace MusicBeePlugin.Covers
{
  using System;
  using System.Collections.Generic;
  using System.Globalization;
  using System.Linq;
  using System.Text;
  using System.Text.RegularExpressions;

  /// <summary>
  /// Fuzzy comparison of artist / album names so an online search result is only used
  /// when it really is the album that's playing.
  /// </summary>
  internal static class TextMatch
  {
    private static readonly Regex Bracketed = new Regex(@"[\(\[\{][^\)\]\}]*[\)\]\}]", RegexOptions.Compiled);
    private static readonly Regex EditionSuffix = new Regex(
      @"\s[-\u2013\u2014:]\s.*\b(remaster(ed)?|deluxe|edition|version|anniversary|expanded|bonus|reissue|mono|stereo)\b.*$",
      RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex Spaces = new Regex(@"\s+", RegexOptions.Compiled);
    private static readonly Regex FeatSplit = new Regex(@"\s(feat\.?|ft\.?|featuring|with|x|vs\.?)\s", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly HashSet<string> VariousNames = new HashSet<string> { "various artists", "various", "va", "verschiedene interpreten", "artistes divers" };

    public static string Normalize(string value)
    {
      if (string.IsNullOrWhiteSpace(value))
      {
        return "";
      }

      var s = value.ToLowerInvariant();
      s = EditionSuffix.Replace(s, " ");
      var withoutBrackets = Bracketed.Replace(s, " ");
      // don't strip brackets if the whole title is in brackets
      if (!string.IsNullOrWhiteSpace(withoutBrackets))
      {
        s = withoutBrackets;
      }
      s = RemoveDiacritics(s).Replace("&", " and ");

      var sb = new StringBuilder(s.Length);
      foreach (var c in s)
      {
        sb.Append(char.IsLetterOrDigit(c) ? c : ' ');
      }
      s = Spaces.Replace(sb.ToString(), " ").Trim();
      if (s.StartsWith("the ", StringComparison.Ordinal))
      {
        s = s.Substring(4);
      }
      return s;
    }

    /// <summary>First credited artist ("A feat. B" -> "A", "A; B" -> "A").</summary>
    public static string PrimaryArtist(string artist)
    {
      if (string.IsNullOrWhiteSpace(artist))
      {
        return "";
      }
      var first = artist.Split(new[] { ';', '/' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? artist;
      first = FeatSplit.Split(first)[0];
      return first.Trim();
    }

    public static bool IsVarious(string artist) => VariousNames.Contains((artist ?? "").Trim().ToLowerInvariant());

    /// <summary>Similarity of two normalized strings, 0..1.</summary>
    public static double Similarity(string a, string b)
    {
      if (a.Length == 0 || b.Length == 0)
      {
        return 0;
      }
      if (a == b)
      {
        return 1;
      }

      var shorter = a.Length <= b.Length ? a : b;
      var longer = a.Length <= b.Length ? b : a;
      double containment = 0;
      if ((" " + longer + " ").Contains(" " + shorter + " "))
      {
        // whole-word containment: "ok computer" in "ok computer oknotok 1997 2017"
        containment = 0.8 + (0.15 * shorter.Length / longer.Length);
      }

      var lev = 1.0 - ((double)Levenshtein(a, b) / Math.Max(a.Length, b.Length));

      var ta = new HashSet<string>(a.Split(' '));
      var tb = new HashSet<string>(b.Split(' '));
      var jaccard = (double)ta.Intersect(tb).Count() / ta.Union(tb).Count();

      return Math.Max(containment, Math.Max(lev, jaccard));
    }

    /// <summary>Compares a credited artist from a search result with the local artist.</summary>
    public static double ArtistSimilarity(string localArtist, string remoteArtist)
    {
      var local = Normalize(localArtist);
      var remote = Normalize(remoteArtist);
      var best = Similarity(local, remote);
      var localPrimary = Normalize(PrimaryArtist(localArtist));
      var remotePrimary = Normalize(PrimaryArtist(remoteArtist));
      best = Math.Max(best, Similarity(localPrimary, remotePrimary));
      // "Artist A & Artist B" vs "Artist A"
      if (localPrimary.Length > 0 && (" " + remote + " ").Contains(" " + localPrimary + " "))
      {
        best = Math.Max(best, 0.85);
      }
      return best;
    }

    private static string RemoveDiacritics(string text)
    {
      var decomposed = text.Normalize(NormalizationForm.FormD);
      var sb = new StringBuilder(decomposed.Length);
      foreach (var c in decomposed)
      {
        if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
        {
          sb.Append(c);
        }
      }
      return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    private static int Levenshtein(string a, string b)
    {
      var prev = new int[b.Length + 1];
      var cur = new int[b.Length + 1];
      for (var j = 0; j <= b.Length; j++)
      {
        prev[j] = j;
      }
      for (var i = 1; i <= a.Length; i++)
      {
        cur[0] = i;
        for (var j = 1; j <= b.Length; j++)
        {
          var cost = a[i - 1] == b[j - 1] ? 0 : 1;
          cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
        }
        var tmp = prev;
        prev = cur;
        cur = tmp;
      }
      return prev[b.Length];
    }
  }
}
