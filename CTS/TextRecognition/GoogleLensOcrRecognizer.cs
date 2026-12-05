using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CircleToSearch.Search;

namespace CircleToSearch.TextRecognition;

// The client must not follow redirects or keep cookies: the upload redirect carries the session ids,
// and its cookies are passed on by hand so one recognition never sees another's session.
public sealed class GoogleLensOcrRecognizer(HttpClient http, PluginLog? log = null) : IOcrRecognizer
{
    private const int MaxLongSidePx = 3840;
    private const int StandardJpegQuality = 90;
    private const int HighResolutionJpegQuality = 80;
    private const long HighResolutionPixelThreshold = 6_000_000;
    private const int MaxResponseBytes = 4 * 1024 * 1024;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(20);
    private const string UserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/142.0.0.0 Safari/537.36";

    public async Task<OcrRecognitionOutcome> RecognizeAsync(
        BitmapSource source,
        string? requestedLanguageTag,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(RequestTimeout);
        try
        {
            var pixelSize = new System.Drawing.Size(source.PixelWidth, source.PixelHeight);
            var jpeg = await Task.Run(() => Encode(source), timeout.Token).ConfigureAwait(false);
            var (session, cookies) = await UploadAsync(jpeg, timeout.Token).ConfigureAwait(false);
            var body = await ReadMetadataAsync(session, cookies, timeout.Token).ConfigureAwait(false);
            var document = GoogleLensOcrProtocol.ReadDocument(body, pixelSize, requestedLanguageTag);
            return document is null ? OcrRecognitionOutcome.NoText() : OcrRecognitionOutcome.Success(document);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return OcrRecognitionOutcome.Canceled();
        }
        catch (Exception exception) when (exception is OperationCanceledException or HttpRequestException
            or IOException or InvalidDataException or JsonException or InvalidOperationException or FormatException
            or NotSupportedException)
        {
            log?.Warn(nameof(GoogleLensOcrRecognizer),
                $"Google Lens text recognition failed: {exception.GetType().Name}: {exception.Message}");
            return OcrRecognitionOutcome.Failed();
        }
    }

    private async Task<(GoogleLensOcrSession Session, string? Cookies)> UploadAsync(byte[] jpeg, CancellationToken cancellation)
    {
        var boundary = $"----CircleToSearch{Guid.NewGuid():N}";
        using var body = GoogleLensBrowserOperation.CreateLensUploadBody(jpeg, ImageUploadName.Create(), boundary);
        using var request = new HttpRequestMessage(HttpMethod.Post, GoogleLensOcrProtocol.UploadUri)
        {
            Content = new StreamContent(body),
        };
        request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse($"multipart/form-data; boundary={boundary}");
        request.Headers.UserAgent.ParseAdd(UserAgent);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation)
            .ConfigureAwait(false);
        if ((int)response.StatusCode is < 300 or >= 400)
            throw new InvalidDataException($"Lens upload returned {(int)response.StatusCode} instead of a redirect.");
        var cookies = response.Headers.TryGetValues("Set-Cookie", out var values)
            ? string.Join("; ", values.Select(value => value.Split(';', 2)[0].Trim()).Where(value => value.Contains('=')))
            : null;
        return (GoogleLensOcrProtocol.ReadSession(response.Headers.Location), cookies);
    }

    private async Task<string> ReadMetadataAsync(GoogleLensOcrSession session, string? cookies, CancellationToken cancellation)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, GoogleLensOcrProtocol.MetadataUri(session));
        request.Headers.UserAgent.ParseAdd(UserAgent);
        if (!string.IsNullOrEmpty(cookies)) request.Headers.TryAddWithoutValidation("Cookie", cookies);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > MaxResponseBytes)
            throw new InvalidDataException("Lens text response is too large.");
        await using var stream = await response.Content.ReadAsStreamAsync(cancellation).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[16384];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellation).ConfigureAwait(false)) != 0)
        {
            if (buffer.Length + read > MaxResponseBytes) throw new InvalidDataException("Lens text response is too large.");
            buffer.Write(chunk, 0, read);
        }
        return System.Text.Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    internal static int SelectJpegQuality(int width, int height) =>
        (long)width * height >= HighResolutionPixelThreshold ? HighResolutionJpegQuality : StandardJpegQuality;

    internal static byte[] Encode(BitmapSource source)
    {
        BitmapSource image = source;
        var longSide = Math.Max(source.PixelWidth, source.PixelHeight);
        if (longSide > MaxLongSidePx)
        {
            var scale = (double)MaxLongSidePx / longSide;
            image = new TransformedBitmap(source, new ScaleTransform(scale, scale));
        }
        if (image.Format != PixelFormats.Bgr24 && image.Format != PixelFormats.Bgr32)
            image = new FormatConvertedBitmap(image, PixelFormats.Bgr24, null, 0);
        var encoder = new JpegBitmapEncoder { QualityLevel = SelectJpegQuality(image.PixelWidth, image.PixelHeight) };
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var output = new MemoryStream();
        encoder.Save(output);
        return output.ToArray();
    }
}
