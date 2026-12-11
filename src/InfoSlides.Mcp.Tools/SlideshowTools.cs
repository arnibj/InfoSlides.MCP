using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using InfoSlides.Core.Api;
using InfoSlides.Core.Models;
using InfoSlides.Core.Serialization;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace InfoSlides.Mcp.Tools;

[McpServerToolType]
public sealed class SlideshowTools(InfoSlidesApiClient api)
{
    [McpServerTool(Name = "create_slideshow", Title = "Create slideshow", ReadOnly = false, Destructive = false, OpenWorld = false, Idempotent = false)]
    [Description("Create the content that will play on a screen — the lunch menu, this week's offers, " +
                 "opening hours, staff notices, a welcome message for a hotel lobby. A slideshow is a " +
                 "deck of slides that loops on the display. Resolution defaults to 1920x1080 for a " +
                 "normal wall-mounted TV; use 1080x1920 for a portrait screen standing on its end, " +
                 "which is common for menu boards and shop windows. Slides can be added inline here, or " +
                 "left out to start with an empty slideshow and added later with add_media_slide or " +
                 "add_designed_slide.")]
    public Task<CallToolResult> CreateSlideshow(
        [Description("What this content is, e.g. 'Lunch menu' or 'Reception welcome screen'.")] string title,
        [Description("Screen width in pixels (default 1920 — landscape TV).")] int width = 1920,
        [Description("Screen height in pixels (default 1080 — landscape TV).")] int height = 1080,
        [Description("Optional initial slides (mediaUrl and/or templateId, optional durationSeconds).")]
        List<NewSlide>? slides = null,
        CancellationToken ct = default) =>
        ToolResults.Execute(
            () => api.CreateSlideshowAsync(new CreateSlideshowRequest(title, new Resolution(width, height), slides), ct),
            InfoSlidesJsonContext.Default.Slideshow);

    [McpServerTool(Name = "update_slideshow", Title = "Update slideshow settings", ReadOnly = false, Destructive = true, OpenWorld = false, Idempotent = true)]
    [Description("Change what is already playing on a screen: rename it, switch it between landscape " +
                 "and portrait, reorder the slides, turn the news ticker or the on-screen clock on or " +
                 "off, make every slide show for the same number of seconds, or force how it plays. " +
                 "Pass slideOrder as the complete list of slide ids in the sequence you want them " +
                 "shown. playbackMode overrides the usual rendered-video stream with a smooth HTML/CSS " +
                 "loop (or back again) for this one slideshow; pass \"inherit\" to drop the override and " +
                 "go back to whatever the workspace normally uses. Only what you pass changes. The " +
                 "screen picks the change up after a re-render: read the slideshow with get_slideshow " +
                 "until renderStatus is Completed before telling the person it is live.")]
    public Task<CallToolResult> UpdateSlideshow(
        [Description("Id of the slideshow to update.")] string slideshowId,
        [Description("New title, if changing.")] string? title = null,
        [Description("New width in pixels, if changing (requires height too).")] int? width = null,
        [Description("New height in pixels, if changing (requires width too).")] int? height = null,
        [Description("Complete ordered list of slide ids, if reordering.")] List<string>? slideOrder = null,
        [Description("\"VideoStream\" or \"Html\" to force how this slideshow plays; \"inherit\" to " +
                     "clear the override and fall back to the workspace default; omit to leave the " +
                     "current setting untouched.")]
        string? playbackMode = null,
        [Description("How many seconds each slide shows unless it has its own duration, 1 to 300. " +
                     "\"Make every slide show 15 seconds\" is this.")]
        int? defaultDurationSeconds = null,
        [Description("true shows the news ticker along the bottom of the screen, false turns it off " +
                     "(and clears its sources).")]
        bool? tickerEnabled = null,
        [Description("Content sources whose headlines scroll in the ticker (ids from list_sources).")]
        List<string>? tickerSourceIds = null,
        [Description("true shows the on-screen clock, false hides it.")] bool? clockEnabled = null,
        [Description("Where the clock sits: TopLeft, TopRight, BottomLeft or BottomRight.")] string? clockPosition = null,
        [Description("Whether the date shows under the time.")] bool? clockShowDate = null,
        [Description("Clock background as a hex colour, e.g. #000000 or #00000080.")] string? clockBackgroundColor = null,
        [Description("Clock text as a hex colour, e.g. #ffffff.")] string? clockTextColor = null,
        [Description("Whether other slideshows in the workspace may import slides from this one.")] bool? shared = null,
        CancellationToken ct = default)
    {
        if (width.HasValue != height.HasValue)
        {
            return Task.FromResult(ToolResults.ValidationError("Provide width and height together."));
        }

        var resolution = width.HasValue ? new Resolution(width.Value, height!.Value) : null;
        var ticker = tickerEnabled is null && tickerSourceIds is null ? null : new Ticker(tickerEnabled, tickerSourceIds);
        var clock = clockEnabled is null && clockPosition is null && clockShowDate is null
                    && clockBackgroundColor is null && clockTextColor is null
            ? null
            : new Clock(clockEnabled, clockPosition, clockShowDate, clockBackgroundColor, clockTextColor);
        return ToolResults.Execute(
            () => api.UpdateSlideshowAsync(
                slideshowId,
                new UpdateSlideshowRequest(title, resolution, slideOrder, playbackMode, defaultDurationSeconds, ticker, clock, shared),
                ct),
            InfoSlidesJsonContext.Default.Slideshow);
    }

    [McpServerTool(Name = "delete_slideshow", Title = "Delete slideshow", ReadOnly = false, Destructive = true, OpenWorld = false, Idempotent = true)]
    [Description("Delete a slideshow: the old lunch menu, a campaign that has ended, a test " +
                 "deck. Its schedules are removed and any screen playing it stops " +
                 "showing it at its next check-in. The result's undo brings it back with its schedules and " +
                 "screens within 24 hours, and after that restore_slideshow brings back the slideshow alone. " +
                 "Confirm with the person first unless they clearly asked for it. " +
                 "To take one slide out, use delete_slide or hide it with update_slide instead.")]
    public Task<CallToolResult> DeleteSlideshow(
        [Description("Id of the slideshow to delete.")] string slideshowId,
        CancellationToken ct = default) =>
        ToolResults.Execute(() => api.DeleteSlideshowAsync(slideshowId, ct), InfoSlidesJsonContext.Default.OkResult);

    [McpServerTool(Name = "restore_slideshow", Title = "Restore deleted slideshow", ReadOnly = false, Destructive = false, OpenWorld = false, Idempotent = true)]
    [Description("Bring back a deleted slideshow with its slides and settings. Its schedules and the screens that " +
                 "played it are not brought back, so assign it to a screen again. Find the id with get_audit_trail " +
                 "(action SlideshowDeleted, entityId). Deleted slideshows are removed for good after 90 days. Fails " +
                 "when the plan's slideshow limit is full.")]
    public Task<CallToolResult> RestoreSlideshow(
        [Description("Id of the deleted slideshow.")] string slideshowId,
        CancellationToken ct = default) =>
        ToolResults.Json(() => api.SendJsonAsync(HttpMethod.Post, $"/v1/slideshows/{Uri.EscapeDataString(slideshowId)}/undelete", ct: ct));

    [McpServerTool(Name = "import_google_slides", Title = "Import Google Slides", ReadOnly = false, Destructive = false, OpenWorld = true, Idempotent = false)]
    [Description("Make a slideshow from a Google Slides presentation. Needs a short-lived Google access token with " +
                 "Drive read access to that file (from a Google sign-in you run with the drive.readonly scope); it is " +
                 "used for this one call and never stored. Give fileId or the presentation url. Google exports at " +
                 "most 10 MB. Counts against the plan's slideshow limit. Without a token, ask the person to download " +
                 "the presentation as PDF or PowerPoint and use upload_pptx instead.")]
    public Task<CallToolResult> ImportGoogleSlides(
        [Description("Google access token with Drive read access to the file.")] string accessToken,
        [Description("The Google Drive file id; omit when giving url.")] string? fileId = null,
        [Description("The presentation address, e.g. https://docs.google.com/presentation/d/.../edit.")] string? url = null,
        [Description("Title for the slideshow; the Google file name when omitted.")] string? title = null,
        CancellationToken ct = default)
    {
        if ((fileId is null) == (url is null))
        {
            return Task.FromResult(ToolResults.ValidationError("Give fileId or url, not both."));
        }

        return ToolResults.Json(() => api.SendJsonAsync(HttpMethod.Post, "/v1/slideshows/import/google",
            ToolResults.Body(("fileId", fileId), ("url", url), ("accessToken", accessToken), ("title", title)), idempotent: true, ct));
    }

    [McpServerTool(Name = "list_shared_slideshows", Title = "List shared slideshows", ReadOnly = true, Destructive = false, OpenWorld = false, Idempotent = true)]
    [Description("List the workspace's shared slideshows with id, title, slideCount and importableSlideNumbers (the " +
                 "pages that can be copied), to pick a page for import_slide. excludeId leaves one out, usually the " +
                 "slideshow that will receive the page.")]
    public Task<CallToolResult> ListSharedSlideshows(
        [Description("A slideshow to leave out of the list.")] string? excludeId = null,
        CancellationToken ct = default) =>
        ToolResults.Json(() => api.SendJsonAsync(HttpMethod.Get, "/v1/slideshows/shared" + InfoSlidesApiClient.Query(("excludeId", excludeId)), ct: ct));

    [McpServerTool(Name = "import_slide", Title = "Copy slide from shared slideshow", ReadOnly = false, Destructive = false, OpenWorld = false, Idempotent = false)]
    [Description("Copy one page of a shared slideshow to the end of this slideshow. Both must come from a " +
                 "PowerPoint or PDF file; slideNumber must be one of the source's importableSlideNumbers from " +
                 "list_shared_slideshows. The copy does not change when the source does. There is no undo: remove " +
                 "the page with delete_slide.")]
    public Task<CallToolResult> ImportSlide(
        [Description("The slideshow that receives the page.")] string slideshowId,
        [Description("The shared slideshow to copy from.")] string sourceSlideshowId,
        [Description("The page number to copy.")] int slideNumber,
        CancellationToken ct = default) =>
        ToolResults.Json(() => api.SendJsonAsync(HttpMethod.Post, $"/v1/slideshows/{Uri.EscapeDataString(slideshowId)}/slides/import",
            ToolResults.Body(("sourceSlideshowId", sourceSlideshowId), ("slideNumber", slideNumber)), idempotent: true, ct));

    [McpServerTool(Name = "replace_slideshow_file", Title = "Replace slideshow file", ReadOnly = false, Destructive = true, OpenWorld = false, Idempotent = true)]
    [Description("Swap the PowerPoint or PDF behind an existing slideshow for a new version, so " +
                 "\"replace the lobby presentation with this new PowerPoint\" keeps the same slideshow, " +
                 "the same screens and the same schedule. Photos, videos and live-data slides the " +
                 "slideshow already has are kept. Read it back with get_slideshow to check the pages. " +
                 "The screen updates once the re-render finishes (renderStatus: Completed).")]
    public async Task<CallToolResult> ReplaceSlideshowFile(
        [Description("Id of the slideshow whose file to replace.")] string slideshowId,
        [Description("Absolute path to the new .pptx or .pdf file on disk.")] string filePath,
        CancellationToken ct = default)
    {
        if (LocalUploadFiles.Problem(filePath, LocalUploadFiles.Slideshows) is { } problem)
        {
            return ToolResults.ValidationError(problem);
        }

        await using var stream = File.OpenRead(filePath);
        return await ToolResults.Execute(
            () => api.ReplaceSlideshowFileAsync(slideshowId, stream, Path.GetFileName(filePath), ct),
            InfoSlidesJsonContext.Default.Slideshow);
    }

    [McpServerTool(Name = "list_slideshows", Title = "List slideshows", ReadOnly = true, Destructive = false, OpenWorld = false, Idempotent = true)]
    [Description("See everything this workspace can put on a screen, with the shape (landscape or " +
                 "portrait) each one is built for, whether its latest render has finished " +
                 "(renderStatus) and how many screens are playing it (screenCount). Use it to find the " +
                 "id of existing content before editing it or assigning it to a display; to go from a " +
                 "screen's name to its content, list_devices shows what each screen is playing. q " +
                 "filters by title (\"q1\" finds \"Q1 Results 2026\"). The answer has items and total: " +
                 "when total is more than the items returned, ask for the next page.")]
    public Task<CallToolResult> ListSlideshows(
        [Description("Optional title filter, case- and accent-insensitive.")] string? q = null,
        [Description("Page number, from 1.")] int? page = null,
        [Description("Items per page, 1 to 100 (default 50).")] int? pageSize = null,
        CancellationToken ct = default) =>
        ToolResults.Execute(() => api.ListSlideshowsAsync(q, page, pageSize, ct), InfoSlidesJsonContext.Default.SlideshowPage);

    [McpServerTool(Name = "get_slideshow", Title = "Get slideshow details", ReadOnly = true, Destructive = false, OpenWorld = false, Idempotent = true)]
    [Description("Look inside one piece of screen content: every slide (its type, whether it is " +
                 "hidden, how long it is shown, a thumbnailUrl, and every rule about when it appears), " +
                 "the order they play in, the ticker, clock and default duration, which screens are " +
                 "playing it (screens, each with a playerUrl to hand to the person) and renderStatus. " +
                 "Use this before editing so you know what is already there, and again after an edit: " +
                 "the change is on the screen once renderStatus is Completed. To look at a slide, " +
                 "call preview_slide.")]
    public Task<CallToolResult> GetSlideshow(
        [Description("Id of the slideshow.")] string slideshowId,
        CancellationToken ct = default) =>
        ToolResults.Execute(() => api.GetSlideshowAsync(slideshowId, ct), InfoSlidesJsonContext.Default.Slideshow);

    [McpServerTool(Name = "clone_slideshow", Title = "Clone slideshow", ReadOnly = false, Destructive = false, OpenWorld = false, Idempotent = false)]
    [Description("Copy an existing deck so it can be customised without touching the original — or, " +
                 "with fromGallery=true, start from a ready-made professional design instead of a " +
                 "blank screen. Cloning from the gallery is the fastest way to get something " +
                 "presentable on a TV; call list_gallery first to see what is available.")]
    public Task<CallToolResult> CloneSlideshow(
        [Description("Id of the source slideshow, or gallery item id when fromGallery=true.")] string sourceId,
        [Description("Clone a ready-made gallery design instead of the workspace's own slideshow.")] bool fromGallery = false,
        CancellationToken ct = default) =>
        ToolResults.Execute(
            () => fromGallery ? api.CloneGalleryItemAsync(sourceId, ct) : api.CloneSlideshowAsync(sourceId, ct),
            InfoSlidesJsonContext.Default.Slideshow);

    [McpServerTool(Name = "get_evening_version_offer", Title = "Check evening version", ReadOnly = true, Destructive = false, OpenWorld = false, Idempotent = true)]
    [Description("See whether a slideshow can get an evening version before making one: how many designed slides " +
                 "would get the dark look (designerSlideCount, 0 means it cannot be made), which screens would " +
                 "switch (devices), whether the workspace is at its slideshow limit and whether the brand guide is " +
                 "locked. Changes nothing.")]
    public Task<CallToolResult> GetEveningVersionOffer(
        [Description("Id of the slideshow.")] string slideshowId,
        CancellationToken ct = default) =>
        ToolResults.Json(() => api.SendJsonAsync(HttpMethod.Get, $"/v1/slideshows/{Uri.EscapeDataString(slideshowId)}/evening-version", ct: ct));

    [McpServerTool(Name = "make_evening_version", Title = "Make evening version", ReadOnly = false, Destructive = false, OpenWorld = false, Idempotent = false)]
    [Description("Make a dark evening copy of a slideshow that plays on the same screens every evening, for " +
                 "\"switch to a dark version after closing\". Designed slides get the evening look; uploaded and " +
                 "live data slides are copied as they are, and later edits to the day slideshow are not copied. " +
                 "Times are HH:mm in the workspace timezone; the window may cross midnight. The result names the " +
                 "copy and, per screen, the times it plays. Offer undo_change afterwards. Nothing is created when " +
                 "it fails, for example with no designed slides, an overlap with a timed slot on a screen (the " +
                 "message names it), or a locked brand guide.")]
    public Task<CallToolResult> MakeEveningVersion(
        [Description("Id of the slideshow to copy.")] string slideshowId,
        [Description("When the evening copy starts each day, HH:mm. Defaults to 17:00.")] string? eveningStart = null,
        [Description("When the original takes over again the next morning, HH:mm. Defaults to 08:00.")] string? morningEnd = null,
        CancellationToken ct = default) =>
        ToolResults.Json(() => api.SendJsonAsync(HttpMethod.Post, $"/v1/slideshows/{Uri.EscapeDataString(slideshowId)}/evening-version",
            ToolResults.Body(("eveningStart", eveningStart), ("morningEnd", morningEnd)), idempotent: true, ct));

    [McpServerTool(Name = "list_gallery", Title = "List gallery templates", ReadOnly = true, Destructive = false, OpenWorld = false, Idempotent = true)]
    [Description("Browse ready-made screen designs — menu boards, welcome screens, notice layouts — " +
                 "that can be copied into the workspace with clone_slideshow(fromGallery=true). Start " +
                 "here when the user wants something on a screen quickly and has no content prepared.")]
    public Task<CallToolResult> ListGallery(CancellationToken ct = default) =>
        ToolResults.Execute(() => api.ListGalleryAsync(ct), InfoSlidesJsonContext.Default.ListGalleryItem);

    [McpServerTool(Name = "add_media_slide", Title = "Add photo or video slide", ReadOnly = false, Destructive = false, OpenWorld = true, Idempotent = false)]
    [Description("Put a picture or a video on the screen — a photo of the specials board, a poster, a " +
                 "promo clip, a logo. Takes either a publicly reachable URL (downloaded server-side) or " +
                 "the id of a file already in the media library (see upload_media); provide exactly " +
                 "one. The picture is shown exactly as it is and nothing checks what it says. It is also the " +
                 "way to add a slide the fixed layouts of add_designed_slide cannot make: design the slide " +
                 "as an image and add it here. If the picture's shape does not match the screen's, the call " +
                 "still succeeds but returns an AspectMismatch warning — fix it rather than letting content " +
                 "be stretched or cropped on a display the public can see.")]
    public Task<CallToolResult> AddMediaSlide(
        [Description("Id of the slideshow to add the slide to.")] string slideshowId,
        [Description("Publicly reachable URL of the image/video; omit when using mediaAssetId.")] string? mediaUrl = null,
        [Description("Id of a file already in the media library (e.g. from upload_media); omit when using mediaUrl.")] string? mediaAssetId = null,
        [Description("How long the slide stays on screen, in seconds.")] double? durationSeconds = null,
        [Description("Zero-based position in the loop; appended when omitted.")] int? position = null,
        CancellationToken ct = default)
    {
        if ((mediaUrl is null) == (mediaAssetId is null))
        {
            return Task.FromResult(ToolResults.ValidationError("Provide exactly one of mediaUrl or mediaAssetId."));
        }

        return ToolResults.Execute(
            () => api.AddMediaSlideAsync(
                slideshowId, new AddMediaSlideRequest(mediaUrl, mediaAssetId, durationSeconds, position), ct),
            InfoSlidesJsonContext.Default.Slide);
    }

    [McpServerTool(Name = "add_designed_slide", Title = "Add text slide", ReadOnly = false, Destructive = false, OpenWorld = true, Idempotent = false)]
    [Description("Add a slide made of words: an announcement, a notice, a welcome, \"lunch moved to 1pm\". " +
                 "This is the quickest way to put words on a screen. " +
                 "Give a heading, optionally some text and a call to action, and a background, either a " +
                 "colour, a picture already in the media library or a picture URL. A separate picture can " +
                 "sit beside the text, and the workspace's logo and accent colour can be added. The slide is drawn at " +
                 "the screen's size from fixed layouts, so the words appear exactly as written; they are not " +
                 "checked for accuracy. Text that is too long for the layout is refused with the field named " +
                 "and the number of characters that fit, rather than cut off. The layouts are fixed: for a " +
                 "table, columns or a look they do not have, make the slide as an image and use add_media_slide. " +
                 "The slide is added at once; undo_change takes it out.")]
    public Task<CallToolResult> AddDesignedSlide(
        [Description("Id of the slideshow to add the slide to.")] string slideshowId,
        [Description("The headline. About 60 characters fit (50 to 80 beside a picture, depending on the screen); longer text is refused with the number that fits.")] string heading,
        [Description("Supporting text under the headline. About 160 to 200 characters fit (175 to 275 beside a picture, depending on the screen); capitals take about 30% more room.")] string? text = null,
        [Description("A short call to action such as \"Book now\". Up to 55 characters fit (30 to 50 beside a picture, depending on the screen).")] string? cta = null,
        [Description("Background colour as hex, e.g. #0F172A. The workspace accent colour (a dark blue when it has none) is used when no background is given.")] string? backgroundColor = null,
        [Description("Id of an image already in the media library to use as the background.")] string? mediaAssetId = null,
        [Description("Publicly reachable URL of an image to use as the background.")] string? mediaUrl = null,
        [Description("Id of an image in the media library to show beside the text; omit when using imageUrl.")] string? imageMediaAssetId = null,
        [Description("Publicly reachable URL of an image to show beside the text; omit when using imageMediaAssetId.")] string? imageUrl = null,
        [Description("true adds the workspace logo and accent colour; a workspace without a logo gets nothing added.")] bool? branding = null,
        [Description("heading, heading-text, heading-text-cta, heading-image-right or heading-image-left. Chosen from the fields given when omitted.")] string? layout = null,
        [Description("Zero-based position in the loop; appended when omitted.")] int? position = null,
        [Description("How long the slide stays on screen, in seconds, from 1 to 99; sized to the text when omitted.")] double? durationSeconds = null,
        [Description("A stock photo background: one search_stock_images result as given (photoId, downloadLocation, fullUrl and the photographer credit fields).")] JsonObject? stockPhoto = null,
        CancellationToken ct = default) =>
        ToolResults.Execute(
            () => api.AddDesignedSlideAsync(
                slideshowId,
                new AddDesignedSlideRequest(heading, text, cta, backgroundColor, mediaAssetId, mediaUrl, imageMediaAssetId, imageUrl, branding, layout, position, durationSeconds,
                    ToolResults.ToElement(stockPhoto)),
                ct),
            InfoSlidesJsonContext.Default.DesignedSlide);

    [McpServerTool(Name = "get_slide_design", Title = "Get text slide design", ReadOnly = true, Destructive = false, OpenWorld = false, Idempotent = true)]
    [Description("Read the design behind a slide made with add_designed_slide, in the same fields that tool takes " +
                 "(design: heading, text, cta, the background, imageMediaAssetId, branding, layout, durationSeconds), " +
                 "so you can change one and send the whole design back with update_slide_design. A slide that was " +
                 "not made that way answers NotFound.")]
    public Task<CallToolResult> GetSlideDesign(
        [Description("Id of the slide.")] string slideId,
        CancellationToken ct = default) =>
        ToolResults.Json(() => api.SendJsonAsync(HttpMethod.Get, $"/v1/slides/{Uri.EscapeDataString(slideId)}/design", ct: ct));

    [McpServerTool(Name = "update_slide_design", Title = "Update text slide design", ReadOnly = false, Destructive = false, OpenWorld = true, Idempotent = true)]
    [Description("Change a slide made with add_designed_slide, such as new wording or another background. Send the " +
                 "whole design: read it with get_slide_design, change what you need and send all of it back, since " +
                 "a field left out is not kept. The slide is drawn again in place and keeps its position, hidden " +
                 "state and visibility rules. The same length and colour checks apply as when adding it. The result " +
                 "carries an undo token that puts the old design back.")]
    public Task<CallToolResult> UpdateSlideDesign(
        [Description("Id of the slide.")] string slideId,
        [Description("The whole design as JSON, the design object from get_slide_design with your changes, e.g. " +
                     "{\"heading\":\"Lunch moved to 1pm\",\"backgroundColor\":\"#0F172A\"}.")] JsonObject design,
        CancellationToken ct = default) =>
        ToolResults.Json(() => api.SendJsonAsync(HttpMethod.Put, $"/v1/slides/{Uri.EscapeDataString(slideId)}/design", design, ct: ct));

    [McpServerTool(Name = "search_stock_images", Title = "Search stock photos", ReadOnly = true, Destructive = false, OpenWorld = true, Idempotent = true)]
    [Description("Search free stock photos (Unsplash) for a text slide background, 9 a page. Show the person " +
                 "thumbUrl with the photographer credit (photographerName, photographerProfileUrl, unsplashPhotoUrl) " +
                 "beside it: the credit must be visible whenever a photo is shown. To use one, pass the whole result " +
                 "as stockPhoto to add_designed_slide or in the design for update_slide_design; that is the only way " +
                 "to use a stock photo. Rate limited to 30 searches a minute.")]
    public Task<CallToolResult> SearchStockImages(
        [Description("What the photo should show, e.g. 'lake at sunrise'.")] string q,
        [Description("landscape (default), portrait or squarish.")] string? orientation = null,
        [Description("Page number, from 1.")] int? page = null,
        CancellationToken ct = default) =>
        ToolResults.Json(() => api.SendJsonAsync(HttpMethod.Get, "/v1/stock-images" + InfoSlidesApiClient.Query(
            ("q", q), ("orientation", orientation), ("page", page?.ToString())), ct: ct));

    [McpServerTool(Name = "add_weather_alert_timeline", Title = "Add weather alert timeline", ReadOnly = false, Destructive = false, OpenWorld = false, Idempotent = false)]
    [Description("Add a weather alert timeline to a slideshow: 8 live data slides, one per 6 hours over the next 48 " +
                 "hours, each showing the weather alerts for its step and hiding itself when there are none. Needs a " +
                 "Weather alert source (list_sources, adapter WeatherAlert) and a plan with live data slides. Returns " +
                 "the 8 slides and an undo token that removes them all.")]
    public Task<CallToolResult> AddWeatherAlertTimeline(
        [Description("Id of the slideshow.")] string slideshowId,
        [Description("Id of a WeatherAlert source.")] string sourceId,
        [Description("Zero-based position of the first slide; appended when omitted.")] int? position = null,
        [Description("Seconds per slide (default 10).")] int? durationSeconds = null,
        [Description("Whether the first slide hides itself when it has no alerts (the later ones always do).")] bool? hideWhenEmpty = null,
        [Description("A weather alert timeline template; found for you when omitted.")] string? templateId = null,
        CancellationToken ct = default) =>
        ToolResults.Json(() => api.SendJsonAsync(HttpMethod.Post,
            $"/v1/slideshows/{Uri.EscapeDataString(slideshowId)}/slides/dynamic/weather-alert-timeline",
            ToolResults.Body(("sourceId", sourceId), ("position", position), ("durationSeconds", durationSeconds),
                ("hideWhenEmpty", hideWhenEmpty), ("templateId", templateId)),
            idempotent: true, ct));

    [McpServerTool(Name = "add_dynamic_slide", Title = "Add live data slide", ReadOnly = false, Destructive = false, OpenWorld = false, Idempotent = false)]
    [Description("Add a slide that keeps itself up to date instead of showing a fixed picture — " +
                 "today's soup, the current queue number, live sales figures, tomorrow's weather. " +
                 "Needs a template first (see create_template or list_templates). With a push template " +
                 "the result includes sourceId, the push source to send data to with push_data, and " +
                 "with createPushKey=true a pushKey for the user's system (shown once); the slide " +
                 "stays hidden until the first data arrives. Otherwise push values with update_source. " +
                 "For a fetched source such as weather or an RSS feed, create the source first (create_source) " +
                 "and pass its id as sourceId with a template of the same type: the slide is bound to it " +
                 "in this one call.")]
    public Task<CallToolResult> AddDynamicSlide(
        [Description("Id of the slideshow to add the slide to.")] string slideshowId,
        [Description("Id of a template (from create_template/list_templates).")] string templateId,
        [Description("How long the slide stays on screen, in seconds.")] double? durationSeconds = null,
        [Description("Zero-based position in the loop; appended when omitted.")] int? position = null,
        [Description("For a push template: also create a push-only key for the new push source.")] bool createPushKey = false,
        [Description("A fetched source (weather, RSS feed) to bind to the slide; its type must match the template's. Omit for a push template.")] string? sourceId = null,
        CancellationToken ct = default) =>
        ToolResults.Execute(
            () => api.AddDynamicSlideAsync(
                slideshowId, new AddDynamicSlideRequest(templateId, durationSeconds, position, createPushKey ? true : null, sourceId), ct),
            InfoSlidesJsonContext.Default.Slide);

    [McpServerTool(Name = "upload_pptx", Title = "Upload PowerPoint or PDF", ReadOnly = false, Destructive = false, OpenWorld = false, Idempotent = false)]
    [Description("Put an existing PowerPoint or PDF on a screen. Uploads a .pptx or .pdf from the " +
                 "local disk and turns it into screen content — the server reads the slide/page count " +
                 "and the file's own resolution and starts rendering it into a video stream. This is " +
                 "usually the quickest route when the user says they already have a presentation or a " +
                 "PDF deck.")]
    public async Task<CallToolResult> UploadPptx(
        [Description("Absolute path to a .pptx or .pdf file on disk.")] string filePath,
        [Description("Display name; defaults to the file name.")] string? title = null,
        CancellationToken ct = default)
    {
        if (LocalUploadFiles.Problem(filePath, LocalUploadFiles.Slideshows) is { } problem)
        {
            return ToolResults.ValidationError(problem);
        }

        await using var stream = File.OpenRead(filePath);
        return await ToolResults.Execute(
            () => api.UploadPptxAsync(stream, Path.GetFileName(filePath), title, ct),
            InfoSlidesJsonContext.Default.Slideshow);
    }

    [McpServerTool(Name = "set_slide_conditions", Title = "Set slide display conditions", ReadOnly = false, Destructive = true, OpenWorld = false, Idempotent = true)]
    [Description("Make a slide appear only at the right moment, or vanish at one, like the breakfast menu " +
                 "before 11, the weekend offer on Saturday and Sunday, the Christmas slide only in " +
                 "December, a 'target hit' message only when the number is actually hit. Types: " +
                 "'time' (e.g. '08:00-11:00'), 'weekday' (e.g. 'sat,sun'), 'date' (e.g. " +
                 "'2026-12-01..2026-12-26'; either end may be left out), 'data_trigger' (e.g. " +
                 "'sales_today > 1000000'). By default the slide is shown only while ALL the " +
                 "conditions hold; match='any' shows it while at least one does, and mode='hide' " +
                 "turns the rule around so the slide is hidden while they hold. Checked server-side as " +
                 "the stream renders; an empty list clears the slide's rule. get_slideshow reads " +
                 "every rule back; ones marked readOnly were set on the web page and are not " +
                 "replaced by this call. To hide a slide unconditionally use update_slide.")]
    public Task<CallToolResult> SetSlideConditions(
        [Description("Id of the slide.")] string slideId,
        [Description("The conditions. Empty list clears them.")] List<SlideCondition> conditions,
        [Description("\"show\" (default): show the slide only while the conditions hold. \"hide\": hide it while they hold.")]
        string? mode = null,
        [Description("\"all\" (default): every condition must hold. \"any\": one is enough.")]
        string? match = null,
        CancellationToken ct = default) =>
        ToolResults.Execute(() => api.SetSlideConditionsAsync(slideId, conditions, mode, match, ct),
            InfoSlidesJsonContext.Default.Slide);

    [McpServerTool(Name = "update_slide", Title = "Update slide properties", ReadOnly = false, Destructive = true, OpenWorld = false, Idempotent = true)]
    [Description("Change one slide that is already in a slideshow: make it stay on screen longer or " +
                 "shorter (durationSeconds, 1 to 300), or hide it and bring it back (hidden), like \"hide " +
                 "the Christmas slide\", \"show the offer for 20 seconds\". For a live-data slide it " +
                 "can also change what it shows: switch to another template (templateId) or content " +
                 "source (sourceId), change the value on it (overrideData, e.g. {\"price\":\"1.990 kr\"}; " +
                 "only the fields you send change, and null removes one), or set its countdown. Text " +
                 "inside an uploaded PowerPoint page cannot be edited this way: say so, and offer to " +
                 "replace the file with replace_slideshow_file. Only what you pass changes. To take " +
                 "the slide out for good use delete_slide.")]
    public Task<CallToolResult> UpdateSlide(
        [Description("Id of the slide.")] string slideId,
        [Description("How long the slide stays on screen, in seconds (1 to 300).")] double? durationSeconds = null,
        [Description("true hides the slide from playback, false shows it again.")] bool? hidden = null,
        [Description("Dynamic slides only: id of the template to switch to (from list_templates).")] string? templateId = null,
        [Description("Dynamic slides only: id of the content source to take data from (from list_sources).")] string? sourceId = null,
        [Description("Dynamic slides only: template field to source path mapping, replacing the current one. " +
                     "Generated automatically when the template or source changes and this is left out.")]
        JsonObject? fieldMapping = null,
        [Description("Dynamic slides only: values to change on the slide, as a JSON object with the template's " +
                     "field names. Merged into the current values; a null value removes a field.")]
        JsonObject? overrideData = null,
        [Description("Dynamic slides only: an array of countdown objects; [] clears the countdowns.")]
        JsonArray? countdown = null,
        CancellationToken ct = default)
    {
        if (durationSeconds is null && hidden is null && templateId is null && sourceId is null
            && fieldMapping is null && overrideData is null && countdown is null)
        {
            return Task.FromResult(ToolResults.ValidationError("Pass at least one field to change."));
        }

        return ToolResults.Execute(
            () => api.UpdateSlideAsync(
                slideId,
                new UpdateSlideRequest(durationSeconds, hidden, templateId, sourceId, ToolResults.ToElement(fieldMapping), ToolResults.ToElement(overrideData), ToolResults.ToElement(countdown)),
                ct),
            InfoSlidesJsonContext.Default.Slide);
    }

    [McpServerTool(Name = "delete_slide", Title = "Delete slide", ReadOnly = false, Destructive = true, OpenWorld = false, Idempotent = true)]
    [Description("Remove one slide from a slideshow: the Christmas slide once it is over, a " +
                 "wrong photo, a page nobody wants. The slides after it close up and any rule on it " +
                 "goes too. The result's undo puts it back within 24 hours. If the slide may come " +
                 "back later, hide it with update_slide instead. " +
                 "Confirm with the person first unless they clearly asked for it.")]
    public Task<CallToolResult> DeleteSlide(
        [Description("Id of the slide to remove.")] string slideId,
        CancellationToken ct = default) =>
        ToolResults.Execute(() => api.DeleteSlideAsync(slideId, ct), InfoSlidesJsonContext.Default.OkResult);

    [McpServerTool(Name = "list_sources", Title = "List content sources", ReadOnly = true, Destructive = false, OpenWorld = false, Idempotent = true)]
    [Description("See the data sources this workspace can show on a screen: RSS news feeds, " +
                 "calendars, weather, live data pushed by another system. Use it to find the id of a " +
                 "source before scrolling its headlines in a slideshow's news ticker " +
                 "(update_slideshow tickerSourceIds) or pointing a live-data slide at it (update_slide " +
                 "sourceId). Each entry has its name, type, when it last received data and its health " +
                 "(Healthy, Degraded or Failing, with lastError in plain words): check it before " +
                 "building a slide on a source.")]
    public Task<CallToolResult> ListSources(CancellationToken ct = default) =>
        ToolResults.Execute(() => api.ListSourcesAsync(ct), InfoSlidesJsonContext.Default.ListSource);

    [McpServerTool(Name = "preview_slide", Title = "Preview slide image", ReadOnly = true, Destructive = false, OpenWorld = false, Idempotent = true)]
    [Description("See exactly what a slide will look like on the screen, as a PNG image, before the " +
                 "public does. Worth doing whenever text might overflow, a logo might sit badly, or " +
                 "live data has just been pushed — a mistake on a lobby display is visible to every " +
                 "person walking past.")]
    public Task<CallToolResult> PreviewSlide(
        [Description("Id of the slide to render.")] string slideId,
        CancellationToken ct = default) =>
        ToolResults.ExecutePng(() => api.GetSlidePreviewPngAsync(slideId, ct), $"Preview of slide {slideId}");
}
