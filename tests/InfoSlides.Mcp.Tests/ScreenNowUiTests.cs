// ── Copyright notice ──────────────────────────────────────────────────────────────────
// (c) 2026 Arni Bjorgvinsson. All rights reserved.
// ─────────────────────────────────────────────────────────────────────────────────

using System.Text.RegularExpressions;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace InfoSlides.Mcp.Tests;

/// <summary>
/// OAI-11: <c>get_now_slide_png</c> points at an MCP Apps UI resource and returns structured content for it,
/// while the image block stays for hosts without MCP Apps.
/// </summary>
public sealed class ScreenNowUiTests : McpStdioSmokeBase
{
    private const string UiUri = "ui://infoslides/screen-now.html";

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47];

    private static readonly Dictionary<string, string> NowHeaders = new() { ["X-Slideshow-Id"] = "s1", ["X-Slide-Id"] = "b" };

    private const string Slideshow = """
        {"data":{"id":"s1","title":"Lobby loop","resolution":{"width":1920,"height":1080},"slides":[
          {"id":"a","position":1,"durationSeconds":8,"type":"Image"},
          {"id":"b","position":2,"durationSeconds":10,"type":"Template","templateName":"Weather"},
          {"id":"c","position":3,"durationSeconds":6,"type":"Image","hidden":true},
          {"id":"d","position":4,"durationSeconds":5,"type":"Video"}]}}
        """;

    [Fact]
    public async Task Tool_AdvertisesTheUiResource_AndItIsListedAndReadable()
    {
        await using var client = await ConnectAsync("isk_admin_test");

        var tool = (await client.ListToolsAsync(cancellationToken: Timeout())).Single(t => t.Name == "get_now_slide_png");
        var advertised = tool.ProtocolTool.Meta?["ui"]?["resourceUri"]?.GetValue<string>();
        Assert.Equal(UiUri, advertised);

        var resources = await client.ListResourcesAsync(cancellationToken: Timeout());
        Assert.Contains(resources, r => r.Uri == UiUri && r.MimeType == "text/html;profile=mcp-app");

        var read = await client.ReadResourceAsync(UiUri, cancellationToken: Timeout());
        var content = Assert.IsType<TextResourceContents>(Assert.Single(read.Contents));
        Assert.Equal("text/html;profile=mcp-app", content.MimeType);
        Assert.Contains("ui/initialize", content.Text);
        Assert.Equal(true, content.Meta?["ui"]?["prefersBorder"]?.GetValue<bool>());
        Assert.NotNull(content.Meta?["ui"]?["csp"]);
    }

    [Fact]
    public async Task UiHtml_LoadsNothingExternal_AndOnlyLinksToInfoSlides()
    {
        await using var client = await ConnectAsync("isk_admin_test");

        var read = await client.ReadResourceAsync(UiUri, cancellationToken: Timeout());
        var html = Assert.IsType<TextResourceContents>(Assert.Single(read.Contents)).Text;

        Assert.DoesNotContain("<script src", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<link", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<iframe", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("window.open", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("target=\"_blank\"", html, StringComparison.OrdinalIgnoreCase);
        var urls = Regex.Matches(html, @"https?://[^\s""'<>)]+").Select(m => m.Value).Distinct().ToList();
        Assert.All(urls, u => Assert.Equal("https://infoslides.app", u.TrimEnd('/')));
    }

    [Fact]
    public async Task GetScreenNow_ReturnsImageAndStructuredContent_SkippingHiddenAndWrapping()
    {
        _backend.MapBytes("GET", "/v1/devices/d1/now.png", Png, "image/png", NowHeaders);
        _backend.MapJson("GET", "/v1/slideshows/s1", Slideshow);
        await using var client = await ConnectAsync("isk_admin_test");

        var result = await client.CallToolAsync("get_now_slide_png",
            new Dictionary<string, object?> { ["deviceId"] = "d1" }, cancellationToken: Timeout());

        Assert.NotEqual(true, result.IsError);
        Assert.Contains(result.Content, c => c is ImageContentBlock);
        Assert.Contains(result.Content, c => c is TextContentBlock);
        var s = result.StructuredContent!.Value;
        Assert.Equal("Lobby loop", s.GetProperty("slideshowName").GetString());
        Assert.Equal("b", s.GetProperty("slideId").GetString());
        Assert.Equal(2, s.GetProperty("position").GetInt32());
        Assert.Equal(4, s.GetProperty("slideCount").GetInt32());
        // After slide 2: slide 3 is hidden, so 4, then it wraps to 1; the current slide is never listed.
        var next = s.GetProperty("nextSlides").EnumerateArray().ToList();
        Assert.Equal([4, 1], next.Select(n => n.GetProperty("position").GetInt32()));
        Assert.Equal("Video", next[0].GetProperty("type").GetString());
    }

    [Fact]
    public async Task GetScreenNow_WhenTheSlideshowCallFails_StillReturnsTheImage()
    {
        _backend.MapBytes("GET", "/v1/devices/d1/now.png", Png, "image/png", NowHeaders);
        await using var client = await ConnectAsync("isk_admin_test");

        var result = await client.CallToolAsync("get_now_slide_png",
            new Dictionary<string, object?> { ["deviceId"] = "d1" }, cancellationToken: Timeout());

        Assert.NotEqual(true, result.IsError);
        Assert.Contains(result.Content, c => c is ImageContentBlock);
        Assert.False(result.StructuredContent?.TryGetProperty("slideshowName", out _) ?? false);
    }
}
