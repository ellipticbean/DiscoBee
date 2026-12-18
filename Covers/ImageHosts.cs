namespace MusicBeePlugin.Covers
{
  using MusicBeePlugin.Util;
  using System;
  using System.Drawing;
  using System.Drawing.Drawing2D;
  using System.Drawing.Imaging;
  using System.IO;
  using System.Linq;
  using System.Net.Http;
  using System.Net.Http.Headers;
  using System.Security.Cryptography;
  using System.Threading;
  using System.Threading.Tasks;

  internal interface IImageHost
  {
    string Name { get; }

    /// <summary>How long an uploaded link stays valid (used as cache lifetime).</summary>
    TimeSpan LinkLifetime { get; }

    Task<string> UploadAsync(byte[] jpeg, CancellationToken ct);
  }

  /// <summary>catbox.moe: free, anonymous, permanent file hosting.</summary>
  internal sealed class CatboxHost : IImageHost
  {
    public string Name => "Catbox";

    public TimeSpan LinkLifetime => TimeSpan.FromDays(365);

    public Task<string> UploadAsync(byte[] jpeg, CancellationToken ct)
    {
      return CatboxUpload.Post("https://catbox.moe/user/api.php", jpeg, null, ct);
    }
  }

  /// <summary>litterbox.catbox.moe: same service, files are deleted after 72 hours.</summary>
  internal sealed class LitterboxHost : IImageHost
  {
    public string Name => "Litterbox";

    public TimeSpan LinkLifetime => TimeSpan.FromHours(70);

    public Task<string> UploadAsync(byte[] jpeg, CancellationToken ct)
    {
      return CatboxUpload.Post("https://litterbox.catbox.moe/resources/internals/api.php", jpeg, "72h", ct);
    }
  }

  internal static class CatboxUpload
  {
    public static async Task<string> Post(string endpoint, byte[] jpeg, string time, CancellationToken ct)
    {
      using (var form = new MultipartFormDataContent())
      {
        form.Add(new StringContent("fileupload"), "reqtype");
        if (time != null)
        {
          form.Add(new StringContent(time), "time");
        }
        var file = new ByteArrayContent(jpeg);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(file, "fileToUpload", "cover.jpg");

        using (var response = await Http.Client.PostAsync(endpoint, form, ct).ConfigureAwait(false))
        {
          var body = (await response.Content.ReadAsStringAsync().ConfigureAwait(false) ?? "").Trim();
          if (!response.IsSuccessStatusCode || !body.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
          {
            throw new HttpRequestException($"Upload failed (HTTP {(int)response.StatusCode}): {Truncate(body, 120)}");
          }
          return body;
        }
      }
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s.Substring(0, max) + "...";
  }

  /// <summary>Turns MusicBee's artwork (base64) into a small JPEG and a stable hash.</summary>
  internal static class ArtworkImage
  {
    public const int MaxSize = 512;

    public static string Hash(byte[] data)
    {
      using (var md5 = MD5.Create())
      {
        return string.Concat(md5.ComputeHash(data).Select(b => b.ToString("x2")));
      }
    }

    public static byte[] Decode(string base64)
    {
      if (string.IsNullOrWhiteSpace(base64))
      {
        return null;
      }
      try
      {
        return Convert.FromBase64String(base64);
      }
      catch (FormatException)
      {
        return null;
      }
    }

    /// <summary>Scales down to MaxSize (keeping aspect ratio) and encodes as JPEG.</summary>
    public static byte[] ToJpeg(byte[] imageData)
    {
      using (var input = new MemoryStream(imageData))
      using (var source = Image.FromStream(input, true, true))
      {
        var ratio = Math.Min(1.0, Math.Min((double)MaxSize / source.Width, (double)MaxSize / source.Height));
        var width = Math.Max(1, (int)Math.Round(source.Width * ratio));
        var height = Math.Max(1, (int)Math.Round(source.Height * ratio));

        using (var target = new Bitmap(width, height, PixelFormat.Format24bppRgb))
        {
          using (var g = Graphics.FromImage(target))
          {
            g.Clear(Color.Black);
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using (var attributes = new ImageAttributes())
            {
              attributes.SetWrapMode(WrapMode.TileFlipXY);
              g.DrawImage(source, new Rectangle(0, 0, width, height), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel, attributes);
            }
          }

          var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
          using (var parameters = new EncoderParameters(1))
          using (var output = new MemoryStream())
          {
            parameters.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 90L);
            target.Save(output, codec, parameters);
            return output.ToArray();
          }
        }
      }
    }
  }
}
