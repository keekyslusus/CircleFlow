using System.Net;
using CircleToSearch.MusicRecognition.Fingerprinting;
using CircleToSearch.MusicRecognition.Shazam;
using Xunit;

namespace CircleToSearch.Tests;

public sealed class ShazamUserAgentTests
{
    [Fact]
    public void Provider_selects_from_distinct_pixel_user_agents()
    {
        Assert.NotEmpty(PixelUserAgentProvider.Profiles);
        Assert.Equal(
            PixelUserAgentProvider.Profiles.Count,
            PixelUserAgentProvider.Profiles.Distinct(StringComparer.Ordinal).Count());
        Assert.All(PixelUserAgentProvider.Profiles, userAgent =>
        {
            Assert.StartsWith("Dalvik/2.1.0 (Linux; U; Android ", userAgent, StringComparison.Ordinal);
            Assert.Contains("Pixel ", userAgent, StringComparison.Ordinal);
        });

        int? seenUpperBound = null;
        var provider = new PixelUserAgentProvider(bound =>
        {
            seenUpperBound = bound;
            return bound - 1;
        });
        Assert.Equal(PixelUserAgentProvider.Profiles[^1], provider.Select());
        Assert.Equal(PixelUserAgentProvider.Profiles.Count, seenUpperBound);

        var randomProvider = new PixelUserAgentProvider();
        Assert.Contains(randomProvider.Select(), PixelUserAgentProvider.Profiles);
    }

    [Fact]
    public async Task Client_keeps_one_user_agent_for_its_lifetime()
    {
        var handler = new RecordingHandler();
        using var httpClient = new HttpClient(handler);
        var provider = new SequenceUserAgentProvider("pixel-one", "pixel-two");
        var client = new ShazamClient(httpClient, provider, new SequenceLocationProvider(
            new ShazamLocation(10, 40.7128, -74.0060, "America/New_York")));
        var signature = new ShazamSignature(ShazamSignature.RequiredSampleRate);

        Assert.Equal(1, provider.Calls);
        Assert.Equal("pixel-one", client.UserAgent);
        await client.RecognizeAsync(signature, CancellationToken.None);
        await client.RecognizeAsync(signature, CancellationToken.None);

        Assert.Equal(["pixel-one", "pixel-one"], handler.UserAgents);
        Assert.Equal(1, provider.Calls);
    }

    private sealed class SequenceUserAgentProvider(params string[] userAgents) : IShazamUserAgentProvider
    {
        private readonly Queue<string> _userAgents = new(userAgents);

        public int Calls { get; private set; }

        public string Select()
        {
            Calls++;
            return _userAgents.Dequeue();
        }
    }

    private sealed class SequenceLocationProvider(params ShazamLocation[] locations) : IShazamLocationProvider
    {
        private readonly Queue<ShazamLocation> _locations = new(locations);

        public ShazamLocation Select() => _locations.Dequeue();
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public List<string> UserAgents { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            UserAgents.Add(request.Headers.GetValues("User-Agent").Single());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{}"),
            });
        }
    }
}
