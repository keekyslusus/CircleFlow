using System.Text;

namespace CircleToSearch.Search;

public sealed class TextSearchUrlBuilder(int maximumScalarValues = 2000)
{
    public int MaximumScalarValues { get; } = maximumScalarValues > 0
        ? maximumScalarValues
        : throw new ArgumentOutOfRangeException(nameof(maximumScalarValues));

    public string Build(string text, string providerId, string engineId = TextSearchEngines.MatchImageSearch)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        if (text.EnumerateRunes().Take(MaximumScalarValues + 1).Count() > MaximumScalarValues)
            throw new TextSearchQueryTooLongException();
        return Template(providerId, engineId)
            .Replace(TextSearchEngines.QueryPlaceholder, Uri.EscapeDataString(text), StringComparison.Ordinal);
    }

    public Uri Origin(string providerId, string engineId = TextSearchEngines.MatchImageSearch)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        var template = new Uri(Template(providerId, engineId)
            .Replace(TextSearchEngines.QueryPlaceholder, string.Empty, StringComparison.Ordinal));
        return new Uri(template.GetLeftPart(UriPartial.Authority));
    }

    public string SiteName(string providerId, string engineId = TextSearchEngines.MatchImageSearch)
    {
        var host = Origin(providerId, engineId).Host;
        return host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..] : host;
    }

    public string EffectiveEngineId(string providerId, string engineId = TextSearchEngines.MatchImageSearch)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        return Resolve(providerId, engineId).EngineId;
    }

    private static string Template(string providerId, string engineId) =>
        Resolve(providerId, engineId).UrlTemplate;

    private static (string EngineId, string UrlTemplate) Resolve(string providerId, string engineId)
    {
        if (engineId != TextSearchEngines.MatchImageSearch)
        {
            var engine = TextSearchEngines.Find(engineId)
                ?? throw new ArgumentException("Unsupported search engine.", nameof(engineId));
            return (engine.Id, engine.UrlTemplate);
        }
        return providerId.ToLowerInvariant() switch
        {
            SearchProviderIds.TraceMoe => ("anilist", "https://anilist.co/search/anime?search=%s"),
            SearchProviderIds.GoogleLens => (TextSearchEngines.Google, "https://www.google.com/search?q=%s"),
            SearchProviderIds.YandexImages => ("yandex", "https://yandex.com/search/?text=%s"),
            // Pinterest search sits behind a login wall, and the built-in browser is never signed in.
            SearchProviderIds.Pinterest => (TextSearchEngines.Google, "https://www.google.com/search?q=%s"),
            _ => throw new ArgumentException("Unsupported search provider.", nameof(providerId)),
        };
    }
}

public sealed class TextSearchQueryTooLongException : ArgumentException
{
    public TextSearchQueryTooLongException() : base("The search text exceeds the supported URL limit.") { }
}
