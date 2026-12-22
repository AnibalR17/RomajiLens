using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace RomajiLens;

internal static class ReleaseChecker
{
    private const string Repository = "AnibalR17/RomajiLens";
    internal const string ReleasePage = "https://github.com/" + Repository + "/releases/latest";
    private const string Endpoint = "https://api.github.com/repos/" + Repository + "/releases/latest";
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(10) };

    internal static Version Installed { get; } =
        Version.Parse(typeof(ReleaseChecker).Assembly.GetName().Version!.ToString(3));

    internal static async Task<Version?> GetLatestAsync(CancellationToken cancellation)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Endpoint);
        request.Headers.UserAgent.ParseAdd($"RomajiLens/{Installed}");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");

        using var response = await Client.SendAsync(request, cancellation).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(cancellation).ConfigureAwait(false));
        if (json.RootElement.ValueKind != JsonValueKind.Object ||
            !json.RootElement.TryGetProperty("tag_name", out var tag) || tag.ValueKind != JsonValueKind.String)
            throw new InvalidDataException("The GitHub release is missing its tag.");

        return ParseVersion(tag.GetString()!);
    }

    internal static Version ParseVersion(string tag)
    {
        var number = tag.StartsWith('v') || tag.StartsWith('V') ? tag[1..] : tag;
        if (!Version.TryParse(number, out var version) || version.Build < 0 ||
            version.Revision >= 0 || version.ToString() != number)
            throw new InvalidDataException("Expected a release tag such as v1.2.3.");
        return version;
    }
}
