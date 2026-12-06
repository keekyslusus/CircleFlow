using System.Collections.ObjectModel;
using System.Drawing;

namespace CircleToSearch.TextRecognition;

public sealed record OcrDocument
{
    private readonly IReadOnlyList<OcrWord> _words;

    public OcrDocument(string languageTag, Size pixelSize, IReadOnlyList<OcrLine> lines)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(languageTag);
        if (pixelSize.Width <= 0 || pixelSize.Height <= 0)
            throw new ArgumentOutOfRangeException(nameof(pixelSize));
        LanguageTag = languageTag;
        PixelSize = pixelSize;
        Lines = new ReadOnlyCollection<OcrLine>(lines.ToArray());
        _words = new ReadOnlyCollection<OcrWord>(Lines.SelectMany(line => line.Words)
            .OrderBy(word => word.ReadingOrder).ToArray());
    }

    public string LanguageTag { get; }
    public Size PixelSize { get; }
    public IReadOnlyList<OcrLine> Lines { get; }
    public IReadOnlyList<OcrWord> Words => _words;

    public OcrDocument? Within(Rectangle region)
    {
        if (region.Width <= 0 || region.Height <= 0) return null;
        var lines = new List<OcrLine>();
        foreach (var line in Lines)
        {
            var words = line.Words.Where(word => IsWithin(word.BoundsPx, region)).ToArray();
            if (words.Length == 0) continue;
            var bounds = words.Select(word => word.BoundsPx).Aggregate(Rectangle.Union);
            lines.Add(new OcrLine(line.Id, line.Order, bounds, words));
        }
        return lines.Count == 0 ? null : new OcrDocument(LanguageTag, PixelSize, lines);
    }

    // Center-point containment tolerates tight frames clipping a glyph edge without pulling in grazed neighbors.
    private static bool IsWithin(Rectangle word, Rectangle region) =>
        region.Contains(word.Left + word.Width / 2, word.Top + word.Height / 2);
}

public sealed record OcrLine
{
    public OcrLine(int id, int order, Rectangle boundsPx, IReadOnlyList<OcrWord> words)
    {
        if (id < 0) throw new ArgumentOutOfRangeException(nameof(id));
        if (order < 0) throw new ArgumentOutOfRangeException(nameof(order));
        if (boundsPx.Width <= 0 || boundsPx.Height <= 0) throw new ArgumentOutOfRangeException(nameof(boundsPx));
        Id = id;
        Order = order;
        BoundsPx = boundsPx;
        Words = new ReadOnlyCollection<OcrWord>(words.ToArray());
    }

    public int Id { get; }
    public int Order { get; }
    public Rectangle BoundsPx { get; }
    public IReadOnlyList<OcrWord> Words { get; }
    public string Text => OcrWord.Join(Words);
}

public sealed record OcrWord
{
    // Separator is the text that follows the word on its line; scripts such as Japanese have none.
    public OcrWord(int id, int lineId, int readingOrder, string text, Rectangle boundsPx, string separator = " ")
    {
        ArgumentNullException.ThrowIfNull(separator);
        if (id < 0) throw new ArgumentOutOfRangeException(nameof(id));
        if (lineId < 0) throw new ArgumentOutOfRangeException(nameof(lineId));
        if (readingOrder < 0) throw new ArgumentOutOfRangeException(nameof(readingOrder));
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        if (boundsPx.Width <= 0 || boundsPx.Height <= 0) throw new ArgumentOutOfRangeException(nameof(boundsPx));
        Id = id;
        LineId = lineId;
        ReadingOrder = readingOrder;
        Text = text;
        BoundsPx = boundsPx;
        Separator = separator;
    }

    public int Id { get; }
    public int LineId { get; }
    public int ReadingOrder { get; }
    public string Text { get; }
    public Rectangle BoundsPx { get; }
    public string Separator { get; }

    internal static string Join(IEnumerable<OcrWord> words)
    {
        var ordered = words.OrderBy(word => word.ReadingOrder).ToArray();
        var text = new System.Text.StringBuilder();
        for (var index = 0; index < ordered.Length; index++)
        {
            text.Append(ordered[index].Text);
            if (index < ordered.Length - 1) text.Append(ordered[index].Separator);
        }
        return text.ToString();
    }
}
