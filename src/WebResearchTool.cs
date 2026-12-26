using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ScreenAssistant
{
    internal sealed class WebSearchResult
    {
        internal readonly string Title;
        internal readonly string Url;
        internal readonly string Snippet;

        internal WebSearchResult(string title, string url, string snippet)
        {
            Title = title ?? "";
            Url = url ?? "";
            Snippet = snippet ?? "";
        }
    }

    internal static class WebResearchTool
    {
        private const string BrowserUa =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

        private static readonly Lazy<HttpClient> Http = new Lazy<HttpClient>(() =>
        {
            EnsureTls();
            var handler = new HttpClientHandler
            {
                AllowAutoRedirect = true,
                MaxAutomaticRedirections = 4,
                UseCookies = false,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            };
            var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", BrowserUa);
            client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "ru-RU,ru;q=0.9,en-US;q=0.8,en;q=0.7");
            return client;
        });

        private static readonly Regex DdgLinkRegex = new Regex(
            @"<a[^>]*class=""[^""]*result__a[^""]*""[^>]*href=""(?<href>[^""]+)""[^>]*>(?<title>[\s\S]*?)</a>",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex DdgSnippetRegex = new Regex(
            @"<(?:a|div)[^>]*class=""[^""]*result__snippet[^""]*""[^>]*>(?<snip>[\s\S]*?)</(?:a|div)>",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex DdgLiteLinkRegex = new Regex(
            @"<a[^>]*href=""(?<href>[^""]+)""[^>]*class=['""]result-link['""][^>]*>(?<title>[\s\S]*?)</a>",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex DdgLiteSnippetRegex = new Regex(
            @"<td[^>]*class=['""]result-snippet['""][^>]*>(?<snip>[\s\S]*?)</td>",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex ScriptStyleRegex = new Regex(
            @"<(?:script|style|noscript|svg)[^>]*>[\s\S]*?</(?:script|style|noscript|svg)>",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex HtmlTagRegex = new Regex(@"<[^>]+>", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex WhitespaceRegex = new Regex(@"\s+", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static void EnsureTls()
        {
            const SecurityProtocolType systemDefault = (SecurityProtocolType)0;
            const SecurityProtocolType tls12 = (SecurityProtocolType)3072;
            if (ServicePointManager.SecurityProtocol != systemDefault &&
                (ServicePointManager.SecurityProtocol & tls12) == 0)
                ServicePointManager.SecurityProtocol |= tls12;
            if (ServicePointManager.DefaultConnectionLimit < 24)
                ServicePointManager.DefaultConnectionLimit = 24;
            ServicePointManager.Expect100Continue = false;
            ServicePointManager.UseNagleAlgorithm = false;
        }

        private sealed class CacheEntry
        {
            internal readonly string Value;
            internal readonly DateTime ExpiresUtc;

            internal CacheEntry(string value, DateTime expiresUtc)
            {
                Value = value;
                ExpiresUtc = expiresUtc;
            }
        }

        private const int CacheTtlMinutes = 5;
        private const int MaxCacheEntries = 64;
        private static readonly object CacheGate = new object();
        private static readonly Dictionary<string, CacheEntry> SearchCache = new Dictionary<string, CacheEntry>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, CacheEntry> PageCache = new Dictionary<string, CacheEntry>(StringComparer.OrdinalIgnoreCase);

        internal static void ClearCache()
        {
            lock (CacheGate)
            {
                SearchCache.Clear();
                PageCache.Clear();
            }
        }

        private static bool TryGetCached(Dictionary<string, CacheEntry> cache, string key, out string value)
        {
            value = null;
            lock (CacheGate)
            {
                CacheEntry entry;
                if (cache.TryGetValue(key, out entry))
                {
                    if (entry.ExpiresUtc > DateTime.UtcNow)
                    {
                        value = entry.Value;
                        return true;
                    }
                    cache.Remove(key);
                }
            }
            return false;
        }

        private static void PutCached(Dictionary<string, CacheEntry> cache, string key, string value)
        {
            if (string.IsNullOrEmpty(value)) return;
            DateTime expires = DateTime.UtcNow.AddMinutes(CacheTtlMinutes);
            lock (CacheGate)
            {
                if (cache.Count >= MaxCacheEntries)
                    cache.Clear();
                cache[key] = new CacheEntry(value, expires);
            }
        }

        internal static async Task<string> SearchAsync(string query, int maxResults, CancellationToken ct)
        {
            string q = (query ?? "").Trim();
            if (q.Length == 0)
                return "Empty search query.";
            int limit = Math.Max(1, Math.Min(8, maxResults));
            string cacheKey = q.ToLowerInvariant() + "|" + limit;
            string cached;
            if (TryGetCached(SearchCache, cacheKey, out cached))
                return cached;

            List<WebSearchResult> results = null;
            try
            {
                string htmlUrl = "https://html.duckduckgo.com/html/?q=" + Uri.EscapeDataString(q);
                string html = await GetStringSafeAsync(htmlUrl, 3500, ct).ConfigureAwait(false);
                results = ParseDuckDuckGoHtml(html, limit);
            }
            catch (OperationCanceledException) { throw; }
            catch { }

            if (results == null || results.Count == 0)
            {
                try
                {
                    string liteUrl = "https://lite.duckduckgo.com/lite/?q=" + Uri.EscapeDataString(q);
                    string lite = await GetStringSafeAsync(liteUrl, 5500, ct).ConfigureAwait(false);
                    results = ParseDuckDuckGoLite(lite, limit);
                }
                catch (OperationCanceledException) { throw; }
                catch { }
            }

            if (results == null || results.Count == 0)
                return "No search results retrieved for: " + q;

            var sb = new StringBuilder(1200);
            sb.Append("Search results for \"").Append(q).Append("\":\n");
            for (int i = 0; i < results.Count; i++)
            {
                WebSearchResult r = results[i];
                sb.Append(i + 1).Append(". ").Append(r.Title);
                if (!string.IsNullOrEmpty(r.Url))
                    sb.Append(" (").Append(r.Url).Append(")");
                if (!string.IsNullOrEmpty(r.Snippet))
                    sb.Append("\n   ").Append(r.Snippet);
                sb.Append('\n');
                if (sb.Length > 2800) break;
            }
            string formatted = sb.ToString().Trim();
            PutCached(SearchCache, cacheKey, formatted);
            return formatted;
        }

        internal static List<WebSearchResult> ParseDuckDuckGoHtml(string html, int limit)
        {
            var list = new List<WebSearchResult>();
            if (string.IsNullOrEmpty(html)) return list;

            MatchCollection links = DdgLinkRegex.Matches(html);
            MatchCollection snips = DdgSnippetRegex.Matches(html);
            int count = Math.Min(limit, links.Count);
            for (int i = 0; i < count; i++)
            {
                string title = StripHtml(links[i].Groups["title"].Value);
                string href = UnwrapDdgUrl(WebUtility.HtmlDecode(links[i].Groups["href"].Value));
                string snippet = i < snips.Count ? StripHtml(snips[i].Groups["snip"].Value) : "";
                if (title.Length > 0)
                    list.Add(new WebSearchResult(title, href, snippet));
            }
            return list;
        }

        internal static List<WebSearchResult> ParseDuckDuckGoLite(string html, int limit)
        {
            var list = new List<WebSearchResult>();
            if (string.IsNullOrEmpty(html)) return list;

            MatchCollection links = DdgLiteLinkRegex.Matches(html);
            MatchCollection snips = DdgLiteSnippetRegex.Matches(html);
            int count = Math.Min(limit, links.Count);
            for (int i = 0; i < count; i++)
            {
                string title = StripHtml(links[i].Groups["title"].Value);
                string href = UnwrapDdgUrl(WebUtility.HtmlDecode(links[i].Groups["href"].Value));
                string snippet = i < snips.Count ? StripHtml(snips[i].Groups["snip"].Value) : "";
                if (title.Length > 0)
                    list.Add(new WebSearchResult(title, href, snippet));
            }
            return list;
        }

        internal static string UnwrapDdgUrl(string href)
        {
            if (string.IsNullOrEmpty(href)) return "";
            string s = href.Trim();
            if (s.StartsWith("//", StringComparison.Ordinal))
                s = "https:" + s;
            int idx = s.IndexOf("uddg=", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                string rest = s.Substring(idx + 5);
                int amp = rest.IndexOf('&');
                if (amp >= 0) rest = rest.Substring(0, amp);
                try { return Uri.UnescapeDataString(rest); } catch { }
            }
            return s;
        }

        internal static async Task<string> FetchPageTextAsync(string url, int maxChars, CancellationToken ct)
        {
            Uri uri;
            if (string.IsNullOrWhiteSpace(url) ||
                !url.Trim().StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                !Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri))
                return "Invalid HTTPS URL.";

            int limit = Math.Max(200, Math.Min(5000, maxChars));
            string cacheKey = uri.AbsoluteUri + "|" + limit;
            string cached;
            if (TryGetCached(PageCache, cacheKey, out cached))
                return cached;

            try
            {
                string html = await GetStringSafeAsync(uri.AbsoluteUri, 6500, ct).ConfigureAwait(false);
                string clean = StripHtml(html);
                string result = clean.Length <= limit ? clean : clean.Substring(0, limit) + "…";
                if (!string.IsNullOrEmpty(result))
                    PutCached(PageCache, cacheKey, result);
                return result;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                return "Failed to fetch page: " + ex.Message;
            }
        }

        internal static bool OpenUrl(string url)
        {
            Uri uri;
            string s = (url ?? "").Trim();
            if ((!s.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
                 !s.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) ||
                !Uri.TryCreate(s, UriKind.Absolute, out uri))
                return false;

            try
            {
                Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
                return true;
            }
            catch
            {
                return false;
            }
        }

        internal static string StripHtml(string html)
        {
            if (string.IsNullOrEmpty(html)) return "";
            string s = ScriptStyleRegex.Replace(html, " ");
            s = HtmlTagRegex.Replace(s, " ");
            s = WebUtility.HtmlDecode(s);
            s = WhitespaceRegex.Replace(s, " ").Trim();
            return s;
        }

        private static async Task<string> GetStringSafeAsync(string url, CancellationToken ct)
        {
            return await GetStringSafeAsync(url, 10000, ct).ConfigureAwait(false);
        }

        private static async Task<string> GetStringSafeAsync(string url, int timeoutMs, CancellationToken ct)
        {
            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                cts.CancelAfter(TimeSpan.FromMilliseconds(Math.Max(1500, timeoutMs)));
                using (HttpResponseMessage res = await Http.Value.GetAsync(url, cts.Token).ConfigureAwait(false))
                {
                    if (!res.IsSuccessStatusCode)
                        return "";
                    byte[] bytes = await res.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                    int cap = Math.Min(bytes.Length, 512 * 1024);
                    return Encoding.UTF8.GetString(bytes, 0, cap);
                }
            }
        }
    }
}
