using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using InfoSlides.Core.Models;
using InfoSlides.Core.Serialization;

namespace InfoSlides.Core.Api;

/// <summary>
/// Typed client for the InfoSlides agent API (see API-CONTRACT.md). Shared by the CLI verbs and
/// the MCP tools; all JSON flows through the source-generated <see cref="InfoSlidesJsonContext"/>
/// so the client works under Native AOT.
/// </summary>
public sealed class InfoSlidesApiClient
{
    private static readonly MediaTypeHeaderValue JsonMediaType = new("application/json") { CharSet = "utf-8" };

    /// <summary>What <see cref="SendJsonAsync"/> returns for a success without a body.</summary>
    private static readonly JsonElement OkJson = JsonDocument.Parse("""{"ok":true}""").RootElement;

    private readonly HttpClient _http;
    private readonly string? _credential;

    public InfoSlidesApiClient(HttpClient http, Uri baseUrl, string? credential)
    {
        _http = http;
        _http.BaseAddress = baseUrl;
        _credential = string.IsNullOrWhiteSpace(credential) ? null : credential;
    }

    public bool HasCredential => _credential is not null;

    // Tenants & auth

    public Task<ApiResult<CreateTenantResult>> CreateTenantAsync(CreateTenantRequest request, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, "/v1/tenants", Json(request, InfoSlidesJsonContext.Default.CreateTenantRequest),
            InfoSlidesJsonContext.Default.CreateTenantResult, anonymousAllowed: true, idempotent: true, ct);

    public Task<ApiResult<TenantInfo>> GetTenantInfoAsync(CancellationToken ct = default) =>
        SendAsync(HttpMethod.Get, "/v1/tenant", null, InfoSlidesJsonContext.Default.TenantInfo, false, false, ct);

    public Task<ApiResult<OkResult>> ResendVerificationEmailAsync(CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, "/v1/auth/resend-verification", null, InfoSlidesJsonContext.Default.OkResult, false, false, ct);

    public Task<ApiResult<SessionInfo>> ExchangeCliCodeAsync(CliCodeExchangeRequest request, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, "/v1/auth/cli/exchange", Json(request, InfoSlidesJsonContext.Default.CliCodeExchangeRequest),
            InfoSlidesJsonContext.Default.SessionInfo, anonymousAllowed: true, idempotent: false, ct);

    // Slideshows & slides

    public Task<ApiResult<Slideshow>> CreateSlideshowAsync(CreateSlideshowRequest request, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, "/v1/slideshows", Json(request, InfoSlidesJsonContext.Default.CreateSlideshowRequest),
            InfoSlidesJsonContext.Default.Slideshow, false, idempotent: true, ct);

    /// <summary>Lists slideshows (<c>GET /v1/slideshows</c>).</summary>
    /// <param name="q">Optional title filter, case- and accent-insensitive.</param>
    public Task<ApiResult<SlideshowPage>> ListSlideshowsAsync(string? q = null, int? page = null, int? pageSize = null, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Get, "/v1/slideshows" + Query(("q", q), ("page", page?.ToString()), ("pageSize", pageSize?.ToString())), null, InfoSlidesJsonContext.Default.SlideshowPage, false, false, ct);

    public Task<ApiResult<Slideshow>> GetSlideshowAsync(string slideshowId, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Get, $"/v1/slideshows/{Uri.EscapeDataString(slideshowId)}", null,
            InfoSlidesJsonContext.Default.Slideshow, false, false, ct);

    public Task<ApiResult<Slideshow>> UpdateSlideshowAsync(string slideshowId, UpdateSlideshowRequest request, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Patch, $"/v1/slideshows/{Uri.EscapeDataString(slideshowId)}",
            Json(request, InfoSlidesJsonContext.Default.UpdateSlideshowRequest),
            InfoSlidesJsonContext.Default.Slideshow, false, false, ct);

    /// <summary>Deletes a slideshow (<c>DELETE /v1/slideshows/{id}</c>): its schedules go and screens paired to it stop showing it.</summary>
    public Task<ApiResult<OkResult>> DeleteSlideshowAsync(string slideshowId, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Delete, $"/v1/slideshows/{Uri.EscapeDataString(slideshowId)}", null,
            InfoSlidesJsonContext.Default.OkResult, false, false, ct);

    /// <summary>
    /// Replaces a slideshow's <c>.pptx</c> or <c>.pdf</c> (<c>PUT /v1/slideshows/{id}/file</c>),
    /// keeping its media and dynamic slides and settings. Returns the updated slideshow.
    /// </summary>
    /// <param name="slideshowId">The slideshow to replace the file of.</param>
    /// <param name="fileContent">The file's content stream (left open/closed by the caller).</param>
    /// <param name="fileName">The original file name (must end in <c>.pptx</c> or <c>.pdf</c>).</param>
    public Task<ApiResult<Slideshow>> ReplaceSlideshowFileAsync(
        string slideshowId, Stream fileContent, string fileName, CancellationToken ct = default)
    {
        var mediaType = Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".pptx" => "application/vnd.openxmlformats-officedocument.presentationml.presentation",
            ".pdf" => "application/pdf",
            var ext => throw new ArgumentException($"Unsupported file type '{ext}'; expected .pptx or .pdf.", nameof(fileName)),
        };

        var content = new MultipartFormDataContent();
        var filePart = new StreamContent(fileContent);
        filePart.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        content.Add(filePart, "file", fileName);

        return SendAsync(
            HttpMethod.Put, $"/v1/slideshows/{Uri.EscapeDataString(slideshowId)}/file", content,
            InfoSlidesJsonContext.Default.Slideshow, anonymousAllowed: false, idempotent: false, ct);
    }

    public Task<ApiResult<Slideshow>> CloneSlideshowAsync(string slideshowId, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, $"/v1/slideshows/{Uri.EscapeDataString(slideshowId)}/clone", null,
            InfoSlidesJsonContext.Default.Slideshow, false, idempotent: true, ct);

    /// <summary>
    /// Uploads a <c>.pptx</c> or <c>.pdf</c> file and creates a slideshow from it (parses slide
    /// count/native resolution and queues thumbnail/stream rendering server-side).
    /// <c>POST /v1/slideshows/pptx</c> and <c>POST /v1/slideshows/pdf</c> (API-CONTRACT.md §4.2)
    /// hit the same backend handler; this picks the route from the file's extension, which is
    /// also the server's own allow-list (<c>SlideshowUploadValidator</c> in the main repo) —
    /// keep the two in sync rather than growing a second copy of the rule.
    /// </summary>
    /// <param name="fileContent">The file's content stream (left open/closed by the caller).</param>
    /// <param name="fileName">The original file name (must end in <c>.pptx</c> or <c>.pdf</c>).</param>
    /// <param name="title">Optional display name; falls back to the file name server-side.</param>
    public Task<ApiResult<Slideshow>> UploadPptxAsync(
        Stream fileContent, string fileName, string? title, CancellationToken ct = default)
    {
        var (route, mediaType) = Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".pptx" => ("/v1/slideshows/pptx", "application/vnd.openxmlformats-officedocument.presentationml.presentation"),
            ".pdf" => ("/v1/slideshows/pdf", "application/pdf"),
            var ext => throw new ArgumentException($"Unsupported file type '{ext}'; expected .pptx or .pdf.", nameof(fileName)),
        };

        var content = new MultipartFormDataContent();
        var filePart = new StreamContent(fileContent);
        filePart.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        content.Add(filePart, "file", fileName);
        if (!string.IsNullOrWhiteSpace(title))
        {
            content.Add(new StringContent(title), "title");
        }

        return SendAsync(
            HttpMethod.Post, route, content, InfoSlidesJsonContext.Default.Slideshow,
            anonymousAllowed: false, idempotent: true, ct);
    }

    /// <summary>
    /// Uploads a file directly into the tenant's media library (as opposed to
    /// <see cref="AddMediaSlideAsync"/>'s <c>mediaUrl</c>, which downloads from a public URL —
    /// see <c>POST /v1/media</c> in API-CONTRACT.md §4.2). Pass the returned
    /// <see cref="UploadedMedia.Id"/> as <c>mediaAssetId</c> to <see cref="AddMediaSlideRequest"/>.
    /// </summary>
    /// <param name="fileContent">The file's content stream (left open/closed by the caller).</param>
    /// <param name="fileName">The original file name.</param>
    /// <param name="contentType">Best-effort MIME type; the server re-derives the real type from
    /// the file's extension/signature.</param>
    public Task<ApiResult<UploadedMedia>> UploadMediaAsync(
        Stream fileContent, string fileName, string contentType, CancellationToken ct = default)
    {
        var content = new MultipartFormDataContent();
        var filePart = new StreamContent(fileContent);
        filePart.Headers.ContentType = new MediaTypeHeaderValue(
            string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType);
        content.Add(filePart, "file", fileName);

        return SendAsync(
            HttpMethod.Post, "/v1/media", content, InfoSlidesJsonContext.Default.UploadedMedia,
            anonymousAllowed: false, idempotent: true, ct);
    }

    /// <summary>
    /// Adds a slide rendered from a heading, text and a background colour or image, with no AI
    /// (<c>POST /v1/slideshows/{id}/slides/design</c>).
    /// </summary>
    /// <param name="slideshowId">The slideshow to add the slide to.</param>
    /// <param name="request">The slide's text, background, layout, position and duration.</param>
    /// <param name="ct">Cancellation token.</param>
    public Task<ApiResult<DesignedSlide>> AddDesignedSlideAsync(string slideshowId, AddDesignedSlideRequest request, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, $"/v1/slideshows/{Uri.EscapeDataString(slideshowId)}/slides/design",
            Json(request, InfoSlidesJsonContext.Default.AddDesignedSlideRequest),
            InfoSlidesJsonContext.Default.DesignedSlide, false, idempotent: true, ct);

    public Task<ApiResult<Slide>> AddMediaSlideAsync(string slideshowId, AddMediaSlideRequest request, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, $"/v1/slideshows/{Uri.EscapeDataString(slideshowId)}/slides",
            Json(request, InfoSlidesJsonContext.Default.AddMediaSlideRequest),
            InfoSlidesJsonContext.Default.Slide, false, idempotent: true, ct);

    /// <summary>
    /// Creates a template-driven dynamic slide in an existing slideshow (see
    /// <c>POST /v1/slideshows/{id}/slides/dynamic</c> in API-CONTRACT.md §4.2). For a push
    /// template the result carries the new Push source's <see cref="Slide.SourceId"/> (and, with
    /// <see cref="AddDynamicSlideRequest.CreatePushKey"/>, a <see cref="Slide.PushKey"/>); push data
    /// with <see cref="PushSourceDataAsync"/>. Other templates take data via <see cref="UpdateSourceAsync"/>.
    /// </summary>
    public Task<ApiResult<Slide>> AddDynamicSlideAsync(string slideshowId, AddDynamicSlideRequest request, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, $"/v1/slideshows/{Uri.EscapeDataString(slideshowId)}/slides/dynamic",
            Json(request, InfoSlidesJsonContext.Default.AddDynamicSlideRequest),
            InfoSlidesJsonContext.Default.Slide, false, idempotent: true, ct);

    public Task<ApiResult<Slide>> SetSlideConditionsAsync(
        string slideId, IReadOnlyList<SlideCondition> conditions, string? mode = null, string? match = null,
        CancellationToken ct = default) =>
        SendAsync(HttpMethod.Put, $"/v1/slides/{Uri.EscapeDataString(slideId)}/conditions",
            Json(new SetConditionsRequest(conditions, mode, match), InfoSlidesJsonContext.Default.SetConditionsRequest),
            InfoSlidesJsonContext.Default.Slide, false, false, ct);

    /// <summary>
    /// Changes one slide (<c>PATCH /v1/slides/{id}</c>): its duration, whether it is hidden and, for a
    /// dynamic slide, its template, source, data and countdown. Returns the slide as it now stands.
    /// </summary>
    public Task<ApiResult<Slide>> UpdateSlideAsync(string slideId, UpdateSlideRequest request, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Patch, $"/v1/slides/{Uri.EscapeDataString(slideId)}",
            Json(request, InfoSlidesJsonContext.Default.UpdateSlideRequest),
            InfoSlidesJsonContext.Default.Slide, false, false, ct);

    /// <summary>Removes one slide from its slideshow (<c>DELETE /v1/slides/{id}</c>); a condition on it goes too.</summary>
    public Task<ApiResult<OkResult>> DeleteSlideAsync(string slideId, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Delete, $"/v1/slides/{Uri.EscapeDataString(slideId)}", null,
            InfoSlidesJsonContext.Default.OkResult, false, false, ct);

    /// <summary>Lists the workspace's content sources (<c>GET /v1/sources</c>): ids to pick ticker sources from.</summary>
    public Task<ApiResult<List<Source>>> ListSourcesAsync(CancellationToken ct = default) =>
        SendAsync(HttpMethod.Get, "/v1/sources", null, InfoSlidesJsonContext.Default.ListSource, false, false, ct);

    public Task<ApiResult<OkResult>> UpdateSourceAsync(string slideId, JsonElement payload, bool dryRun = false, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post,
            $"/v1/slides/{Uri.EscapeDataString(slideId)}/source{(dryRun ? "?dryRun=true" : "")}",
            Json(payload, InfoSlidesJsonContext.Default.JsonElement),
            InfoSlidesJsonContext.Default.OkResult, false, false, ct);

    /// <summary>
    /// Pushes a JSON object to a Push source (<c>POST /v1/sources/{id}/data</c>). It is checked
    /// against every template the source feeds and stored as its latest data. A push-only key bound
    /// to the source may call this.
    /// </summary>
    public Task<ApiResult<PushReceived>> PushSourceDataAsync(string sourceId, JsonElement payload, bool dryRun = false, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post,
            $"/v1/sources/{Uri.EscapeDataString(sourceId)}/data{(dryRun ? "?dryRun=true" : "")}",
            Json(payload, InfoSlidesJsonContext.Default.JsonElement),
            InfoSlidesJsonContext.Default.PushReceived, false, false, ct);

    /// <summary>Reads a Push source's state: when data last arrived and whether its slides show it.</summary>
    public Task<ApiResult<PushSourceStatus>> GetSourceStatusAsync(string sourceId, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Get, $"/v1/sources/{Uri.EscapeDataString(sourceId)}", null,
            InfoSlidesJsonContext.Default.PushSourceStatus, false, false, ct);

    /// <summary>Creates a push-only key bound to a Push source (<c>POST /v1/sources/{id}/keys</c>).</summary>
    public Task<ApiResult<PushKey>> CreateSourceKeyAsync(string sourceId, string? name = null, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, $"/v1/sources/{Uri.EscapeDataString(sourceId)}/keys",
            Json(new CreatePushKeyRequest(name), InfoSlidesJsonContext.Default.CreatePushKeyRequest),
            InfoSlidesJsonContext.Default.PushKey, false, false, ct);

    public Task<byte[]> GetSlidePreviewPngAsync(string slideId, CancellationToken ct = default) =>
        GetPngAsync(HttpMethod.Get, $"/v1/slides/{Uri.EscapeDataString(slideId)}/preview.png", null, ct);

    /// <summary>
    /// Calls an endpoint that answers with raw <c>image/png</c> bytes (slide preview, a screen's
    /// <c>now.png</c>, <c>POST /v1/templates/preview</c>).
    /// </summary>
    /// <param name="method">HTTP method.</param>
    /// <param name="path">Path including any query string.</param>
    /// <param name="body">Optional JSON body.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The PNG bytes.</returns>
    public async Task<byte[]> GetPngAsync(HttpMethod method, string path, JsonNode? body = null, CancellationToken ct = default) =>
        (await SendPngAsync(method, path, body, ct).ConfigureAwait(false)).Png;

    /// <summary>
    /// Fetches a screen's <c>now.png</c> together with the <c>X-Slideshow-Id</c> and <c>X-Slide-Id</c> response
    /// headers that say which slide it shows.
    /// </summary>
    /// <param name="deviceId">The screen.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The PNG bytes and the two ids (null when the API sent no header).</returns>
    public Task<PngResponse> GetNowPngAsync(string deviceId, CancellationToken ct = default) =>
        SendPngAsync(HttpMethod.Get, $"/v1/devices/{Uri.EscapeDataString(deviceId)}/now.png", null, ct);

    /// <summary>A PNG answer plus the ids of the slideshow and slide it shows, when the API names them.</summary>
    /// <param name="Png">The image bytes.</param>
    /// <param name="SlideshowId">The <c>X-Slideshow-Id</c> header.</param>
    /// <param name="SlideId">The <c>X-Slide-Id</c> header.</param>
    public sealed record PngResponse(byte[] Png, string? SlideshowId, string? SlideId);

    private async Task<PngResponse> SendPngAsync(HttpMethod method, string path, JsonNode? body, CancellationToken ct)
    {
        StringContent? content = null;
        if (body is not null)
        {
            content = new StringContent(body.ToJsonString(), Encoding.UTF8);
            content.Headers.ContentType = JsonMediaType;
        }

        using var request = CreateRequest(method, path, content, anonymousAllowed: false, idempotent: false);
        using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw await ReadErrorAsync(response, ct).ConfigureAwait(false);
        }

        return new PngResponse(
            await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false),
            response.Headers.TryGetValues("X-Slideshow-Id", out var show) ? show.FirstOrDefault() : null,
            response.Headers.TryGetValues("X-Slide-Id", out var slide) ? slide.FirstOrDefault() : null);
    }

    /// <summary>
    /// Shows a photo or video on a screen (<c>POST /v1/devices/{id}/show</c>): sends either the file
    /// itself or a <c>mediaUrl</c> as multipart form data.
    /// </summary>
    /// <param name="deviceId">The screen.</param>
    /// <param name="file">The file to upload, or null when <paramref name="mediaUrl"/> is given.</param>
    /// <param name="fileName">Name of the uploaded file.</param>
    /// <param name="contentType">Best-effort MIME type of the file.</param>
    /// <param name="mediaUrl">Public address to download instead of uploading a file.</param>
    /// <param name="until">Optional end time; the server defaults to 30 minutes.</param>
    /// <param name="caption">Optional name for the one-slide slideshow.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The API's <c>data</c>: the ids and the status link.</returns>
    public Task<ApiResult<JsonElement>> ShowOnDeviceAsync(
        string deviceId, Stream? file, string? fileName, string? contentType, string? mediaUrl,
        string? until, string? caption, CancellationToken ct = default)
    {
        var content = new MultipartFormDataContent();
        if (file is not null)
        {
            var filePart = new StreamContent(file);
            filePart.Headers.ContentType = new MediaTypeHeaderValue(
                string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType);
            content.Add(filePart, "file", fileName ?? "media");
        }

        foreach (var (name, value) in new[] { ("mediaUrl", mediaUrl), ("until", until), ("caption", caption) })
        {
            if (!string.IsNullOrEmpty(value))
            {
                content.Add(new StringContent(value), name);
            }
        }

        return SendAsync(HttpMethod.Post, $"/v1/devices/{Uri.EscapeDataString(deviceId)}/show", content,
            InfoSlidesJsonContext.Default.JsonElement, false, idempotent: true, ct);
    }

    // Gallery

    public Task<ApiResult<List<GalleryItem>>> ListGalleryAsync(CancellationToken ct = default) =>
        SendAsync(HttpMethod.Get, "/v1/gallery", null, InfoSlidesJsonContext.Default.ListGalleryItem, false, false, ct);

    public Task<ApiResult<Slideshow>> CloneGalleryItemAsync(string galleryItemId, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, $"/v1/gallery/{Uri.EscapeDataString(galleryItemId)}/clone", null,
            InfoSlidesJsonContext.Default.Slideshow, false, idempotent: true, ct);

    // Templates

    public Task<ApiResult<Template>> CreateTemplateAsync(CreateTemplateRequest request, bool dryRun = false, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, $"/v1/templates{(dryRun ? "?dryRun=true" : "")}",
            Json(request, InfoSlidesJsonContext.Default.CreateTemplateRequest),
            InfoSlidesJsonContext.Default.Template, false, idempotent: true, ct);

    public Task<ApiResult<List<Template>>> ListTemplatesAsync(CancellationToken ct = default) =>
        SendAsync(HttpMethod.Get, "/v1/templates", null, InfoSlidesJsonContext.Default.ListTemplate, false, false, ct);

    public Task<ApiResult<Template>> GetTemplateAsync(string templateId, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Get, $"/v1/templates/{Uri.EscapeDataString(templateId)}", null,
            InfoSlidesJsonContext.Default.Template, false, false, ct);

    // Devices, schedules & streams

    public Task<ApiResult<Device>> CreateDeviceAsync(CreateDeviceRequest request, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, "/v1/devices", Json(request, InfoSlidesJsonContext.Default.CreateDeviceRequest),
            InfoSlidesJsonContext.Default.Device, false, idempotent: true, ct);

    /// <summary>Lists screens (<c>GET /v1/devices</c>).</summary>
    /// <param name="q">Optional name filter, case- and accent-insensitive.</param>
    /// <param name="near">Optional <c>lat,lon</c>: sorts screens with a saved location nearest-first.</param>
    public Task<ApiResult<List<Device>>> ListDevicesAsync(string? q = null, string? near = null, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Get, "/v1/devices" + Query(("q", q), ("near", near)), null,
            InfoSlidesJsonContext.Default.ListDevice, false, false, ct);

    public Task<ApiResult<DeviceStatus>> GetDeviceStatusAsync(string deviceId, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Get, $"/v1/devices/{Uri.EscapeDataString(deviceId)}/status", null,
            InfoSlidesJsonContext.Default.DeviceStatus, false, false, ct);

    public Task<ApiResult<Schedule>> AssignScheduleAsync(string deviceId, AssignScheduleRequest request, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, $"/v1/devices/{Uri.EscapeDataString(deviceId)}/schedule",
            Json(request, InfoSlidesJsonContext.Default.AssignScheduleRequest),
            InfoSlidesJsonContext.Default.Schedule, false, false, ct);

    public Task<ApiResult<StreamLink>> GetStreamLinkAsync(string deviceId, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Get, $"/v1/devices/{Uri.EscapeDataString(deviceId)}/stream", null,
            InfoSlidesJsonContext.Default.StreamLink, false, false, ct);

    // API keys & billing

    public Task<ApiResult<CreateApiKeyResult>> CreateApiKeyAsync(CreateApiKeyRequest request, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, "/v1/apikeys", Json(request, InfoSlidesJsonContext.Default.CreateApiKeyRequest),
            InfoSlidesJsonContext.Default.CreateApiKeyResult, false, idempotent: true, ct);

    public Task<ApiResult<List<ApiKeyInfo>>> ListApiKeysAsync(CancellationToken ct = default) =>
        SendAsync(HttpMethod.Get, "/v1/apikeys", null, InfoSlidesJsonContext.Default.ListApiKeyInfo, false, false, ct);

    public Task<ApiResult<OkResult>> RevokeApiKeyAsync(string keyId, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Delete, $"/v1/apikeys/{Uri.EscapeDataString(keyId)}", null,
            InfoSlidesJsonContext.Default.OkResult, false, false, ct);

    public Task<ApiResult<CheckoutLink>> CreateCheckoutAsync(CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, "/v1/billing/checkout", null, InfoSlidesJsonContext.Default.CheckoutLink, false, false, ct);

    // Pass-through JSON

    /// <summary>
    /// Calls a <c>/v1</c> endpoint and returns its <c>data</c> unchanged. The newer endpoints
    /// (pairings, play, takeovers, schedule entries, play time, team, sources, tenant settings) go
    /// through here so a field the API adds reaches the agent without a model change in this repo.
    /// A success with no body (204) returns <c>{"ok":true}</c>.
    /// </summary>
    /// <param name="method">HTTP method.</param>
    /// <param name="path">Path including any query string; build it with <see cref="Query"/>.</param>
    /// <param name="body">Optional JSON body.</param>
    /// <param name="idempotent">True to send an <c>Idempotency-Key</c> (creating calls).</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The response's <c>data</c> and warnings.</returns>
    public Task<ApiResult<JsonElement>> SendJsonAsync(
        HttpMethod method, string path, JsonNode? body = null, bool idempotent = false, CancellationToken ct = default)
    {
        StringContent? content = null;
        if (body is not null)
        {
            content = new StringContent(body.ToJsonString(), Encoding.UTF8);
            content.Headers.ContentType = JsonMediaType;
        }

        return SendAsync(method, path, content, InfoSlidesJsonContext.Default.JsonElement, false, idempotent, ct);
    }

    /// <summary>Sends one file as a multipart <c>file</c> part and returns the API's <c>data</c> as raw JSON.</summary>
    /// <param name="method">HTTP method.</param>
    /// <param name="path">Route under the base URL, query string included.</param>
    /// <param name="file">The file content.</param>
    /// <param name="fileName">Name of the uploaded file.</param>
    /// <param name="contentType">Best-effort MIME type of the file.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The API's <c>data</c> and warnings.</returns>
    public Task<ApiResult<JsonElement>> SendFileAsync(
        HttpMethod method, string path, Stream file, string fileName, string contentType, CancellationToken ct = default)
    {
        var content = new MultipartFormDataContent();
        var filePart = new StreamContent(file);
        filePart.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        content.Add(filePart, "file", fileName);
        return SendAsync(method, path, content, InfoSlidesJsonContext.Default.JsonElement, false, idempotent: true, ct);
    }

    /// <summary>Builds a query string from the pairs whose value is not null or empty.</summary>
    /// <param name="pairs">Name and value pairs; values are URL-escaped.</param>
    /// <returns><c>?a=1&amp;b=2</c>, or an empty string when nothing is set.</returns>
    public static string Query(params (string Name, string? Value)[] pairs)
    {
        var set = pairs.Where(p => !string.IsNullOrEmpty(p.Value))
            .Select(p => $"{p.Name}={Uri.EscapeDataString(p.Value!)}")
            .ToList();
        return set.Count == 0 ? "" : "?" + string.Join('&', set);
    }

    // Plumbing

    private static StringContent Json<TBody>(TBody body, JsonTypeInfo<TBody> typeInfo)
    {
        var content = new StringContent(JsonSerializer.Serialize(body, typeInfo), Encoding.UTF8);
        content.Headers.ContentType = JsonMediaType;
        return content;
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, string path, HttpContent? content, bool anonymousAllowed, bool idempotent)
    {
        if (_credential is null && !anonymousAllowed)
        {
            throw new MissingCredentialException();
        }

        var request = new HttpRequestMessage(method, path) { Content = content };
        if (_credential is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _credential);
        }

        if (idempotent)
        {
            request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));
        }

        return request;
    }

    private async Task<ApiResult<T>> SendAsync<T>(
        HttpMethod method,
        string path,
        HttpContent? content,
        JsonTypeInfo<T> responseType,
        bool anonymousAllowed,
        bool idempotent,
        CancellationToken ct)
    {
        using var request = CreateRequest(method, path, content, anonymousAllowed, idempotent);
        using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            throw ParseError(response.StatusCode, body);
        }

        return ParseEnvelope(response.StatusCode, body, responseType);
    }

    private static ApiResult<T> ParseEnvelope<T>(System.Net.HttpStatusCode status, string body, JsonTypeInfo<T> responseType)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
        }
        catch (JsonException e)
        {
            throw new ApiException("InvalidResponse", $"The server returned malformed JSON: {e.Message}", status);
        }

        using (doc)
        {
            var root = doc.RootElement;
            var warnings = ReadWarnings(root);
            JsonElement? undo = root.ValueKind == JsonValueKind.Object &&
                root.TryGetProperty("undo", out var u) && u.ValueKind == JsonValueKind.Object
                ? u.Clone() : null;

            if (root.ValueKind == JsonValueKind.Object &&
                root.TryGetProperty("data", out var data) &&
                data.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
            {
                var payload = data.Deserialize(responseType)
                    ?? throw new ApiException("InvalidResponse", "The server returned an empty data payload.", status);
                return new ApiResult<T>(payload, warnings, undo);
            }

            if (OkResult.Instance is T ok)
            {
                return new ApiResult<T>(ok, warnings, undo);
            }

            if (typeof(T) == typeof(JsonElement))
            {
                return new ApiResult<T>((T)(object)OkJson.Clone(), warnings, undo);
            }

            throw new ApiException("InvalidResponse", "The server response is missing the data payload.", status);
        }
    }

    private static IReadOnlyList<ApiWarning> ReadWarnings(JsonElement root) =>
        root.ValueKind == JsonValueKind.Object &&
        root.TryGetProperty("warnings", out var warnings) && warnings.ValueKind == JsonValueKind.Array
            ? warnings.Deserialize(InfoSlidesJsonContext.Default.ListApiWarning) ?? []
            : [];

    private static async Task<ApiException> ReadErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return ParseError(response.StatusCode, body);
    }

    private static ApiException ParseError(System.Net.HttpStatusCode status, string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("error", out var error) &&
                error.ValueKind == JsonValueKind.Object)
            {
                var code = error.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String
                    ? c.GetString()! : "UnknownError";
                var message = error.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String
                    ? m.GetString()! : $"The server returned HTTP {(int)status}.";
                JsonElement? details = error.TryGetProperty("details", out var d) ? d.Clone() : null;
                return new ApiException(code, message, status, details);
            }
        }
        catch (JsonException)
        {
            // Fall through to the generic error below.
        }

        return new ApiException("HttpError", $"The server returned HTTP {(int)status}.", status);
    }
}
