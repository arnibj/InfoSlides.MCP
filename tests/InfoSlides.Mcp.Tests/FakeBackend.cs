using System.Net;
using System.Net.Sockets;
using System.Text;

namespace InfoSlides.Mcp.Tests;

/// <summary>
/// Minimal in-process HTTP server standing in for the InfoSlides API, so the MCP server can be
/// exercised end-to-end over stdio without network access.
/// </summary>
public sealed class FakeBackend : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly Dictionary<string, (int Status, string ContentType, byte[] Body)> _routes = new();

    private readonly Dictionary<string, IReadOnlyDictionary<string, string>?> _headers = new();

    public Uri BaseUrl { get; }

    /// <summary>
    /// Every request the server made, in order. <c>Body</c> is the raw request body as UTF-8 text
    /// (empty for bodyless requests) so tests can assert on what was actually put on the wire.
    /// </summary>
    public List<(string Method, string Path, string? Authorization, string Body)> Requests { get; } = [];

    public FakeBackend()
    {
        // "localhost" (not a literal 127.0.0.1) gets a default HTTP.sys URL-ACL reservation for
        // non-admin users on Windows - matches the prefix LoopbackLoginFlow.cs uses in production.
        BaseUrl = new Uri($"http://localhost:{GetFreePort()}/");
        _listener.Prefixes.Add(BaseUrl.ToString());
        _listener.Start();
        _ = Task.Run(LoopAsync);
    }

    public void MapJson(string method, string path, string json, int status = 200) =>
        _routes[$"{method} {path}"] = (status, "application/json", Encoding.UTF8.GetBytes(json));

    /// <summary>Maps a binary answer; <paramref name="headers"/> are added to the response.</summary>
    public void MapBytes(string method, string path, byte[] body, string contentType, IReadOnlyDictionary<string, string>? headers = null)
    {
        _routes[$"{method} {path}"] = (200, contentType, body);
        _headers[$"{method} {path}"] = headers;
    }

    private async Task LoopAsync()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception)
            {
                return;
            }

            var request = context.Request;

            // Read the body before responding — multipart uploads included, since the assertion is
            // only ever "does this substring appear", never a structural parse.
            var body = string.Empty;
            if (request.HasEntityBody)
            {
                using var reader = new StreamReader(request.InputStream, request.ContentEncoding);
                body = await reader.ReadToEndAsync();
            }

            lock (Requests)
            {
                Requests.Add((request.HttpMethod, request.Url!.AbsolutePath, request.Headers["Authorization"], body));
            }

            var response = context.Response;
            if (_routes.TryGetValue($"{request.HttpMethod} {request.Url!.AbsolutePath}", out var route))
            {
                response.StatusCode = route.Status;
                response.ContentType = route.ContentType;
                if (_headers.GetValueOrDefault($"{request.HttpMethod} {request.Url!.AbsolutePath}") is { } extra)
                {
                    foreach (var (name, value) in extra)
                    {
                        response.AddHeader(name, value);
                    }
                }

                await response.OutputStream.WriteAsync(route.Body);
            }
            else
            {
                response.StatusCode = 404;
                var notFound = Encoding.UTF8.GetBytes(
                    """{"error":{"code":"NotFound","message":"No such route in FakeBackend."}}""");
                response.ContentType = "application/json";
                await response.OutputStream.WriteAsync(notFound);
            }

            response.Close();
        }
    }

    private static int GetFreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    public void Dispose()
    {
        try
        {
            _listener.Stop();
            _listener.Close();
        }
        catch (ObjectDisposedException)
        {
        }
        catch (HttpListenerException)
        {
            // On Linux, Close() can throw "Address already in use" while unregistering the prefix when a
            // parallel test class's backend was handed the same free port. The listener is stopped either way.
        }
    }
}
