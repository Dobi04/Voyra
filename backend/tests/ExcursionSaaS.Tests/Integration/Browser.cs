using System.Net.Http.Json;

namespace ExcursionSaaS.Tests.Integration;

/// <summary>
/// Keeps cookies like a browser, but sends every request from a new IP address, so tests of limits per account
/// do not run into the limit per address.
/// </summary>
public sealed class Browser(ApiFactory api)
{
    public Dictionary<string, string> Cookies { get; } = [];

    /// <summary>The Set-Cookie headers of the last response.</summary>
    public List<string> LastSetCookies { get; private set; } = [];

    public Browser Copy()
    {
        var copy = new Browser(api);
        foreach (var (name, value) in Cookies)
            copy.Cookies[name] = value;
        return copy;
    }

    public Task<HttpResponseMessage> Get(string url) => Send(HttpMethod.Get, url, null);

    public Task<HttpResponseMessage> Post(string url, object? body = null) => Send(HttpMethod.Post, url, body ?? new { });

    public async Task<HttpResponseMessage> Send(HttpMethod method, string url, object? body, string? bearer = null)
    {
        using var client = api.CreateApiClient();
        using var request = new HttpRequestMessage(method, url);
        if (body != null)
            request.Content = body as HttpContent ?? JsonContent.Create(body);
        if (Cookies.Count > 0)
            request.Headers.Add("Cookie", string.Join("; ", Cookies.Select(c => $"{c.Key}={c.Value}")));
        if (bearer != null)
            request.Headers.Authorization = new("Bearer", bearer);

        var response = await client.SendAsync(request);
        LastSetCookies = response.Headers.TryGetValues("Set-Cookie", out var headers) ? headers.ToList() : [];
        foreach (var header in LastSetCookies)
        {
            var (name, value) = (header[..header.IndexOf('=')], header[(header.IndexOf('=') + 1)..header.IndexOf(';')]);
            if (value.Length == 0) Cookies.Remove(name);
            else Cookies[name] = value;
        }
        return response;
    }
}
