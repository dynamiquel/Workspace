using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Workspace.Core.Backend;
using Workspace.Core.Commands;

namespace Workspace.Core.Services;

/// <summary>
/// P4 Code Review's REST API. The ticket from <c>p4 tickets</c> authenticates every request; a 401 asks for the
/// password once and keeps it in memory only.
/// </summary>
public sealed partial class CodeReviewService(
    IP4Runner runner,
    HttpClient http,
    ILoginPrompt loginPrompt) : ICodeReviewService
{
    private readonly Dictionary<string, string> _passwords = new(StringComparer.Ordinal);
    private readonly Lock _passwordLock = new();

    public async Task<string?> GetCodeReviewUrlAsync(P4Context ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var result = await runner.RunAsync(ctx, P4Commands.CodeReviewUrl(), ct).ConfigureAwait(false);
        var value = result.Records.FirstOrDefault()?.Get("value");
        return string.IsNullOrWhiteSpace(value) ? null : value.TrimEnd('/');
    }

    public async Task<int?> FindReviewAsync(P4Context ctx, int change, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(change);
        var url = await RequireCodeReviewUrlAsync(ctx, ct).ConfigureAwait(false);
        var version = await GetApiVersionAsync(ctx, url, ct).ConfigureAwait(false);
        var reviews = await GetJsonAsync(
            ctx, url, $"/api/{version}/reviews?change[]={change.ToString(CultureInfo.InvariantCulture)}&fields=id", ct)
            .ConfigureAwait(false);
        if (reviews.RootElement.TryGetProperty("reviews", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var review in list.EnumerateArray())
            {
                if (review.TryGetProperty("id", out var id) && TryGetInt32(id, out var number))
                {
                    return number;
                }
            }
        }

        return null;
    }

    public async Task<int> CreateReviewAsync(
        P4Context ctx, int change, string? description, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(change);
        var url = await RequireCodeReviewUrlAsync(ctx, ct).ConfigureAwait(false);
        var version = await GetApiVersionAsync(ctx, url, ct).ConfigureAwait(false);
        var fields = new List<KeyValuePair<string, string>>
        {
            new("change", change.ToString(CultureInfo.InvariantCulture)),
        };
        if (!string.IsNullOrWhiteSpace(description))
        {
            fields.Add(new("description", description));
        }

        using var response = await SendAuthorizedAsync(
            ctx, url, () => new HttpRequestMessage(HttpMethod.Post, url + $"/api/{version}/reviews")
            {
                Content = new FormUrlEncodedContent(fields),
            }, ct).ConfigureAwait(false);
        using var body = await ReadBodyAsync(response, ct).ConfigureAwait(false);
        if (body.RootElement.TryGetProperty("review", out var review)
            && review.TryGetProperty("id", out var id)
            && TryGetInt32(id, out var number))
        {
            return number;
        }

        throw new P4Exception(P4ErrorKind.Generic, "P4 Code Review created no review in its response.");
    }

    public string ReviewUrl(string codeReviewUrl, int reviewId)
    {
        ArgumentException.ThrowIfNullOrEmpty(codeReviewUrl);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(reviewId);
        return $"{codeReviewUrl.TrimEnd('/')}/reviews/{reviewId.ToString(CultureInfo.InvariantCulture)}";
    }

    private async Task<string> RequireCodeReviewUrlAsync(P4Context ctx, CancellationToken ct) =>
        await GetCodeReviewUrlAsync(ctx, ct).ConfigureAwait(false)
        ?? throw new P4Exception(P4ErrorKind.Generic, "This server has no P4 Code Review URL (property P4.Swarm.URL).");

    private async Task<string> GetApiVersionAsync(P4Context ctx, string url, CancellationToken ct)
    {
        using var response = await SendAuthorizedAsync(
            ctx, url, () => new HttpRequestMessage(HttpMethod.Get, url + "/api/version"), ct).ConfigureAwait(false);
        using var body = await ReadBodyAsync(response, ct).ConfigureAwait(false);
        var versions = new List<string>();
        if (body.RootElement.TryGetProperty("apiVersions", out var array) && array.ValueKind == JsonValueKind.Array)
        {
            versions.AddRange(array.EnumerateArray()
                .Select(JsonText)
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .Select(item => NormalizeVersion(item!)));
        }

        if (versions.Contains("v9", StringComparer.OrdinalIgnoreCase))
        {
            return "v9";
        }

        return versions
            .Select(version => (Version: version, Number: VersionNumber(version)))
            .Where(item => item.Number >= 0)
            .OrderByDescending(item => item.Number)
            .Select(item => item.Version)
            .FirstOrDefault()
            ?? throw new P4Exception(P4ErrorKind.Generic, "P4 Code Review reported no supported API version.");
    }

    private async Task<JsonDocument> GetJsonAsync(
        P4Context ctx, string url, string path, CancellationToken ct)
    {
        using var response = await SendAuthorizedAsync(
            ctx, url, () => new HttpRequestMessage(HttpMethod.Get, url + path), ct).ConfigureAwait(false);
        return await ReadBodyAsync(response, ct).ConfigureAwait(false);
    }

    private async Task<HttpResponseMessage> SendAuthorizedAsync(
        P4Context ctx, string url, Func<HttpRequestMessage> request, CancellationToken ct)
    {
        var secret = await GetSecretAsync(ctx, ct).ConfigureAwait(false);
        var response = await SendAsync(ctx, request, secret, ct).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.Unauthorized)
        {
            return response;
        }

        response.Dispose();
        var password = await loginPrompt.RequestPasswordAsync(ctx, "P4 Code Review rejected the Perforce ticket.", ct)
            .ConfigureAwait(false);
        if (password is null)
        {
            throw new P4Exception(P4ErrorKind.Cancelled, "P4 Code Review authentication was cancelled.");
        }

        lock (_passwordLock)
        {
            _passwords[SecretKey(ctx)] = password;
        }

        return await SendAsync(ctx, request, password, ct).ConfigureAwait(false);
    }

    private async Task<HttpResponseMessage> SendAsync(
        P4Context ctx, Func<HttpRequestMessage> request, string secret, CancellationToken ct)
    {
        using var message = request();
        var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{ctx.User}:{secret}"));
        message.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return await http.SendAsync(message, ct).ConfigureAwait(false);
    }

    private async Task<JsonDocument> ReadBodyAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var detail = string.IsNullOrWhiteSpace(text) ? "" : $": {Truncate(text)}";
            throw new P4Exception(P4ErrorKind.Generic,
                $"P4 Code Review returned {(int)response.StatusCode} {response.ReasonPhrase}{detail}");
        }

        try
        {
            return JsonDocument.Parse(text);
        }
        catch (JsonException e)
        {
            throw new P4Exception(P4ErrorKind.ParseError, $"P4 Code Review returned invalid JSON: {e.Message}");
        }
    }

    private async Task<string> GetSecretAsync(P4Context ctx, CancellationToken ct)
    {
        lock (_passwordLock)
        {
            if (_passwords.TryGetValue(SecretKey(ctx), out var password))
            {
                return password;
            }
        }

        var result = await runner.RunAsync(ctx, P4Commands.Tickets(), ct).ConfigureAwait(false);
        var ticket = ParseTicket(result.RawText, ctx.User, ctx.Port);
        return ticket ?? throw new P4Exception(P4ErrorKind.Generic,
            $"No Perforce ticket for {ctx.User}@{ctx.Port}; log in again before using P4 Code Review.");
    }

    private static string? ParseTicket(string rawText, string user, string port)
    {
        string? first = null;
        var expectedHost = StripScheme(port);
        foreach (var line in rawText.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var match = TicketRegex().Match(line);
            if (!match.Success || !string.Equals(match.Groups["user"].Value, user, StringComparison.Ordinal))
            {
                continue;
            }

            var ticket = match.Groups["ticket"].Value;
            if (string.Equals(match.Groups["host"].Value, expectedHost, StringComparison.OrdinalIgnoreCase))
            {
                return ticket;
            }

            first ??= ticket;
        }

        return first;
    }

    private static string StripScheme(string port)
    {
        if (port.StartsWith("ssl:", StringComparison.OrdinalIgnoreCase))
        {
            return port[4..];
        }

        if (port.StartsWith("ssl4:", StringComparison.OrdinalIgnoreCase))
        {
            return port[5..];
        }

        return port;
    }

    private static string? JsonText(JsonElement item) => item.ValueKind switch
    {
        JsonValueKind.String => item.GetString(),
        JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => item.GetRawText(),
        _ => null,
    };

    private static string NormalizeVersion(string value)
    {
        if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
        {
            return "v" + number.ToString(CultureInfo.InvariantCulture);
        }

        return value;
    }

    private static bool TryGetInt32(JsonElement element, out int value)
    {
        if (element.ValueKind == JsonValueKind.Number)
        {
            return element.TryGetInt32(out value);
        }

        if (element.ValueKind == JsonValueKind.String)
        {
            return int.TryParse(element.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out value);
        }

        value = 0;
        return false;
    }

    private static int VersionNumber(string version) =>
        int.TryParse(version.TrimStart('v', 'V'), NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? number
            : -1;

    private static string SecretKey(P4Context ctx) => $"{ctx.Port}|{ctx.User}";

    private static string Truncate(string text) => text.Length <= 300 ? text.Trim() : text[..300].Trim() + "...";

    [GeneratedRegex(@"^\s*(?<host>.+?)\s+\((?<user>[^)]+)\)\s+(?<ticket>\S+)\s*$")]
    private static partial Regex TicketRegex();
}
