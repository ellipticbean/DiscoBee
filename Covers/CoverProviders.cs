namespace MusicBeePlugin.Covers
{
  using MusicBeePlugin.Util;
  using System;
  using System.Collections.Generic;
  using System.Linq;
  using System.Net.Http;
  using System.Threading;
  using System.Threading.Tasks;

  /// <summary>What we know about the playing track, used for online lookups.</summary>
  internal sealed class CoverQuery
  {
    public CoverQuery(string artist, string albumArtist, string album, string title)
    {
      Artist = artist ?? "";
      AlbumArtist = albumArtist ?? "";
      Album = album ?? "";
      Title = title ?? "";
      IsVarious = TextMatch.IsVarious(AlbumArtist);
      // prefer the album artist for album lookups, unless it's a compilation
      SearchArtist = !string.IsNullOrWhiteSpace(AlbumArtist) && !IsVarious ? AlbumArtist : Artist;
      Key = string.IsNullOrWhiteSpace(Album)
        ? "track|" + TextMatch.Normalize(Artist) + "|" + TextMatch.Normalize(Title)
        : "album|" + (IsVarious ? "various" : TextMatch.Normalize(SearchArtist)) + "|" + TextMatch.Normalize(Album);
    }

    public string Artist { get; }
    public string AlbumArtist { get; }
    public string Album { get; }
    public string Title { get; }
    public bool IsVarious { get; }
    public string SearchArtist { get; }
    public bool HasAlbum => !string.IsNullOrWhiteSpace(Album);
    public bool IsSearchable => (HasAlbum || !string.IsNullOrWhiteSpace(Title)) && (!string.IsNullOrWhiteSpace(SearchArtist) || IsVarious);

    /// <summary>Stable cache key for this album (or single track when there's no album tag).</summary>
    public string Key { get; }

    public override string ToString() => HasAlbum ? $"{SearchArtist} - {Album}" : $"{Artist} - {Title} (no album tag)";
  }

  internal sealed class CoverMatch
  {
    public string Url { get; set; }
    public string Source { get; set; }
    public string MatchedArtist { get; set; }
    public string MatchedName { get; set; }
    public double Score { get; set; }
  }

  internal interface ICoverProvider
  {
    string Name { get; }

    /// <summary>Days a found URL stays cached before it is looked up again.</summary>
    int CacheDays { get; }

    Task<CoverMatch> FindAsync(CoverQuery query, CancellationToken ct);
  }

  internal static class CoverScoring
  {
    public const double MinNameScore = 0.82;
    public const double MinArtistScore = 0.72;

    /// <summary>Returns a score, or a negative number when the candidate is not acceptable.</summary>
    public static double Score(CoverQuery query, string candidateArtist, string candidateName)
    {
      var wanted = query.HasAlbum ? query.Album : query.Title;
      var nameScore = TextMatch.Similarity(TextMatch.Normalize(wanted), TextMatch.Normalize(candidateName));

      double artistScore;
      if (query.IsVarious)
      {
        // compilation: the candidate should also be a compilation, and the title must be a near exact match
        artistScore = TextMatch.IsVarious(candidateArtist) ? 1 : 0.75;
        if (nameScore < 0.95)
        {
          return -1;
        }
      }
      else
      {
        artistScore = Math.Max(
          TextMatch.ArtistSimilarity(query.SearchArtist, candidateArtist),
          TextMatch.ArtistSimilarity(query.Artist, candidateArtist));
      }

      if (nameScore < MinNameScore || artistScore < MinArtistScore)
      {
        return -1;
      }

      // tie-breakers: "In Rainbows" should beat "In Rainbows (Disk 2)" when the tag says "In Rainbows"
      var raw = (wanted ?? "").Trim();
      var candidate = (candidateName ?? "").Trim();
      var exactBonus = string.Equals(raw, candidate, StringComparison.OrdinalIgnoreCase) ? 0.05 : 0;
      var lengthPenalty = Math.Min(0.04, 0.001 * Math.Abs(candidate.Length - raw.Length));
      return (0.6 * nameScore) + (0.4 * artistScore) + exactBonus - lengthPenalty;
    }

    public static CoverMatch Best(IEnumerable<CoverMatch> candidates)
    {
      return candidates.Where(c => c != null && c.Score >= 0 && !string.IsNullOrEmpty(c.Url))
        .OrderByDescending(c => c.Score)
        .FirstOrDefault();
    }
  }

  /// <summary>Apple Music / iTunes Search API. No key, good coverage, 600px covers.</summary>
  internal sealed class ITunesProvider : ICoverProvider
  {
    public string Name => "iTunes";

    public int CacheDays => 60;

    public async Task<CoverMatch> FindAsync(CoverQuery query, CancellationToken ct)
    {
      var entity = query.HasAlbum ? "album" : "song";
      var term = (query.IsVarious ? "" : query.SearchArtist + " ") + (query.HasAlbum ? query.Album : query.Title);
      var url = $"https://itunes.apple.com/search?media=music&entity={entity}&limit=15&term={Uri.EscapeDataString(term.Trim())}";
      var json = await Http.GetJsonAsync(url, ct).ConfigureAwait(false);

      var candidates = Json.GetArray(json, "results").Select(r =>
      {
        var name = query.HasAlbum ? Json.GetString(r, "collectionName") : Json.GetString(r, "trackName");
        var artist = Json.GetString(r, "artistName");
        var art = Json.GetString(r, "artworkUrl100");
        if (string.IsNullOrEmpty(art) || name == null)
        {
          return null;
        }
        return new CoverMatch
        {
          Source = Name,
          MatchedArtist = artist,
          MatchedName = name,
          Url = art.Replace("100x100bb", "600x600bb"),
          Score = CoverScoring.Score(query, artist, name),
        };
      });
      return CoverScoring.Best(candidates);
    }
  }

  /// <summary>Deezer public search API. No key.</summary>
  internal sealed class DeezerProvider : ICoverProvider
  {
    public string Name => "Deezer";

    public int CacheDays => 60;

    public async Task<CoverMatch> FindAsync(CoverQuery query, CancellationToken ct)
    {
      string Quote(string s) => "\"" + (s ?? "").Replace("\"", " ") + "\"";

      string strict;
      string loose;
      if (query.HasAlbum)
      {
        strict = (query.IsVarious ? "" : "artist:" + Quote(query.SearchArtist) + " ") + "album:" + Quote(query.Album);
        loose = (query.IsVarious ? "" : query.SearchArtist + " ") + query.Album;
      }
      else
      {
        strict = "artist:" + Quote(query.Artist) + " track:" + Quote(query.Title);
        loose = query.Artist + " " + query.Title;
      }

      foreach (var q in new[] { strict, loose })
      {
        var endpoint = query.HasAlbum ? "album" : "track";
        var url = $"https://api.deezer.com/search/{endpoint}?limit=15&q={Uri.EscapeDataString(q.Trim())}";
        var json = await Http.GetJsonAsync(url, ct).ConfigureAwait(false);
        if (Json.Get(json, "error") != null)
        {
          throw new HttpRequestException("Deezer error: " + Json.GetString(json, "error", "message"));
        }

        var candidates = Json.GetArray(json, "data").Select(r =>
        {
          var name = Json.GetString(r, "title");
          var artist = Json.GetString(r, "artist", "name");
          var art = query.HasAlbum
            ? Json.GetString(r, "cover_big") ?? Json.GetString(r, "cover_xl")
            : Json.GetString(r, "album", "cover_big") ?? Json.GetString(r, "album", "cover_xl");
          if (string.IsNullOrEmpty(art) || name == null)
          {
            return null;
          }
          return new CoverMatch
          {
            Source = Name,
            MatchedArtist = artist,
            MatchedName = name,
            Url = art,
            Score = CoverScoring.Score(query, artist, name),
          };
        });
        var best = CoverScoring.Best(candidates);
        if (best != null)
        {
          return best;
        }
      }
      return null;
    }
  }

  /// <summary>MusicBrainz + Cover Art Archive. Best for obscure releases. Max 1 request/second.</summary>
  internal sealed class MusicBrainzProvider : ICoverProvider
  {
    private static readonly SemaphoreSlim RateGate = new SemaphoreSlim(1, 1);
    private static DateTime _lastRequest = DateTime.MinValue;

    public string Name => "MusicBrainz";

    public int CacheDays => 30;

    public async Task<CoverMatch> FindAsync(CoverQuery query, CancellationToken ct)
    {
      if (!query.HasAlbum)
      {
        return null;
      }

      string Phrase(string s) => "\"" + (s ?? "").Replace("\\", " ").Replace("\"", " ") + "\"";
      var lucene = "releasegroup:" + Phrase(query.Album) + (query.IsVarious ? "" : " AND artist:" + Phrase(query.SearchArtist));
      var url = $"https://musicbrainz.org/ws/2/release-group/?fmt=json&limit=8&query={Uri.EscapeDataString(lucene)}";

      object json;
      await RateGate.WaitAsync(ct).ConfigureAwait(false);
      try
      {
        var wait = TimeSpan.FromMilliseconds(1100) - (DateTime.UtcNow - _lastRequest);
        if (wait > TimeSpan.Zero)
        {
          await Task.Delay(wait, ct).ConfigureAwait(false);
        }
        _lastRequest = DateTime.UtcNow;
        json = await Http.GetJsonAsync(url, ct).ConfigureAwait(false);
      }
      finally
      {
        RateGate.Release();
      }

      var candidates = Json.GetArray(json, "release-groups").Select(r =>
      {
        var credit = string.Concat(Json.GetArray(r, "artist-credit")
          .Select(c => (Json.GetString(c, "name") ?? "") + (Json.GetString(c, "joinphrase") ?? "")));
        var name = Json.GetString(r, "title");
        var id = Json.GetString(r, "id");
        if (id == null || name == null)
        {
          return null;
        }
        return new CoverMatch
        {
          Source = Name,
          MatchedArtist = credit,
          MatchedName = name,
          Url = id, // resolved to an image URL below
          Score = CoverScoring.Score(query, credit, name),
        };
      }).Where(c => c != null && c.Score >= 0).OrderByDescending(c => c.Score).Take(3).ToList();

      foreach (var candidate in candidates)
      {
        var image = await ResolveCoverArtArchive(candidate.Url, ct).ConfigureAwait(false);
        if (image != null)
        {
          candidate.Url = image;
          return candidate;
        }
      }
      return null;
    }

    private static async Task<string> ResolveCoverArtArchive(string releaseGroupId, CancellationToken ct)
    {
      var url = $"https://coverartarchive.org/release-group/{releaseGroupId}/front-500";
      using (var request = new HttpRequestMessage(HttpMethod.Get, url))
      using (var response = await Http.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
      {
        if (!response.IsSuccessStatusCode)
        {
          return null;
        }
        // follow the redirect chain to the actual image file so Discord gets a direct link
        var final = response.RequestMessage?.RequestUri?.AbsoluteUri;
        return final != null && final.Length <= 250 ? final : url;
      }
    }
  }
}
