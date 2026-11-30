using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using VIDEOit.Core.Diagnostics;

namespace VIDEOit.Core.Updates;

public enum UpdateState
{
    UpToDate,
    Available,
    Failed
}

public sealed record UpdateResult(UpdateState State, string? Version, string? Url, string? Error);

/// <summary>
/// Opt-in update check: asks GitHub for the latest release of the repository (tag = version, "0.0.8" or "v0.0.8"). Only a
/// plain HTTPS request with the program name and version – no usage data, no download, no installation.
/// </summary>
public static class UpdateCheck
{
    public const string Repository = "complicatiion/VIDEOit";
    public const string ReleasesPage = "https://github.com/" + Repository + "/releases";
    private static readonly Uri LatestApi = new("https://api.github.com/repos/" + Repository + "/releases/latest");

    public static async Task<UpdateResult> CheckAsync(string currentVersion, HttpMessageHandler? handler = null, CancellationToken token = default)
    {
        try
        {
            using var http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
            http.Timeout = TimeSpan.FromSeconds(15);
            using var request = new HttpRequestMessage(HttpMethod.Get, LatestApi);
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("VIDEOit", Clean(currentVersion)));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            using var response = await http.SendAsync(request, token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return new UpdateResult(UpdateState.Failed, null, null, $"HTTP {(int)response.StatusCode}");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            using var json = await JsonDocument.ParseAsync(stream, cancellationToken: token).ConfigureAwait(false);
            var tag = json.RootElement.TryGetProperty("tag_name", out var t) ? t.GetString() : null;
            var url = json.RootElement.TryGetProperty("html_url", out var u) ? u.GetString() : null;
            if (Parse(tag) is not { } latest || Parse(currentVersion) is not { } current)
            {
                return new UpdateResult(UpdateState.Failed, tag, url, "unknown version format");
            }

            return latest > current
                ? new UpdateResult(UpdateState.Available, latest.ToString(), url ?? ReleasesPage, null)
                : new UpdateResult(UpdateState.UpToDate, latest.ToString(), url ?? ReleasesPage, null);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return new UpdateResult(UpdateState.Failed, null, null, "timeout");
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or InvalidOperationException)
        {
            Log.Warn("Update check failed", e);
            return new UpdateResult(UpdateState.Failed, null, null, e.Message);
        }
    }

    /// <summary>"v0.0.8", "0.0.8", "0.0.8-beta" or "0.0.8+abc" → 0.0.8; null when it is no version.</summary>
    public static Version? Parse(string? text)
    {
        var s = Clean(text);
        return Version.TryParse(s, out var v) ? new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision)) : null;
    }

    private static string Clean(string? text)
    {
        var s = (text ?? "").Trim();
        if (s.StartsWith('v') || s.StartsWith('V'))
        {
            s = s[1..];
        }

        var cut = s.IndexOfAny(['-', '+', ' ']);
        if (cut >= 0)
        {
            s = s[..cut];
        }

        return s.Count(c => c == '.') == 0 && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out _) ? s + ".0" : s;
    }
}
