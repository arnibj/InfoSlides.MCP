using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using InfoSlides.Core.Api;
using InfoSlides.Core.Models;
using InfoSlides.Core.Serialization;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace InfoSlides.Mcp.Tools;

[McpServerToolType]
public sealed class DeviceTools(InfoSlidesApiClient api)
{
    [McpServerTool(Name = "create_device", Title = "Register screen", ReadOnly = false, Destructive = false, OpenWorld = false, Idempotent = false)]
    [Description("Register the physical screen the content will play on — the TV in reception, the " +
                 "menu board above the counter, the noticeboard in the corridor, the display in the " +
                 "waiting room, the monitor in the shop window (Icelandic: upplýsingaskjár, skjár). " +
                 "Do this once per screen. Free accounts allow exactly 1 active screen; a " +
                 "DeviceLimitReached error comes with an upgrade link. Resolution defaults to " +
                 "1920x1080 for a normal wall-mounted TV — use 1080x1920 for a screen turned on its " +
                 "end, which is common for menu boards and window displays.")]
    public Task<CallToolResult> CreateDevice(
        [Description("What this screen is and where it is, e.g. 'Lobby screen' or 'Menu board — counter'.")] string name,
        [Description("Screen width in pixels (default 1920 — landscape).")] int width = 1920,
        [Description("Screen height in pixels (default 1080 — landscape).")] int height = 1080,
        CancellationToken ct = default) =>
        ToolResults.Execute(
            () => api.CreateDeviceAsync(new CreateDeviceRequest(name, new Resolution(width, height)), ct),
            InfoSlidesJsonContext.Default.Device);

    [McpServerTool(Name = "list_devices", Title = "List screens", ReadOnly = true, Destructive = false, OpenWorld = false, Idempotent = true)]
    [Description("See every screen registered to this workspace, the shape each one is set up for " +
                 "and what it is playing now (nowPlayingTitle and nowPlayingSlideshowId). This is how " +
                 "\"the front lobby screen\" becomes content you can read and edit: find the screen by " +
                 "name, then get_slideshow with its nowPlayingSlideshowId. Also use it to find the id " +
                 "of a screen before assigning content to it, or to check how many of the account's " +
                 "allowed screens are already used. q filters by name (\"lobby\" finds \"Lobby Screen\"). " +
                 "For \"this screen\" or \"the screen in front of me\", pass near with the person's " +
                 "position: screens with a saved location (update_device) come nearest-first with " +
                 "distanceMeters. supportsHtml says whether the screen's app plays HTML playback.")]
    public Task<CallToolResult> ListDevices(
        [Description("Optional name filter, case- and accent-insensitive.")] string? q = null,
        [Description("Optional 'latitude,longitude' to sort screens nearest-first, e.g. '64.1466,-21.9426'.")] string? near = null,
        CancellationToken ct = default) =>
        ToolResults.Execute(() => api.ListDevicesAsync(q, near, ct), InfoSlidesJsonContext.Default.ListDevice);

    [McpServerTool(Name = "get_device_status", Title = "Get screen status", ReadOnly = true, Destructive = false, OpenWorld = false, Idempotent = true)]
    [Description("Find out whether a screen is actually on and what it is showing right now — is the " +
                 "TV live, when did it last check in, which content is playing. This is the tool to " +
                 "reach for when someone says the screen is blank, frozen, or showing the wrong thing.")]
    public Task<CallToolResult> GetDeviceStatus(
        [Description("Id of the device.")] string deviceId,
        CancellationToken ct = default) =>
        ToolResults.Execute(() => api.GetDeviceStatusAsync(deviceId, ct), InfoSlidesJsonContext.Default.DeviceStatus);

    [McpServerTool(Name = "assign_schedule", Title = "Set screen schedule", ReadOnly = false, Destructive = true, OpenWorld = false, Idempotent = true)]
    [Description("Tell a screen what to play. Connects slideshows to a registered display, in the " +
                 "order given, as a continuous loop. The call succeeds even when the content's shape " +
                 "does not match the screen's, but returns an AspectMismatch warning — act on it, " +
                 "because it means the content will be stretched or cropped on a display people can " +
                 "see. Follow with get_stream_link to get the URL to open on the TV. Give deviceGroupId instead of " +
                 "deviceId, with exactly one slideshow, to set it on every screen in a group; the answer then has a " +
                 "result per screen: tell the person which screens failed.")]
    public Task<CallToolResult> AssignSchedule(
        [Description("Id of the device.")][Optional, DefaultParameterValue(null)] string? deviceId,
        [Description("Ids of the slideshows to play, in order.")] List<string> slideshowIds,
        [Description("A screen group instead of deviceId (ids from list_device_groups).")] string? deviceGroupId = null,
        CancellationToken ct = default)
    {
        if ((deviceId is null) == (deviceGroupId is null))
        {
            return Task.FromResult(ToolResults.ValidationError("Give either deviceId or deviceGroupId."));
        }

        if (deviceGroupId is null)
        {
            return ToolResults.Execute(
                () => api.AssignScheduleAsync(deviceId!, new AssignScheduleRequest(slideshowIds), ct),
                InfoSlidesJsonContext.Default.Schedule);
        }

        if (slideshowIds.Count != 1)
        {
            return Task.FromResult(ToolResults.ValidationError("A screen group takes exactly one slideshow."));
        }

        return ToolResults.Json(() => api.SendJsonAsync(HttpMethod.Post, ScreenTools.GroupPath(deviceGroupId) + "/schedule",
            new JsonObject { ["slideshowId"] = slideshowIds[0] }, ct: ct));
    }

    [McpServerTool(Name = "get_stream_link", Title = "Get screen player link", ReadOnly = true, Destructive = false, OpenWorld = false, Idempotent = true)]
    [Description("Get the link that makes the content appear on the TV — the last step of any setup. " +
                 "Hand over playerUrl: opened in the smart TV's browser or the InfoSlides TV app, it " +
                 "plays the content correctly whichever way this screen is set up to play — the " +
                 "usual rendered-video stream or a live HTML/CSS loop. hlsUrl is the raw HLS manifest " +
                 "for something that only speaks HLS (an ffplay-style player, an old TV app build); " +
                 "it comes back null whenever the screen is playing an HTML loop, so check it before " +
                 "handing it out — do not assume it is always populated. The links are stable, so the " +
                 "screen keeps working as content changes. A StreamNotReady warning means nothing is " +
                 "playable yet — usually because the content is still rendering.")]
    public Task<CallToolResult> GetStreamLink(
        [Description("Id of the device.")] string deviceId,
        CancellationToken ct = default) =>
        ToolResults.Execute(() => api.GetStreamLinkAsync(deviceId, ct), InfoSlidesJsonContext.Default.StreamLink);
}
