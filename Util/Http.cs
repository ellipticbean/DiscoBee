namespace MusicBeePlugin.Util
{
  using System;
  using System.Net;
  using System.Net.Http;
  using System.Threading;
  using System.Threading.Tasks;

  internal static class Http
  {
    public const string UserAgent = "DiscoBee/1.0 (MusicBee Discord presence plugin)";

    private static readonly Lazy<HttpClient> LazyClient = new Lazy<HttpClient>(Create, LazyThreadSafetyMode.ExecutionAndPublication);

    public static HttpClient Client => LazyClient.Value;

    private static HttpClient Create()
    {
      try
      {
        // MusicBee can run with an old default protocol list; the lookup and upload services need TLS 1.2.
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
      }
      catch (NotSupportedException)
      {
        // ignored
      }

      var handler = new HttpClientHandler
      {
        AllowAutoRedirect = true,
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
      };
      var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
      client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", UserAgent);
      client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
      return client;
    }

    /// <summary>Test hook: when set, GetJsonAsync answers from this instead of the network.</summary>
    internal static Func<string, string> FakeResponder { get; set; }

    public static async Task<object> GetJsonAsync(string url, CancellationToken ct)
    {
      var fake = FakeResponder;
      if (fake != null)
      {
        return Json.Parse(fake(url));
      }

      using (var response = await Client.GetAsync(url, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false))
      {
        if (!response.IsSuccessStatusCode)
        {
          throw new HttpRequestException($"HTTP {(int)response.StatusCode} from {new Uri(url).Host}");
        }
        var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        return Json.Parse(body);
      }
    }
  }
}
