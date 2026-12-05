using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CircleToSearch.TextRecognition;
using Xunit;

namespace CircleToSearch.Tests;

public sealed class GoogleLensOcrTests
{
    private const string UploadLocation =
        "https://www.google.com/search?vsrid=CIiC%2Bx&vsint=CAI&udm=26&gsessionid=xRLn-uPD&hl=en";

    [Fact]
    public void Reads_lines_words_and_language_from_rotated_text()
    {
        var document = GoogleLensOcrProtocol.ReadDocument(Fixture("lens-ocr-rotated.json"), new Size(800, 420), "en-US");

        Assert.NotNull(document);
        Assert.Equal("ru", document.LanguageTag);
        Assert.Equal(["SUMMER SALE", "Up to 50% off", "Скидки до конца недели"],
            document.Lines.Select(line => line.Text));
        Assert.Equal(Enumerable.Range(0, document.Words.Count), document.Words.Select(word => word.ReadingOrder));
        var headline = document.Lines[0].BoundsPx;
        // The headline is tilted, so its upright bounds are much taller than one text line.
        Assert.InRange(headline.Height, 90, 130);
        Assert.InRange(headline.Left, 60, 90);
    }

    [Fact]
    public void Joins_words_without_spaces_where_the_script_has_none()
    {
        var document = GoogleLensOcrProtocol.ReadDocument(Fixture("lens-ocr-japanese.json"), new Size(700, 230), null);

        Assert.NotNull(document);
        Assert.Equal("ja", document.LanguageTag);
        Assert.Equal(["東京都の天気は晴れです。", "明日の会議は午後三時からです。", "設定を保存しました"],
            document.Lines.Select(line => line.Text));
        var first = document.Lines[0].Words;
        Assert.Equal("東京都の天気は晴れです。",
            TextSelectionRange.Create(document, first[0], first[^1]).Text);
    }

    [Fact]
    public void Image_without_text_has_no_document()
    {
        Assert.Null(GoogleLensOcrProtocol.ReadDocument(Fixture("lens-ocr-no-text.json"), new Size(400, 300), null));
    }

    [Fact]
    public void Unexpected_response_shape_is_rejected()
    {
        Assert.Throws<InvalidDataException>(() =>
            GoogleLensOcrProtocol.ReadDocument(")]}'\n[[\"other\"]]", new Size(10, 10), null));
        Assert.Throws<InvalidDataException>(() =>
            GoogleLensOcrProtocol.ReadDocument("<html></html>", new Size(10, 10), null));
    }

    [Fact]
    public void Reads_all_text_groups_and_zero_null_coordinates()
    {
        var payload = ")]}'\n" + JsonSerializer.Serialize(new object[]
        {
            new object[]
            {
                "fetch_query_formulation_metadata_response",
                Array.Empty<object>(),
                new object[]
                {
                    new object[]
                    {
                        new object[]
                        {
                            new object[]
                            {
                                Array.Empty<object>(),
                                new object[]
                                {
                                    new object[]
                                    {
                                        new object[]
                                        {
                                            new object?[] { new[] { 1 }, "First", " ", new object[] { new object?[] { null, 0.2, 0.4, 0.2, null, 1 } } },
                                        },
                                    },
                                },
                            },
                        },
                        new object[]
                        {
                            new object[]
                            {
                                Array.Empty<object>(),
                                new object[]
                                {
                                    new object[]
                                    {
                                        new object[]
                                        {
                                            new object?[] { new[] { 2 }, "Second", "", new object[] { new object?[] { 0.5, 0.8, 0.4, 0.2, 0, 1 } } },
                                        },
                                    },
                                },
                            },
                        },
                    },
                    "en",
                },
            },
        });

        var document = GoogleLensOcrProtocol.ReadDocument(payload, new Size(200, 100), null);

        Assert.NotNull(document);
        Assert.Equal(["First", "Second"], document.Lines.Select(line => line.Text));
        Assert.Equal(Rectangle.FromLTRB(0, 10, 40, 30), document.Lines[0].Words[0].BoundsPx);
    }

    [Fact]
    public async Task Stream_io_failure_falls_back_to_secondary_recognizer()
    {
        var document = new OcrDocument("en", new Size(20, 20), [
            new OcrLine(0, 0, new Rectangle(0, 0, 5, 5), [new OcrWord(0, 0, 0, "ok", new Rectangle(0, 0, 5, 5))])]);
        using var http = new HttpClient(new Handler(request =>
        {
            if (request.Method == HttpMethod.Post)
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                redirect.Headers.Location = new Uri(UploadLocation);
                return redirect;
            }
            throw new HttpIOException(HttpRequestError.ResponseEnded, "connection reset");
        }));
        var secondary = new Recognizer(OcrRecognitionOutcome.Success(document));
        var fallback = new FallbackOcrRecognizer(new GoogleLensOcrRecognizer(http), secondary);

        var outcome = await fallback.RecognizeAsync(Source(20, 20), "en-US", CancellationToken.None);

        Assert.Equal(OcrRecognitionStatus.Success, outcome.Status);
        Assert.Equal(1, secondary.Calls);
    }

    [Fact]
    public void Rotated_box_becomes_its_upright_bounds()
    {
        using var box = JsonDocument.Parse(FormattableString.Invariant($"[0.5, 0.5, 0.5, 0.1, {Math.PI / 2}, 1]"));

        Assert.Equal(Rectangle.FromLTRB(95, 0, 105, 100),
            GoogleLensOcrProtocol.ReadBounds(box.RootElement, new Size(200, 100)));
    }

    [Fact]
    public void Session_comes_from_the_upload_redirect()
    {
        var session = GoogleLensOcrProtocol.ReadSession(new Uri(UploadLocation));

        Assert.Equal(new GoogleLensOcrSession("CIiC+x", "xRLn-uPD"), session);
        Assert.Equal("https://lens.google.com/qfmetadata?vsrid=CIiC%2Bx&gsessionid=xRLn-uPD&s=26",
            GoogleLensOcrProtocol.MetadataUri(session).AbsoluteUri);
        Assert.Equal("abc", GoogleLensOcrProtocol.ReadSession(
            new Uri("/search?vsrid=abc&gsessionid=def", UriKind.Relative)).VisualSearchId);
        Assert.Throws<InvalidDataException>(() =>
            GoogleLensOcrProtocol.ReadSession(new Uri("https://www.google.com/search?q=x")));
        Assert.Throws<InvalidDataException>(() => GoogleLensOcrProtocol.ReadSession(null));
    }

    [Fact]
    public async Task Recognizer_uploads_the_image_and_reads_text_with_the_upload_cookies()
    {
        var requests = new List<HttpRequestMessage>();
        using var http = new HttpClient(new Handler(request =>
        {
            requests.Add(request);
            if (request.Method == HttpMethod.Post)
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                redirect.Headers.Location = new Uri(UploadLocation);
                redirect.Headers.TryAddWithoutValidation("Set-Cookie",
                    "NID=511=abc; expires=Sat, 05-Jun-2027 08:00:00 GMT; path=/; domain=.google.com; HttpOnly");
                return redirect;
            }
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(Fixture("lens-ocr-rotated.json")),
            };
        }));

        var outcome = await new GoogleLensOcrRecognizer(http).RecognizeAsync(Source(800, 420), "en-US", CancellationToken.None);

        Assert.Equal(OcrRecognitionStatus.Success, outcome.Status);
        Assert.Equal(3, outcome.Document!.Lines.Count);
        Assert.Equal(new Size(800, 420), outcome.Document.PixelSize);
        Assert.Equal(2, requests.Count);
        Assert.Equal(GoogleLensOcrProtocol.UploadUri, requests[0].RequestUri);
        Assert.Equal("multipart/form-data", requests[0].Content!.Headers.ContentType!.MediaType);
        Assert.Equal("https://lens.google.com/qfmetadata?vsrid=CIiC%2Bx&gsessionid=xRLn-uPD&s=26",
            requests[1].RequestUri!.AbsoluteUri);
        Assert.Equal("NID=511=abc", Assert.Single(requests[1].Headers.GetValues("Cookie")));
    }

    [Fact]
    public async Task Recognizer_fails_when_lens_does_not_redirect()
    {
        using var http = new HttpClient(new Handler(_ => new HttpResponseMessage(HttpStatusCode.OK)));

        var outcome = await new GoogleLensOcrRecognizer(http).RecognizeAsync(Source(20, 20), null, CancellationToken.None);

        Assert.Equal(OcrRecognitionStatus.Failed, outcome.Status);
    }

    [Fact]
    public async Task Recognizer_reports_cancellation_requested_by_the_caller()
    {
        using var cancellation = new CancellationTokenSource();
        using var http = new HttpClient(new Handler(_ =>
        {
            cancellation.Cancel();
            cancellation.Token.ThrowIfCancellationRequested();
            return new HttpResponseMessage(HttpStatusCode.OK);
        }));

        var outcome = await new GoogleLensOcrRecognizer(http).RecognizeAsync(Source(20, 20), null, cancellation.Token);

        Assert.Equal(OcrRecognitionStatus.Canceled, outcome.Status);
    }

    [Fact]
    public void Large_screens_are_encoded_within_the_upload_limit()
    {
        using var stream = new MemoryStream(GoogleLensOcrRecognizer.Encode(Source(4000, 1000)));
        var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];

        Assert.Equal(3840, frame.PixelWidth);
        Assert.Equal(960, frame.PixelHeight);
    }

    [Theory]
    [InlineData(1920, 1080, 90)]
    [InlineData(2560, 1440, 90)]
    [InlineData(3440, 1440, 90)]
    [InlineData(3840, 2160, 80)]
    [InlineData(2160, 3840, 80)]
    public void High_resolution_screens_use_lower_jpeg_quality(int width, int height, int expectedQuality)
    {
        Assert.Equal(expectedQuality, GoogleLensOcrRecognizer.SelectJpegQuality(width, height));
    }

    [Theory]
    [InlineData(OcrRecognitionStatus.Failed, true)]
    [InlineData(OcrRecognitionStatus.PlatformUnavailable, true)]
    [InlineData(OcrRecognitionStatus.Success, false)]
    [InlineData(OcrRecognitionStatus.NoText, false)]
    [InlineData(OcrRecognitionStatus.Canceled, false)]
    public async Task Fallback_recognizer_answers_only_when_the_primary_cannot(OcrRecognitionStatus primary, bool fallsBack)
    {
        var document = new OcrDocument("en", new Size(10, 10), [
            new OcrLine(0, 0, new Rectangle(0, 0, 5, 5), [new OcrWord(0, 0, 0, "x", new Rectangle(0, 0, 5, 5))])]);
        var first = new Recognizer(primary switch
        {
            OcrRecognitionStatus.Success => OcrRecognitionOutcome.Success(document),
            OcrRecognitionStatus.NoText => OcrRecognitionOutcome.NoText(),
            OcrRecognitionStatus.Canceled => OcrRecognitionOutcome.Canceled(),
            OcrRecognitionStatus.PlatformUnavailable => OcrRecognitionOutcome.PlatformUnavailable(),
            _ => OcrRecognitionOutcome.Failed(),
        });
        var second = new Recognizer(OcrRecognitionOutcome.Success(document));

        var outcome = await new FallbackOcrRecognizer(first, second).RecognizeAsync(Source(10, 10), "en-US", CancellationToken.None);

        Assert.Equal(fallsBack ? 1 : 0, second.Calls);
        Assert.Equal(fallsBack ? OcrRecognitionStatus.Success : primary, outcome.Status);
    }

    [SkippableFact]
    [Trait("Category", "Live")]
    public async Task Google_lens_reads_mixed_language_text()
    {
        TestSwitches.Require("CTS_LIVE");
        using var http = new HttpClient(new SocketsHttpHandler
        {
            UseCookies = false,
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All,
        });

        var outcome = await new GoogleLensOcrRecognizer(http).RecognizeAsync(
            TextImage("The quick brown fox jumps over the lazy dog", "Съешь же ещё этих мягких булок"),
            null, CancellationToken.None);

        Assert.Equal(OcrRecognitionStatus.Success, outcome.Status);
        var lines = outcome.Document!.Lines.Select(line => line.Text).ToArray();
        Assert.Contains("The quick brown fox jumps over the lazy dog", lines);
        Assert.Contains("Съешь же ещё этих мягких булок", lines);
    }

    private static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(TestOutputPaths.RepoDirectory, "tests", "CircleToSearch.Tests", "Fixtures", name));

    private static BitmapSource Source(int width, int height)
    {
        var stride = width * 4;
        var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, new byte[stride * height], stride);
        source.Freeze();
        return source;
    }

    private static BitmapSource TextImage(params string[] lines)
    {
        using var bitmap = new Bitmap(900, 60 + lines.Length * 50);
        using (var graphics = Graphics.FromImage(bitmap))
        using (var font = new Font("Arial", 24))
        {
            graphics.Clear(System.Drawing.Color.White);
            for (var index = 0; index < lines.Length; index++)
                graphics.DrawString(lines[index], font, System.Drawing.Brushes.Black, 20, 25 + index * 50);
        }
        using var png = new MemoryStream();
        bitmap.Save(png, ImageFormat.Png);
        png.Position = 0;
        var frame = BitmapFrame.Create(png, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        frame.Freeze();
        return frame;
    }

    private sealed class Recognizer(OcrRecognitionOutcome outcome) : IOcrRecognizer
    {
        internal int Calls { get; private set; }

        public Task<OcrRecognitionOutcome> RecognizeAsync(BitmapSource source, string? requestedLanguageTag,
            CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(outcome);
        }
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(send(request));
    }
}
