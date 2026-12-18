namespace MusicBeePlugin.Covers
{
  using MusicBeePlugin.Util;
  using System;
  using System.Collections.Concurrent;
  using System.Collections.Generic;
  using System.Threading;
  using System.Threading.Tasks;

  internal enum CoverSource
  {
    /// <summary>Search iTunes / Deezer / MusicBrainz first, upload the file's own artwork if nothing matches.</summary>
    OnlineThenUpload = 0,
    /// <summary>Always upload the artwork MusicBee shows.</summary>
    UploadOnly = 1,
    /// <summary>Only use online lookups, never upload anything.</summary>
    OnlineOnly = 2,
    /// <summary>No covers, just the logo.</summary>
    Off = 3,
  }

  internal enum UploadHostKind
  {
    Catbox = 0,
    Litterbox = 1,
  }

  internal sealed class CoverResult
  {
    public CoverResult(string url, string source)
    {
      Url = url;
      Source = source;
    }

    public string Url { get; }
    public string Source { get; }
  }

  /// <summary>
  /// Finds a public https URL for the playing album's cover. Discord fetches the image itself
  /// from that URL, so nothing has to be registered as an app asset.
  /// </summary>
  internal sealed class CoverArtResolver
  {
    private static readonly TimeSpan NotFoundLifetime = TimeSpan.FromDays(3);
    private static readonly TimeSpan FailureCooldown = TimeSpan.FromMinutes(5);

    private readonly CoverCache _cache;
    private readonly List<ICoverProvider> _providers = new List<ICoverProvider> { new ITunesProvider(), new DeezerProvider(), new MusicBrainzProvider() };
    private readonly IImageHost _catbox = new CatboxHost();
    private readonly IImageHost _litterbox = new LitterboxHost();
    private readonly ConcurrentDictionary<string, Task<CoverResult>> _inflight = new ConcurrentDictionary<string, Task<CoverResult>>();
    private readonly ConcurrentDictionary<string, DateTime> _recentFailures = new ConcurrentDictionary<string, DateTime>();

    public CoverArtResolver(string cachePath)
    {
      _cache = new CoverCache(cachePath);
    }

    public CoverSource Mode { get; set; } = CoverSource.OnlineThenUpload;

    public UploadHostKind HostKind { get; set; } = UploadHostKind.Catbox;

    public int CachedCount => _cache.Count;

    private IImageHost Host => HostKind == UploadHostKind.Litterbox ? _litterbox : _catbox;

    private bool UsesLookup => Mode == CoverSource.OnlineThenUpload || Mode == CoverSource.OnlineOnly;

    private bool UsesUpload => Mode == CoverSource.OnlineThenUpload || Mode == CoverSource.UploadOnly;

    /// <summary>True if resolving might need the file's own artwork (so the caller should pass it in).</summary>
    public bool NeedsArtwork => UsesUpload;

    private static string LookupKey(CoverQuery q) => "lookup|" + q.Key;

    private string UploadKey(CoverQuery q) => "upload|" + Host.Name + "|" + q.Key;

    private string HashKey(string hash) => "hash|" + Host.Name + "|" + hash;

    /// <summary>
    /// Answers from the cache only. Returns true when the answer is final (result may be null,
    /// meaning "use the logo"); false when a network lookup / upload is needed.
    /// </summary>
    public bool TryGetCached(CoverQuery query, out CoverResult result)
    {
      result = null;
      if (Mode == CoverSource.Off)
      {
        return true;
      }

      CoverCache.Entry entry;
      if (UsesLookup)
      {
        if (_cache.TryGet(LookupKey(query), out entry))
        {
          if (entry.Found)
          {
            result = new CoverResult(entry.Url, entry.Source + " (cached)");
            return true;
          }
          if (!UsesUpload)
          {
            return true; // nothing found online and uploads are disabled
          }
        }
        else if (query.IsSearchable)
        {
          return false;
        }
        else if (!UsesUpload)
        {
          return true;
        }
      }

      // upload path
      if (_cache.TryGet(UploadKey(query), out entry) && entry.Found)
      {
        result = new CoverResult(entry.Url, entry.Source + " (cached)");
        return true;
      }
      return false;
    }

    public Task<CoverResult> ResolveAsync(CoverQuery query, string artworkBase64)
    {
      if (Mode == CoverSource.Off)
      {
        return Task.FromResult<CoverResult>(null);
      }

      var key = Mode + "|" + query.Key;
      if (_recentFailures.TryGetValue(key, out var failedAt) && DateTime.UtcNow - failedAt < FailureCooldown)
      {
        return Task.FromResult<CoverResult>(null);
      }

      return _inflight.GetOrAdd(key, _ =>
      {
        var task = Task.Run(() => ResolveCore(query, artworkBase64, key));
        task.ContinueWith(t => _inflight.TryRemove(key, out var __), TaskScheduler.Default);
        return task;
      });
    }

    private async Task<CoverResult> ResolveCore(CoverQuery query, string artworkBase64, string failureKey)
    {
      using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(45)))
      {
        var hadErrors = false;

        if (UsesLookup && query.IsSearchable)
        {
          if (_cache.TryGet(LookupKey(query), out var cached))
          {
            if (cached.Found)
            {
              return new CoverResult(cached.Url, cached.Source + " (cached)");
            }
          }
          else
          {
            foreach (var provider in _providers)
            {
              try
              {
                var match = await provider.FindAsync(query, cts.Token).ConfigureAwait(false);
                if (match != null)
                {
                  _cache.Set(LookupKey(query), match.Url, provider.Name, TimeSpan.FromDays(provider.CacheDays));
                  Log.Info($"Cover for \"{query}\" found on {provider.Name}: \"{match.MatchedArtist} - {match.MatchedName}\" (score {match.Score:0.00})");
                  return new CoverResult(match.Url, provider.Name);
                }
                Log.Debug($"{provider.Name}: no good match for \"{query}\"");
              }
              catch (Exception ex)
              {
                hadErrors = true;
                Log.Warn($"{provider.Name} lookup failed for \"{query}\": {ex.Message}");
              }
            }

            if (!hadErrors)
            {
              _cache.Set(LookupKey(query), "", "not found", NotFoundLifetime);
              Log.Info($"No online cover found for \"{query}\"");
            }
          }
        }

        if (UsesUpload)
        {
          var bytes = ArtworkImage.Decode(artworkBase64);
          if (bytes == null)
          {
            Log.Info($"No artwork in MusicBee for \"{query}\", using the logo");
          }
          else
          {
            try
            {
              var hash = ArtworkImage.Hash(bytes);
              if (_cache.TryGet(HashKey(hash), out var byHash) && byHash.Found)
              {
                _cache.Set(UploadKey(query), byHash.Url, byHash.Source, byHash.ExpiresUtc - DateTime.UtcNow);
                return new CoverResult(byHash.Url, byHash.Source + " (cached)");
              }

              var host = Host;
              var jpeg = ArtworkImage.ToJpeg(bytes);
              var url = await host.UploadAsync(jpeg, cts.Token).ConfigureAwait(false);
              _cache.Set(HashKey(hash), url, host.Name, host.LinkLifetime);
              _cache.Set(UploadKey(query), url, host.Name, host.LinkLifetime);
              Log.Info($"Uploaded artwork for \"{query}\" to {host.Name} ({jpeg.Length / 1024} KB): {url}");
              return new CoverResult(url, host.Name);
            }
            catch (Exception ex)
            {
              hadErrors = true;
              Log.Warn($"Artwork upload failed for \"{query}\": {ex.Message}");
            }
          }
        }

        if (hadErrors)
        {
          _recentFailures[failureKey] = DateTime.UtcNow;
        }
        return null;
      }
    }

    /// <summary>Forgets everything cached for this album so it is looked up / uploaded again.</summary>
    public int Forget(CoverQuery query, string artworkBase64)
    {
      _recentFailures.Clear();
      var bytes = ArtworkImage.Decode(artworkBase64);
      var hash = bytes == null ? null : ArtworkImage.Hash(bytes);
      return _cache.RemoveWhere(k => k.EndsWith("|" + query.Key, StringComparison.Ordinal)
        || (hash != null && k.StartsWith("hash|", StringComparison.Ordinal) && k.EndsWith("|" + hash, StringComparison.Ordinal)));
    }

    public void ClearCache()
    {
      _recentFailures.Clear();
      _cache.Clear();
    }

    public void Save() => _cache.Save();
  }
}
