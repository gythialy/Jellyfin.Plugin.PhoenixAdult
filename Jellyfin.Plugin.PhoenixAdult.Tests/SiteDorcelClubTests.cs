using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Model.Entities;
using PhoenixAdult.Helpers;
using PhoenixAdult.Sites;

namespace Jellyfin.Plugin.PhoenixAdult.Tests;

/// <summary>
/// Offline DorcelClub regressions for the actor-page intersection fallback.
/// </summary>
[Collection(HttpSafetyTestCollection.Name)]
public class SiteDorcelClubTests
{
    private const string SearchUrl = "https://www.dorcelclub.com/en/search?s=Blanco%20And%20Cyber%20Doll";
    private const string CompletionUrl = "https://www.dorcelclub.com/js/cache/test/en/searchCompletion.js";
    private const string DisplayUrl = "https://www.dorcelclub.com/search/ajax/display?lang=en";
    private const string SceneUrl = "/en/scene/901038/maxs-wedding-anniversary";

    [Fact]
    public async Task Search_EmptyTitleMatch_FallsBackToActorPageIntersection()
    {
        var searchPage = $"""
            <html><body>
              <div class="scenes list"><div class="items"></div></div>
              <div class="movies list"><div class="items"></div></div>
              <script>Search.setDictionaryUrl("{CompletionUrl}");</script>
            </body></html>
            """;
        var completion = """
            { "actors": [ [13110, "addison vodka"], [13306, "cyber doll"], [7263, "gizelle blanco"] ] }
            """;
        var handler = new DorcelFixtureHandler(
            new Dictionary<string, string>
            {
                [SearchUrl] = searchPage,
                [CompletionUrl] = completion,
                ["https://www.dorcelclub.com/en/pornstar/addison-vodka"] = ActorPage(SceneUrl, "Max's wedding anniversary", "/en/scene/851774/a-very-special-tradition"),
                ["https://www.dorcelclub.com/en/pornstar/gizelle-blanco"] = ActorPage(SceneUrl, "Max's wedding anniversary", "/en/scene/273590/act-i-secrets-of-the-lucky-hearts"),
                ["https://www.dorcelclub.com/en/pornstar/cyber-doll"] = ActorPage(SceneUrl, "Max's wedding anniversary"),
            },
            new Dictionary<int, string>
            {
                [13110] = """{ "actor": [ ["Addison Vodka", "/en/pornstar/addison-vodka"] ] }""",
                [13306] = """{ "actor": [ ["Cyber Doll", "/en/pornstar/cyber-doll"] ] }""",
                [7263] = """{ "actor": [ ["Gizelle Blanco", "/en/pornstar/gizelle-blanco"] ] }""",
            });
        using var client = new HttpClientTestScope(handler);
        var provider = new SiteDorcelClub();

        var results = await provider.Search(new[] { 146, 0 }, "Addison Vodka Gizelle Blanco And Cyber Doll", new DateTime(2026, 11, 26), CancellationToken.None);

        var hit = Assert.Single(results);
        Assert.Equal(Helper.Encode(SceneUrl), hit.ProviderIds[global::PhoenixAdult.Plugin.Instance.Name]);
        Assert.Equal("Max's wedding anniversary [Dorcel Club]", hit.Name);
    }

    [Fact]
    public async Task GetImages_UsesCoverAsBackdrop()
    {
        const string sceneUrl = "https://www.dorcelclub.com/en/scene/901038/maxs-wedding-anniversary";
        const string coverUrl = "https://cdn.example.test/cover_1546_1030_hash.jpg";
        const string galleryUrl = "https://cdn.example.test/gallery_1150_766_hash.jpg";
        var handler = new DorcelFixtureHandler(
            new Dictionary<string, string>
            {
                [sceneUrl] = $"""
                    <html><body>
                      <div class="player_container"><picture><source data-srcset="{coverUrl} 1x"></picture></div>
                      <div class="photos"><a class="photo"><picture><source data-srcset="{galleryUrl} 1x"></picture></a></div>
                    </body></html>
                    """,
            },
            new Dictionary<int, string>());
        using var client = new HttpClientTestScope(handler);
        var provider = new SiteDorcelClub();

        var images = (await provider.GetImages(new[] { 146, 0 }, new[] { Helper.Encode(sceneUrl) }, new Movie(), CancellationToken.None)).ToList();

        Assert.Contains(images, image => image.Type == ImageType.Primary && image.Url == coverUrl);
        Assert.Contains(images, image => image.Type == ImageType.Backdrop && image.Url == coverUrl + "#backdrop");
        Assert.Contains(images, image => image.Type == ImageType.Backdrop && image.Url == galleryUrl);
    }

    private static string ActorPage(params string[] links)
    {
        var items = new StringBuilder();
        foreach (var link in links)
        {
            items.Append($"""
                <div class="scene thumbnail ">
                  <a href="{link}" class="title">Max's wedding anniversary</a>
                </div>
                """);
        }

        return $"<html><body><div class=\"list\">{items}</div></body></html>";
    }

    private sealed class DorcelFixtureHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, string> getFixtures;
        private readonly Dictionary<int, string> actorResponses;

        public DorcelFixtureHandler(Dictionary<string, string> getFixtures, Dictionary<int, string> actorResponses)
        {
            this.getFixtures = getFixtures;
            this.actorResponses = actorResponses;
        }

        public List<string> Requests { get; } = new List<string>();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.AbsoluteUri;
            Requests.Add(url);

            string body = null;
            if (request.Content != null)
            {
                body = await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            }

            string responseBody = null;
            if (url == DisplayUrl && body != null)
            {
                var match = Regex.Match(body, @"actors\[\]=(\d+)");
                if (match.Success && actorResponses.TryGetValue(int.Parse(match.Groups[1].Value), out var actorResponse))
                {
                    responseBody = actorResponse;
                }
            }
            else if (getFixtures.TryGetValue(url, out var fixture))
            {
                responseBody = fixture;
            }

            var response = new HttpResponseMessage(responseBody == null ? HttpStatusCode.NotFound : HttpStatusCode.OK)
            {
                Content = new StringContent(responseBody ?? string.Empty, Encoding.UTF8, "text/html"),
                RequestMessage = request,
            };
            return response;
        }
    }
}
