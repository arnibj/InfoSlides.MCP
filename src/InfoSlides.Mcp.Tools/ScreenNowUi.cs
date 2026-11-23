// ── Copyright notice ──────────────────────────────────────────────────────────────────
// (c) 2026 Arni Bjorgvinsson. All rights reserved.
// ─────────────────────────────────────────────────────────────────────────────────

using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace InfoSlides.Mcp.Tools;

/// <summary>
/// The MCP Apps UI resource behind <c>get_now_slide_png</c>: one self-contained HTML card (current slide, slideshow
/// name, next slides) that ChatGPT, Claude and Microsoft 365 Copilot render inline. Hosts without MCP Apps ignore it.
/// </summary>
[McpServerResourceType]
public sealed class ScreenNowUi
{
    /// <summary>The resource address the tool's <c>_meta.ui.resourceUri</c> names.</summary>
    public const string Uri = "ui://infoslides/screen-now.html";

    /// <summary>The MCP Apps media type.</summary>
    public const string MimeType = "text/html;profile=mcp-app";

    // No network of any kind: the image arrives as a data: URI inside the tool result, and the one link goes
    // through the host's ui/open-link.
    private const string UiMeta = """{"csp":{"connectDomains":[],"resourceDomains":[]},"prefersBorder":true}""";

    /// <summary>Returns the card's HTML, with the same <c>_meta.ui</c> on the content as on the listing.</summary>
    /// <returns>The HTML resource.</returns>
    [McpServerResource(UriTemplate = Uri, Name = "screen_now_ui", Title = "Screen now card", MimeType = MimeType)]
    [McpMeta("ui", JsonValue = UiMeta)]
    public static TextResourceContents Read()
    {
        using var stream = typeof(ScreenNowUi).Assembly.GetManifestResourceStream("Ui.screen-now.html")
            ?? throw new InvalidOperationException("The screen-now UI is not embedded.");
        using var reader = new StreamReader(stream);
        return new TextResourceContents
        {
            Uri = Uri,
            MimeType = MimeType,
            Text = reader.ReadToEnd(),
            Meta = new JsonObject { ["ui"] = JsonNode.Parse(UiMeta) },
        };
    }
}
