using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace BEdge.Core
{
    [DataContract]
    public sealed class BroadcastNotification
    {
        [DataMember(Name = "id")] public string Id { get; set; }
        [DataMember(Name = "title")] public string Title { get; set; }
        [DataMember(Name = "message")] public string Message { get; set; }
        [DataMember(Name = "severity")] public string Severity { get; set; }
        [DataMember(Name = "actionLabel")] public string ActionLabel { get; set; }
        [DataMember(Name = "actionUrl")] public string ActionUrl { get; set; }
        [DataMember(Name = "minVersion")] public string MinVersion { get; set; }
        [DataMember(Name = "maxVersion")] public string MaxVersion { get; set; }
        [DataMember(Name = "publishedAt")] public string PublishedAt { get; set; }
        [DataMember(Name = "expiresAt")] public string ExpiresAt { get; set; }
        [DataMember(Name = "active")] public bool Active { get; set; }

        public bool IsWarningOrCritical =>
            string.Equals(Severity, "warning", StringComparison.OrdinalIgnoreCase)
            || string.Equals(Severity, "critical", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Fetches live broadcast push announcements hosted on GitHub (HTTPS-only) so all
    /// online installed and portable BEdge instances can receive real-time developer notifications
    /// without requiring any paid server or third-party push backend.
    /// </summary>
    public static class BroadcastNotificationManager
    {
        public const string DefaultFeedUrl = "https://raw.githubusercontent.com/bomboogalway/BEdge/main/notifications/broadcast.json";

        private static readonly HttpClient _http = CreateHttpClient();

        private static HttpClient CreateHttpClient()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            }
            catch { }

            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd($"BEdge/{BackupManager.AppVersion}");
            client.DefaultRequestHeaders.CacheControl = new CacheControlHeaderValue
            {
                NoCache = true,
                NoStore = true,
                MustRevalidate = true
            };
            return client;
        }

        public static BroadcastNotification ParseNotificationJson(
            string json,
            string currentVersion = null,
            DateTime? utcNow = null)
        {
            if (string.IsNullOrWhiteSpace(json))
                return null;

            BroadcastNotification item;
            try
            {
                var serializer = new DataContractJsonSerializer(typeof(BroadcastNotification));
                using var ms = new MemoryStream(Encoding.UTF8.GetBytes(json));
                item = serializer.ReadObject(ms) as BroadcastNotification;
            }
            catch
            {
                return null;
            }

            if (item == null || !item.Active)
                return null;

            if (string.IsNullOrWhiteSpace(item.Id)
                || string.IsNullOrWhiteSpace(item.Title)
                || string.IsNullOrWhiteSpace(item.Message))
                return null;

            item.Id = item.Id.Trim();
            item.Title = item.Title.Trim();
            item.Message = item.Message.Trim();
            item.Severity = NormalizeSeverity(item.Severity);
            item.ActionLabel = string.IsNullOrWhiteSpace(item.ActionLabel) ? null : item.ActionLabel.Trim();
            item.ActionUrl = SanitizeHttpsUrl(item.ActionUrl);

            var now = (utcNow ?? DateTime.UtcNow).ToUniversalTime();
            if (!string.IsNullOrWhiteSpace(item.ExpiresAt)
                && DateTime.TryParse(item.ExpiresAt, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var expiresUtc)
                && expiresUtc <= now)
            {
                return null;
            }

            var verStr = string.IsNullOrWhiteSpace(currentVersion)
                ? BackupManager.AppVersion
                : currentVersion.Trim().TrimStart('v', 'V');

            if (Version.TryParse(verStr, out var current))
            {
                if (!string.IsNullOrWhiteSpace(item.MinVersion)
                    && Version.TryParse(item.MinVersion.Trim().TrimStart('v', 'V'), out var minVer)
                    && current < minVer)
                    return null;

                if (!string.IsNullOrWhiteSpace(item.MaxVersion)
                    && Version.TryParse(item.MaxVersion.Trim().TrimStart('v', 'V'), out var maxVer)
                    && current > maxVer)
                    return null;
            }

            return item;
        }

        public static async Task<BroadcastNotification> CheckAsync(string feedUrl = null, CancellationToken ct = default)
        {
            var url = SanitizeHttpsUrl(string.IsNullOrWhiteSpace(feedUrl) ? DefaultFeedUrl : feedUrl);
            if (string.IsNullOrEmpty(url))
                return null;

            try
            {
                var sep = url.Contains("?") ? "&" : "?";
                var cacheBustUrl = $"{url}{sep}t={DateTimeOffset.UtcNow.ToUnixTimeSeconds()}";
                using var resp = await _http.GetAsync(cacheBustUrl, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                    return null;

                var json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                return ParseNotificationJson(json, BackupManager.AppVersion);
            }
            catch
            {
                // Offline-first: never surface errors when unreachable.
                return null;
            }
        }

        public static string SanitizeHttpsUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return null;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return null;
            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return null;
            return uri.AbsoluteUri;
        }

        private static string NormalizeSeverity(string severity)
        {
            if (string.Equals(severity, "critical", StringComparison.OrdinalIgnoreCase)) return "critical";
            if (string.Equals(severity, "warning", StringComparison.OrdinalIgnoreCase)) return "warning";
            return "info";
        }
    }
}
