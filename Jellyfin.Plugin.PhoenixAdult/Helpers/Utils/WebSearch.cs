using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using DuckDuckGoSearch;

namespace PhoenixAdult.Helpers.Utils
{
    internal static class WebSearch
    {
        public static async Task<List<string>> GetSearchResults(string text, int[] siteNum, CancellationToken cancellationToken, string lang = "en")
        {
            var results = new List<string>();
            string searchTerm;

            string site = null;
            if (siteNum != null)
            {
                site = new Uri(Helper.GetSearchBaseURL(siteNum)).Host;
                searchTerm = $"site:{site} {text}";
            }
            else
            {
                searchTerm = text;
            }

            if (string.IsNullOrEmpty(searchTerm))
            {
                return results;
            }

            try
            {
                // Try Google first
                var url = "https://www.google.com/search?q=" + searchTerm;
                var html = await HTML.ElementFromURL(url, cancellationToken).ConfigureAwait(false);

                var searchResults = html.SelectNodesSafe("//a[@href]");
                foreach (var searchResult in searchResults)
                {
                    var searchURL = WebUtility.HtmlDecode(searchResult.Attributes["href"].Value);
                    if (searchURL.StartsWith("/url", StringComparison.OrdinalIgnoreCase))
                    {
                        searchURL = HttpUtility.ParseQueryString(searchURL.Replace("/url", string.Empty, StringComparison.OrdinalIgnoreCase))["q"];
                    }

                    if (searchURL.StartsWith("http", StringComparison.OrdinalIgnoreCase) && !searchURL.Contains("google", StringComparison.OrdinalIgnoreCase))
                    {
                        results.Add(searchURL);
                    }
                }
            }
            catch (Exception)
            {
                // ignored
            }

            if (results.Any())
            {
                return results;
            }

            try
            {
                // Fallback to DuckDuckGo: the HTML endpoint first (it goes through the plug-in HTTP
                // stack, so tests can replay it), then the library client.
                string ddgHtml = null;
                try
                {
                    using var ddgResponse = await HTTP.Client.GetAsync(
                        "https://html.duckduckgo.com/html/?q=" + HttpUtility.UrlEncode(searchTerm), cancellationToken).ConfigureAwait(false);
                    ddgHtml = await ddgResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // Fall through to the library client below.
                }

                if (!string.IsNullOrEmpty(ddgHtml))
                {
                    foreach (System.Text.RegularExpressions.Match match in
                        System.Text.RegularExpressions.Regex.Matches(ddgHtml, @"uddg=([^&""']+)"))
                    {
                        var link = HttpUtility.UrlDecode(match.Groups[1].Value);
                        if (link.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                        {
                            results.Add(link);
                        }
                    }
                }

                if (results.Any())
                {
                    return results.Where(u => !string.IsNullOrEmpty(u)).Distinct().ToList();
                }

                var searchResults = await DDGClient.SearchAsync(searchTerm);
                if (searchResults != null)
                {
                    results.AddRange(searchResults.Select(result => result.Link));
                }
            }
            catch (Exception)
            {
                // ignored
            }

            return results.Where(u => !string.IsNullOrEmpty(u)).Distinct().ToList();
        }

        public static async Task<List<string>> GetSearchResults(string text, CancellationToken cancellationToken)
            => await GetSearchResults(text, null, cancellationToken).ConfigureAwait(false);
    }
}
