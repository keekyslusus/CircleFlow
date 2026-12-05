using System.IO;
using System.Net.Http;
using System.Windows.Media.Imaging;
using CircleToSearch.Capture;

namespace CircleToSearch.Translation;

internal interface IImageTranslationProvider
{
    Task<BitmapSource> TranslateAsync(BitmapSource source, string target, CancellationToken cancellation);
}

internal interface IImageTranslationSigner
{
    Task<ImageTranslationSignature> SignAsync(string request, string target, CancellationToken cancellation);
}

internal sealed class GoogleImageTranslationProvider(HttpClient http, IImageTranslationSigner signer,
    TranslationMemoryProfiler? profiler = null) : IImageTranslationProvider
{
    private const int MaxLongSidePx = 4096;
    // Google's endpoint downscales responses above ~2 MP (1884x1060) and renders small UI text poorly at 1x,
    // so smaller crops are pre-upscaled within that budget for cleaner text rendering and color accuracy.
    private const long MaxPreUpscalePixels = 1_900_000;
    private const double MaxPreUpscaleFactor = 2.5;

    public async Task<BitmapSource> TranslateAsync(BitmapSource source, string target, CancellationToken cancellation)
    {
        var scope = Guid.NewGuid().ToString("N");
        profiler?.Mark("translation_start", scope);
        try
        {
            var png = await Task.Run(() => Encode(source), cancellation).ConfigureAwait(false);
            var requestBody = GoogleImageTranslationProtocol.CreateRequest(png, target);
            profiler?.Mark("request_encoded", scope);
            var signature = await signer.SignAsync(requestBody, target, cancellation).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();
            profiler?.Mark("signature_ready", scope);
            using var request = new HttpRequestMessage(HttpMethod.Post, GoogleImageTranslationProtocol.Endpoint);
            request.Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["f.req"] = requestBody });
            request.Headers.TryAddWithoutValidation("User-Agent", signature.UserAgent);
            request.Headers.TryAddWithoutValidation("X-Goog-BatchExecute-Bgr", signature.Header);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var body = await GoogleImageTranslationProtocol.ReadBoundedAsync(response.Content,
                GoogleImageTranslationProtocol.MaxResponseBytes, cancellation).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();
            profiler?.Mark("response_received", scope);
            var result = GoogleImageTranslationProtocol.ReadResponse(body);
            profiler?.Mark("image_decoded", scope);
            return result;
        }
        finally { profiler?.Mark("translation_end", scope); }
    }

    internal static (int Width, int Height) CalculateEncodeSize(int width, int height)
    {
        var longSide = Math.Max(width, height);
        if (longSide > MaxLongSidePx)
        {
            var downscale = (double)MaxLongSidePx / longSide;
            return (Math.Max(1, (int)Math.Round(width * downscale)), Math.Max(1, (int)Math.Round(height * downscale)));
        }
        var pixels = (long)width * height;
        if (pixels <= 0 || pixels >= MaxPreUpscalePixels) return (width, height);
        var scale = Math.Min(
            MaxPreUpscaleFactor,
            Math.Min(Math.Sqrt((double)MaxPreUpscalePixels / pixels), (double)MaxLongSidePx / longSide));
        if (scale <= 1.01) return (width, height);
        return (
            Math.Clamp((int)Math.Round(width * scale), 1, MaxLongSidePx),
            Math.Clamp((int)Math.Round(height * scale), 1, MaxLongSidePx));
    }

    internal static byte[] Encode(BitmapSource source)
    {
        var (width, height) = CalculateEncodeSize(source.PixelWidth, source.PixelHeight);
        var image = VisibleImage.ResizeBicubic(source, width, height);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        if (stream.Length > 24 * 1024 * 1024) throw new InvalidDataException("Screenshot exceeds the translation limit.");
        return stream.ToArray();
    }
}
