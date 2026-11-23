// ── Copyright notice ──────────────────────────────────────────────────────────────────
// (c) 2026 Arni Bjorgvinsson. All rights reserved.
// ─────────────────────────────────────────────────────────────────────────────────

using System.Net;
using Xunit;
using static InfoSlides.McpServer.Tests.McpRpc;

namespace InfoSlides.McpServer.Tests;

/// <summary>OAI-11 on the hosted server: the screen-now UI resource is listed, readable and behind the same sign-in.</summary>
public sealed class McpHostScreenNowUiTests(McpHostFactory factory) : IClassFixture<McpHostFactory>
{
    private const string UiUri = "ui://infoslides/screen-now.html";

    [Fact]
    public async Task HostedServer_ListsAndReadsTheUiResource_AndTheToolPointsAtIt()
    {
        var bearer = factory.MintToken(surface: "chatgpt");
        var client = factory.CreateClient();

        var tools = await ReadRpcAsync(await client.SendAsync(Rpc(new { jsonrpc = "2.0", id = 1, method = "tools/list" }, bearer)));
        var tool = tools.GetProperty("result").GetProperty("tools").EnumerateArray().Single(t => t.GetProperty("name").GetString() == "get_now_slide_png");
        Assert.Equal(UiUri, tool.GetProperty("_meta").GetProperty("ui").GetProperty("resourceUri").GetString());

        var list = await ReadRpcAsync(await client.SendAsync(Rpc(new { jsonrpc = "2.0", id = 2, method = "resources/list" }, bearer)));
        Assert.Contains(list.GetProperty("result").GetProperty("resources").EnumerateArray(), r => r.GetProperty("uri").GetString() == UiUri);

        var read = await ReadRpcAsync(await client.SendAsync(Rpc(new { jsonrpc = "2.0", id = 3, method = "resources/read", @params = new { uri = UiUri } }, bearer)));
        var content = read.GetProperty("result").GetProperty("contents")[0];
        Assert.Equal("text/html;profile=mcp-app", content.GetProperty("mimeType").GetString());
        Assert.Contains("ui/initialize", content.GetProperty("text").GetString());
    }

    [Fact]
    public async Task HostedServer_RefusesTheUiResource_WithoutSignIn()
    {
        var response = await factory.CreateClient().SendAsync(Rpc(new { jsonrpc = "2.0", id = 1, method = "resources/read", @params = new { uri = UiUri } }));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
