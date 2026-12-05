using System.Drawing;
using System.IO;
using System.Text.Json;
using System.Web;

namespace CircleToSearch.TextRecognition;

internal sealed record GoogleLensOcrSession(string VisualSearchId, string SessionId);

// Lens web uploads the image, then reads the recognized text for its selectable text layer from qfmetadata.
internal static class GoogleLensOcrProtocol
{
    internal static readonly Uri UploadUri = new("https://lens.google.com/v3/upload?hl=en");
    private const string MetadataEndpoint = "https://lens.google.com/qfmetadata";
    private const string ResponseTag = "fetch_query_formulation_metadata_response";

    internal static GoogleLensOcrSession ReadSession(Uri? location)
    {
        if (location is null) throw new InvalidDataException("Lens upload returned no results location.");
        if (!location.IsAbsoluteUri) location = new Uri(UploadUri, location);
        var query = HttpUtility.ParseQueryString(location.Query);
        var visualSearchId = query["vsrid"];
        var sessionId = query["gsessionid"];
        if (string.IsNullOrWhiteSpace(visualSearchId) || string.IsNullOrWhiteSpace(sessionId))
            throw new InvalidDataException("Lens upload returned no visual search session.");
        return new GoogleLensOcrSession(visualSearchId, sessionId);
    }

    internal static Uri MetadataUri(GoogleLensOcrSession session) =>
        new($"{MetadataEndpoint}?vsrid={Uri.EscapeDataString(session.VisualSearchId)}" +
            $"&gsessionid={Uri.EscapeDataString(session.SessionId)}&s=26");

    internal static OcrDocument? ReadDocument(string body, Size pixelSize, string? fallbackLanguageTag)
    {
        if (pixelSize.Width <= 0 || pixelSize.Height <= 0) throw new ArgumentOutOfRangeException(nameof(pixelSize));
        var start = body.IndexOf('[', StringComparison.Ordinal);
        if (start < 0) throw new InvalidDataException("Lens text response is not JSON.");
        using var json = JsonDocument.Parse(body.AsMemory(start));
        var response = json.RootElement.EnumerateArray().FirstOrDefault(entry =>
            entry.ValueKind == JsonValueKind.Array && entry.GetArrayLength() > 0 &&
            entry[0].ValueKind == JsonValueKind.String && entry[0].GetString() == ResponseTag);
        if (response.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Lens text response is missing.");
        if (response.GetArrayLength() < 3 || response[2].ValueKind != JsonValueKind.Array ||
            response[2].GetArrayLength() == 0)
            return null;

        var text = response[2];
        var language = text.GetArrayLength() > 1 && text[1].ValueKind == JsonValueKind.String
            ? text[1].GetString()
            : null;
        var lines = new List<OcrLine>();
        var wordId = 0;
        // An image without text has a null paragraph group.
        foreach (var group in Items(text[0]))
        {
            foreach (var paragraph in Items(group))
            {
                foreach (var sourceLine in Items(Item(paragraph, 1)))
                {
                    var lineId = lines.Count;
                    var words = new List<OcrWord>();
                    foreach (var sourceWord in Items(Item(sourceLine, 0)))
                    {
                        var wordText = Item(sourceWord, 1).GetString();
                        if (string.IsNullOrWhiteSpace(wordText)) continue;
                        var bounds = ReadBounds(Item(Item(sourceWord, 3), 0), pixelSize);
                        if (bounds.Width <= 0 || bounds.Height <= 0) continue;
                        var separator = Item(sourceWord, 2) is { ValueKind: JsonValueKind.String } value
                            ? value.GetString()!
                            : string.Empty;
                        words.Add(new OcrWord(wordId, lineId, wordId, wordText, bounds, separator));
                        wordId++;
                    }
                    if (words.Count == 0) continue;
                    lines.Add(new OcrLine(lineId, lineId, words.Select(word => word.BoundsPx).Aggregate(Rectangle.Union), words));
                }
            }
        }
        if (lines.Count == 0) return null;
        var tag = !string.IsNullOrWhiteSpace(language) ? language
            : !string.IsNullOrWhiteSpace(fallbackLanguageTag) ? fallbackLanguageTag
            : "und";
        return new OcrDocument(tag, pixelSize, lines);
    }

    // Boxes are [center x, center y, width, height, rotation in radians] relative to the image size.
    internal static Rectangle ReadBounds(JsonElement box, Size pixelSize)
    {
        var centerX = Number(box, 0) * pixelSize.Width;
        var centerY = Number(box, 1) * pixelSize.Height;
        var width = Number(box, 2) * pixelSize.Width;
        var height = Number(box, 3) * pixelSize.Height;
        var rotation = box.GetArrayLength() > 4 && box[4].ValueKind == JsonValueKind.Number ? box[4].GetDouble() : 0;
        var cos = Math.Abs(Math.Cos(rotation));
        var sin = Math.Abs(Math.Sin(rotation));
        var halfWidth = (width * cos + height * sin) / 2;
        var halfHeight = (width * sin + height * cos) / 2;
        var left = Math.Clamp((int)Math.Floor(centerX - halfWidth), 0, pixelSize.Width);
        var top = Math.Clamp((int)Math.Floor(centerY - halfHeight), 0, pixelSize.Height);
        var right = Math.Clamp((int)Math.Ceiling(centerX + halfWidth), left, pixelSize.Width);
        var bottom = Math.Clamp((int)Math.Ceiling(centerY + halfHeight), top, pixelSize.Height);
        return Rectangle.FromLTRB(left, top, right, bottom);
    }

    private static double Number(JsonElement array, int index) =>
        Item(array, index) switch
        {
            { ValueKind: JsonValueKind.Number } element => element.GetDouble(),
            { ValueKind: JsonValueKind.Null } => 0,
            _ => throw new InvalidDataException("Lens text response has an unexpected shape."),
        };

    private static JsonElement Item(JsonElement array, int index)
    {
        if (array.ValueKind != JsonValueKind.Array || array.GetArrayLength() <= index)
            throw new InvalidDataException("Lens text response has an unexpected shape.");
        return array[index];
    }

    private static IEnumerable<JsonElement> Items(JsonElement array) =>
        array.ValueKind switch
        {
            JsonValueKind.Array => array.EnumerateArray(),
            JsonValueKind.Null => [],
            _ => throw new InvalidDataException("Lens text response has an unexpected shape."),
        };
}
