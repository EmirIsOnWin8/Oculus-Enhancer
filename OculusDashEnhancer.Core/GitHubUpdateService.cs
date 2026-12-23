using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace OculusDashEnhancer.Manager
{
    public sealed class ReleaseCheckResult
    {
        public bool CheckedOk { get; set; }
        public bool UpdateAvailable { get; set; }
        public string LatestVersion { get; set; }
        public string LatestTag { get; set; }
        public bool IsPrerelease { get; set; }
        public string ReleasesUrl { get; set; }
    }

    public sealed class GitHubUpdateService
    {
        const string ApiUrl = "https://api.github.com/repos/EmirIsOnWin8/Oculus-Enhancer/releases?per_page=15";
        const string DefaultReleasesUrl = "https://github.com/EmirIsOnWin8/Oculus-Enhancer/releases";

        static readonly HttpClient Http = CreateClient();

        static HttpClient CreateClient()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("OculusLinkEnhancer", "1.0"));
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return client;
        }

        public async Task<ReleaseCheckResult> CheckLatestAsync(string currentVersion, string tagPrefixFilter = null)
        {
            var result = new ReleaseCheckResult
            {
                CheckedOk = false,
                UpdateAvailable = false,
                LatestVersion = currentVersion,
                LatestTag = currentVersion,
                ReleasesUrl = DefaultReleasesUrl
            };

            try
            {
                string json = await Http.GetStringAsync(ApiUrl).ConfigureAwait(false);
                var entryMatches = Regex.Matches(json, @"\{[^{}]*""tag_name""\s*:\s*""[^""]+""[^{}]*\}", RegexOptions.Singleline);

                Version currentVer = ParseVersion(currentVersion);
                bool currentIsPre = IsPrereleaseString(currentVersion);

                Version bestVer = null;
                string bestTag = null;
                string bestHtmlUrl = DefaultReleasesUrl;
                bool bestIsPre = false;

                foreach (Match m in entryMatches)
                {
                    string obj = m.Value;
                    string tag = ExtractJsonString(obj, "tag_name");
                    if (string.IsNullOrWhiteSpace(tag)) continue;

                    if (!string.IsNullOrWhiteSpace(tagPrefixFilter) &&
                        tag.IndexOf(tagPrefixFilter, StringComparison.OrdinalIgnoreCase) < 0)
                        continue;

                    string draftRaw = ExtractJsonPrimitive(obj, "draft");
                    if (string.Equals(draftRaw, "true", StringComparison.OrdinalIgnoreCase))
                        continue;

                    string preRaw = ExtractJsonPrimitive(obj, "prerelease");
                    bool isPre = string.Equals(preRaw, "true", StringComparison.OrdinalIgnoreCase) || IsPrereleaseString(tag);

                    Version tagVer = ParseVersion(tag);
                    if (tagVer == null) continue;

                    string htmlUrl = ExtractJsonString(obj, "html_url");
                    if (string.IsNullOrWhiteSpace(htmlUrl)) htmlUrl = DefaultReleasesUrl;

                    if (bestVer == null || CompareReleases(tagVer, isPre, bestVer, bestIsPre) > 0)
                    {
                        bestVer = tagVer;
                        bestTag = tag;
                        bestHtmlUrl = htmlUrl;
                        bestIsPre = isPre;
                    }
                }

                result.CheckedOk = true;
                result.ReleasesUrl = bestHtmlUrl;

                if (bestVer != null)
                {
                    result.LatestTag = bestTag;
                    result.LatestVersion = bestTag.TrimStart('v', 'V');
                    result.IsPrerelease = bestIsPre;

                    if (currentVer != null)
                        result.UpdateAvailable = CompareReleases(bestVer, bestIsPre, currentVer, currentIsPre) > 0;
                }
            }
            catch
            {
                result.CheckedOk = false;
            }

            return result;
        }

        static int CompareReleases(Version aVer, bool aPre, Version bVer, bool bPre)
        {
            int cmp = aVer.CompareTo(bVer);
            if (cmp != 0) return cmp;
            if (aPre == bPre) return 0;
            return aPre ? -1 : 1;
        }

        static bool IsPrereleaseString(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return false;
            string s = value.ToLowerInvariant();
            return s.Contains("pre") || s.Contains("beta") || s.Contains("alpha") || s.Contains("rc");
        }

        static Version ParseVersion(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            Match m = Regex.Match(raw, @"(\d+(?:\.\d+){1,3})");
            if (!m.Success) return null;

            string[] parts = m.Groups[1].Value.Split('.');
            while (parts.Length < 2)
                parts = new[] { parts[0], "0" };

            return Version.TryParse(string.Join(".", parts), out Version v) ? v : null;
        }

        static string ExtractJsonString(string obj, string key)
        {
            Match m = Regex.Match(obj, @"""" + Regex.Escape(key) + @"""\s*:\s*""([^""]*)""");
            return m.Success ? m.Groups[1].Value : null;
        }

        static string ExtractJsonPrimitive(string obj, string key)
        {
            Match m = Regex.Match(obj, @"""" + Regex.Escape(key) + @"""\s*:\s*(true|false|null|\d+)");
            return m.Success ? m.Groups[1].Value : null;
        }
    }
}