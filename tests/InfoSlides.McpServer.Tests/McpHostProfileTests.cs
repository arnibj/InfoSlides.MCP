// ── Copyright notice ──────────────────────────────────────────────────────────────────
// (c) 2026 Arni Bjorgvinsson. All rights reserved.
// ─────────────────────────────────────────────────────────────────────────────────

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using InfoSlides.Mcp.Tools;
using Xunit;
using static InfoSlides.McpServer.Tests.McpRpc;

namespace InfoSlides.McpServer.Tests;

/// <summary>
/// Tool profiles over real HTTP: the hosted allow-list, hidden location parameters, scopes in tool metadata, the
/// profile tool, per-profile instructions, and that tailoring one caller's list never changes another's.
/// </summary>
public sealed class McpHostProfileTests(McpHostFactory factory) : IClassFixture<McpHostFactory>
{
    private static readonly string[] Forbidden =
    [
        "upgrade_subscription", "start_ai_studio_trial", "leave_testimonial", "create_tenant", "resend_verification_email",
        "create_api_key", "list_api_keys", "revoke_api_key", "create_source_key", "report_issue",
        "upload_media", "upload_pptx", "create_slideshow", "replace_slideshow_file",
    ];

    private async Task<List<JsonElement>> ListToolsAsync(string bearer)
    {
        var response = await factory.CreateClient().SendAsync(Rpc(new { jsonrpc = "2.0", id = 2, method = "tools/list" }, bearer));
        var body = await ReadRpcAsync(response);
        return body.GetProperty("result").GetProperty("tools").EnumerateArray().Select(t => t.Clone()).ToList();
    }

    private async Task<JsonElement> CallAsync(string bearer, string tool, object arguments)
    {
        var response = await factory.CreateClient().SendAsync(Rpc(new { jsonrpc = "2.0", id = 3, method = "tools/call", @params = new { name = tool, arguments } }, bearer));
        return (await ReadRpcAsync(response)).GetProperty("result");
    }

    [Theory]
    [InlineData("chatgpt")]
    [InlineData("claude")]
    [InlineData("microsoft")]
    public async Task HostedCallers_SeeOnlyTheAllowListedTools(string surface)
    {
        var tools = await ListToolsAsync(factory.MintToken(surface: surface));

        var names = tools.Select(t => t.GetProperty("name").GetString()!).ToHashSet();
        Assert.Subset(HostedToolProfile.ToolNames.ToHashSet(), names);
        Assert.Empty(names.Intersect(Forbidden));
        Assert.Contains("get_user_profile", names);
        Assert.InRange(names.Count, 30, 51);
    }

    private static readonly string[] AiSlideTools = ["make_ai_slide", "get_ai_slide_job", "insert_ai_slides"];

    /// <summary>
    /// Muse's data processing answer says no connector data reaches an AI model, so its callers are not offered the
    /// AI slide tools. Every other hosted caller keeps them.
    /// </summary>
    [Fact]
    public async Task MuseCallers_AreNotOfferedTheAiSlideTools_ButEveryOtherHostedToolStays()
    {
        var muse = (await ListToolsAsync(factory.MintToken(surface: "muse"))).Select(t => t.GetProperty("name").GetString()!).ToHashSet();
        var claude = (await ListToolsAsync(factory.MintToken(surface: "claude"))).Select(t => t.GetProperty("name").GetString()!).ToHashSet();

        Assert.Empty(muse.Intersect(AiSlideTools));
        Assert.Subset(claude, AiSlideTools.ToHashSet());
        Assert.Equal(claude.Except(AiSlideTools).OrderBy(n => n), muse.OrderBy(n => n));
    }

    /// <summary>A hidden tool must also be refused when called by name, before the API is reached.</summary>
    [Theory]
    [InlineData("make_ai_slide")]
    [InlineData("get_ai_slide_job")]
    [InlineData("insert_ai_slides")]
    public async Task MuseCallers_CannotCallTheAiSlideTools(string tool)
    {
        factory.ApiRequests.Clear();

        var result = await CallAsync(factory.MintToken(surface: "muse"), tool, new { slideshowId = "s1", handler = "prompt", prompt = "x", jobId = "j1" });

        Assert.True(result.GetProperty("isError").GetBoolean());
        Assert.Contains("not available", result.GetProperty("content")[0].GetProperty("text").GetString());
        Assert.Empty(factory.ApiRequests);
    }

    [Fact]
    public async Task ACallerWithNoSurface_IsTreatedAsHosted()
    {
        var names = (await ListToolsAsync(factory.MintToken())).Select(t => t.GetProperty("name").GetString()!).ToHashSet();

        Assert.DoesNotContain("upgrade_subscription", names);
    }

    /// <summary>
    /// The directory attestation says tool descriptions hold no instructions about model behaviour or other tools, so a
    /// hosted description may not name another tool or address the model.
    /// </summary>
    [Fact]
    public async Task HostedDescriptions_NameNoOtherToolAndGiveNoInstructions()
    {
        var tools = await ListToolsAsync(factory.MintToken(surface: "claude"));
        var names = tools.Select(t => t.GetProperty("name").GetString()!).ToList();
        var directive = new Regex(@"\b(you|your|ask|tell|confirm|poll|prefer|should|must|please|say so|read out|pass them on)\b", RegexOptions.IgnoreCase);
        var problems = new List<string>();

        foreach (var tool in tools)
        {
            var name = tool.GetProperty("name").GetString()!;
            var texts = new List<string> { tool.GetProperty("description").GetString()! };
            foreach (var p in tool.GetProperty("inputSchema").GetProperty("properties").EnumerateObject())
            {
                if (p.Value.TryGetProperty("description", out var d))
                {
                    texts.Add(d.GetString()!);
                }
            }

            foreach (var text in texts)
            {
                problems.AddRange(names.Where(n => n != name && text.Contains(n, StringComparison.Ordinal)).Select(n => $"{name} names {n}"));
                if (directive.Match(text) is { Success: true } m)
                {
                    problems.Add($"{name}: '{m.Value}'");
                }
            }
        }

        Assert.True(problems.Count == 0, string.Join("; ", problems));
    }

    /// <summary>
    /// APX-57: directory scans reject a tool without a description and a parameter whose schema has no type, so every
    /// hosted tool, as the hosted list serves it after decoration, has a description and only typed parameters.
    /// </summary>
    [Fact]
    public async Task HostedTools_HaveADescription_AndOnlyTypedParameters()
    {
        var tools = await ListToolsAsync(factory.MintToken(surface: "claude"));
        var problems = new List<string>();

        foreach (var tool in tools)
        {
            var name = tool.GetProperty("name").GetString()!;
            if (!tool.TryGetProperty("description", out var description) || string.IsNullOrWhiteSpace(description.GetString()))
            {
                problems.Add($"{name} has no description");
            }

            if (tool.GetProperty("inputSchema").TryGetProperty("properties", out var properties))
            {
                problems.AddRange(properties.EnumerateObject()
                    .Where(p => !p.Value.TryGetProperty("type", out _) && !p.Value.TryGetProperty("anyOf", out _) && !p.Value.TryGetProperty("enum", out _))
                    .Select(p => $"{name}.{p.Name} has no schema type"));
            }
        }

        Assert.True(problems.Count == 0, string.Join("; ", problems));
    }

    /// <summary>
    /// APX-58: the profile decoration copies each tool through JSON, so the output schema must survive it; a call
    /// returns the envelope as structured content; and the server card carries the same schema as the tool list.
    /// </summary>
    [Fact]
    public async Task HostedTools_KeepTheirOutputSchema_AndTheServerCardCarriesIt()
    {
        var tools = await ListToolsAsync(factory.MintToken(surface: "claude"));
        var card = await (await factory.CreateClient().GetAsync("/.well-known/mcp/server-card.json")).Content.ReadFromJsonAsync<JsonElement>();
        var cardTools = card.GetProperty("tools").EnumerateArray().ToDictionary(t => t.GetProperty("name").GetString()!);

        foreach (var tool in tools.Where(t => t.GetProperty("name").GetString() != "get_user_profile" && !ToolOutputSchemas.Exempt.Contains(t.GetProperty("name").GetString()!)))
        {
            var name = tool.GetProperty("name").GetString()!;
            var schema = tool.GetProperty("outputSchema");
            Assert.Equal("object", schema.GetProperty("type").GetString());
            Assert.True(schema.GetProperty("properties").TryGetProperty("data", out _), name);

            // The card lists the surface-less hosted set, which can be narrower than one surface's list.
            if (cardTools.TryGetValue(name, out var cardTool))
            {
                Assert.Equal(schema.GetRawText(), cardTool.GetProperty("outputSchema").GetRawText());
            }
        }

        Assert.All(cardTools.Values, t => Assert.True(t.TryGetProperty("outputSchema", out _) || t.GetProperty("name").GetString() == "get_user_profile" || ToolOutputSchemas.Exempt.Contains(t.GetProperty("name").GetString()!)));

        var result = await CallAsync(factory.MintToken(surface: "claude"), "list_devices", new { });
        Assert.Equal(JsonValueKind.Array, result.GetProperty("structuredContent").GetProperty("data").ValueKind);
    }

    /// <summary>
    /// APX-58: a directory scanner may fetch the card before anyone has called <c>/mcp</c> (and the card is cached), so a
    /// freshly started host must already carry the output schemas on its card.
    /// </summary>
    [Fact]
    public async Task ServerCard_CarriesOutputSchemas_BeforeAnyMcpRequest()
    {
        await using var fresh = new McpHostFactory();

        var card = await (await fresh.CreateClient().GetAsync("/.well-known/mcp/server-card.json")).Content.ReadFromJsonAsync<JsonElement>();

        var missing = card.GetProperty("tools").EnumerateArray()
            .Select(t => t.GetProperty("name").GetString()!)
            .Where(n => n != "get_user_profile" && !ToolOutputSchemas.Exempt.Contains(n))
            .Where(n => !card.GetProperty("tools").EnumerateArray().First(t => t.GetProperty("name").GetString() == n).TryGetProperty("outputSchema", out _))
            .ToList();
        Assert.True(missing.Count == 0, "No outputSchema on the card for: " + string.Join(", ", missing));
    }

    [Fact]
    public async Task Gemini_AndApiKeys_GetTheFullSet()
    {
        var gemini = (await ListToolsAsync(factory.MintToken(surface: "gemini"))).Select(t => t.GetProperty("name").GetString()!).ToHashSet();
        var key = (await ListToolsAsync("isk_abcdefghijklmnopqrstuvwxyz012345")).Select(t => t.GetProperty("name").GetString()!).ToHashSet();

        Assert.Contains("upgrade_subscription", gemini);
        Assert.Contains("get_user_profile", gemini);
        Assert.Contains("create_api_key", key);
        Assert.DoesNotContain("get_user_profile", key);
    }

    [Fact]
    public async Task HostedSchemas_HideLocationParameters_WithoutAffectingOtherCallers()
    {
        var hostedBefore = await ListToolsAsync(factory.MintToken(surface: "chatgpt"));
        var full = await ListToolsAsync(factory.MintToken(surface: "gemini"));
        var hostedAfter = await ListToolsAsync(factory.MintToken(surface: "claude"));

        static JsonElement Props(List<JsonElement> tools, string name) =>
            tools.Single(t => t.GetProperty("name").GetString() == name).GetProperty("inputSchema").GetProperty("properties");

        Assert.False(Props(hostedBefore, "list_devices").TryGetProperty("near", out _));
        Assert.False(Props(hostedBefore, "update_device").TryGetProperty("latitude", out _));
        Assert.False(Props(hostedBefore, "add_dynamic_slide").TryGetProperty("createPushKey", out _));
        Assert.True(Props(full, "list_devices").TryGetProperty("near", out _));
        Assert.True(Props(full, "update_device").TryGetProperty("latitude", out _));
        Assert.True(Props(full, "add_dynamic_slide").TryGetProperty("createPushKey", out _));
        Assert.False(Props(hostedAfter, "list_devices").TryGetProperty("near", out _));
        // APX-78: a hosted caller binds a fetched source to a slide by sourceId.
        Assert.True(Props(hostedBefore, "add_dynamic_slide").TryGetProperty("sourceId", out _));
    }

    /// <summary>
    /// PLAT-03: hosted callers have no screen groups, so the tools that take one for other callers look as they did:
    /// no deviceGroupId, the screen still required and typed without null, and the schedule-only output.
    /// </summary>
    [Fact]
    public async Task HostedSchemas_HaveNoScreenGroups_AndKeepTheScreenRequired()
    {
        var hosted = await ListToolsAsync(factory.MintToken(surface: "chatgpt"));
        var full = await ListToolsAsync(factory.MintToken(surface: "gemini"));

        static JsonElement Tool(List<JsonElement> tools, string name) => tools.Single(t => t.GetProperty("name").GetString() == name);
        static List<string?> Required(JsonElement tool) =>
            tool.GetProperty("inputSchema").GetProperty("required").EnumerateArray().Select(r => r.GetString()).ToList();

        foreach (var (name, screen) in new[] { ("assign_schedule", "deviceId"), ("create_takeover", "deviceIds"), ("set_device_offline_alerts", "deviceId"), ("play_slideshow_find_device", "deviceId") })
        {
            if (hosted.All(t => t.GetProperty("name").GetString() != name))
            {
                continue;
            }

            var properties = Tool(hosted, name).GetProperty("inputSchema").GetProperty("properties");
            Assert.False(properties.TryGetProperty("deviceGroupId", out _), name);
            Assert.True(Tool(full, name).GetProperty("inputSchema").GetProperty("properties").TryGetProperty("deviceGroupId", out _), name);
            if (name != "play_slideshow_find_device")
            {
                Assert.Contains(screen, Required(Tool(hosted, name)));
                Assert.DoesNotContain(screen, Required(Tool(full, name)));
                Assert.Equal(JsonValueKind.String, properties.GetProperty(screen).GetProperty("type").ValueKind);
                Assert.False(properties.GetProperty(screen).TryGetProperty("default", out _), name);
            }
        }

        Assert.DoesNotContain("groupId", Tool(hosted, "assign_schedule").GetProperty("outputSchema").GetRawText());
        Assert.Contains("groupId", Tool(full, "assign_schedule").GetProperty("outputSchema").GetRawText());
        Assert.DoesNotContain(hosted, t => t.GetProperty("name").GetString()!.EndsWith("device_group", StringComparison.Ordinal));

        factory.ApiRequests.Clear();
        var call = await CallAsync(factory.MintToken(surface: "chatgpt"), "create_takeover", new { slideshowId = "s1", deviceGroupId = "g1" });
        Assert.True(call.GetProperty("isError").GetBoolean());
        Assert.Empty(factory.ApiRequests);
    }

    [Fact]
    public async Task HostedProfile_OffersTheSourceToolsForAWeatherSlide()
    {
        var names = (await ListToolsAsync(factory.MintToken(surface: "claude")))
            .Select(t => t.GetProperty("name").GetString()).ToHashSet();

        Assert.Superset(new HashSet<string?> { "list_adapters", "list_templates", "create_source", "update_source_settings" }, names);
    }

    [Fact]
    public async Task EveryTool_AdvertisesTheScopeItNeeds_AndTheProfileToolIsMarkedForOpenAi()
    {
        var tools = await ListToolsAsync(factory.MintToken(surface: "chatgpt"));

        Assert.All(tools, t =>
        {
            var scheme = t.GetProperty("_meta").GetProperty("securitySchemes")[0];
            Assert.Equal("oauth2", scheme.GetProperty("type").GetString());
            var readOnly = t.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean();
            Assert.Equal(readOnly ? "infoslides.read" : "infoslides.write", scheme.GetProperty("scopes")[0].GetString());
        });
        var profile = tools.Single(t => t.GetProperty("name").GetString() == "get_user_profile");
        Assert.True(profile.GetProperty("_meta").GetProperty("openai/profile").GetBoolean());
    }

    [Theory]
    [InlineData("upgrade_subscription")]
    [InlineData("create_tenant")]
    [InlineData("upload_pptx")]
    public async Task HostedCallers_CannotCallToolsOutsideTheirProfile(string tool)
    {
        var result = await CallAsync(factory.MintToken(surface: "chatgpt"), tool, new { });

        Assert.True(result.GetProperty("isError").GetBoolean());
        Assert.Contains("not available", result.GetProperty("content")[0].GetProperty("text").GetString());
    }

    [Fact]
    public async Task HostedCallers_CannotSendLocationParameters()
    {
        factory.ApiRequests.Clear();
        var near = await CallAsync(factory.MintToken(surface: "chatgpt"), "list_devices", new { near = "64.1,-21.9" });
        var lat = await CallAsync(factory.MintToken(surface: "chatgpt"), "update_device", new { id = "d1", latitude = 64.1, longitude = -21.9 });

        var key = await CallAsync(factory.MintToken(surface: "chatgpt"), "add_dynamic_slide", new { slideshowId = "s1", templateId = "t1", createPushKey = true });

        Assert.True(near.GetProperty("isError").GetBoolean());
        Assert.True(lat.GetProperty("isError").GetBoolean());
        Assert.True(key.GetProperty("isError").GetBoolean());
        Assert.Empty(factory.ApiRequests);
    }

    /// <summary>
    /// A <c>filePath</c> on this host would be a path on the server's own disk, never the person's, so no caller
    /// (hosted, Gemini or an API key) sees a tool that needs one or a <c>filePath</c> parameter.
    /// </summary>
    [Theory]
    [InlineData("chatgpt")]
    [InlineData("gemini")]
    [InlineData(null)]
    public async Task NoCaller_IsOfferedServerFilePaths(string? surface)
    {
        var tools = await ListToolsAsync(surface is null ? "isk_abcdefghijklmnopqrstuvwxyz012345" : factory.MintToken(surface: surface));

        var names = tools.Select(t => t.GetProperty("name").GetString()!).ToHashSet();
        Assert.DoesNotContain("upload_media", names);
        Assert.DoesNotContain("upload_pptx", names);
        Assert.DoesNotContain("replace_slideshow_file", names);
        Assert.All(tools, t => Assert.False(
            t.GetProperty("inputSchema").GetProperty("properties").TryGetProperty("filePath", out _),
            $"{t.GetProperty("name").GetString()} offers filePath"));
    }

    /// <summary>Calls that name a server file are refused before the file is touched or the API is called.</summary>
    [Theory]
    [InlineData("chatgpt", "show_media_on_device")]
    [InlineData("gemini", "upload_media")]
    [InlineData(null, "upload_pptx")]
    [InlineData(null, "show_media_on_device")]
    public async Task CallsNamingAServerFile_AreRefused(string? surface, string tool)
    {
        factory.ApiRequests.Clear();
        var bearer = surface is null ? "isk_abcdefghijklmnopqrstuvwxyz012345" : factory.MintToken(surface: surface);
        var existing = typeof(McpHostProfileTests).Assembly.Location;

        var result = await CallAsync(bearer, tool, new { deviceId = "d1", filePath = existing, title = "x" });

        Assert.True(result.GetProperty("isError").GetBoolean());
        Assert.Contains("not available", result.GetProperty("content")[0].GetProperty("text").GetString());
        Assert.Empty(factory.ApiRequests);
    }

    /// <summary>
    /// The hosted tool list obeys the same wording rules as the hosted skill and instructions (hosted-rules.json):
    /// no upgrades, trials or billing in tool or parameter descriptions, and no pointers to tools the hosted profile
    /// does not offer (the model would try to call them and be refused).
    /// </summary>
    [Fact]
    public async Task HostedToolDescriptions_RespectTheHostedRules()
    {
        var tools = await ListToolsAsync(factory.MintToken(surface: "chatgpt"));
        var rules = HostedRules();
        var offered = tools.Select(t => t.GetProperty("name").GetString()!).ToHashSet();
        var notOffered = (await ListToolsAsync(factory.MintToken(surface: "gemini")))
            .Select(t => t.GetProperty("name").GetString()!)
            .Concat(["upload_media", "upload_pptx", "replace_slideshow_file"])
            .Where(n => !offered.Contains(n))
            .ToHashSet();

        var problems = new List<string>();
        foreach (var tool in tools)
        {
            var name = tool.GetProperty("name").GetString()!;
            var texts = new List<(string Where, string Text)> { (name, tool.GetProperty("description").GetString() ?? string.Empty) };
            foreach (var property in tool.GetProperty("inputSchema").GetProperty("properties").EnumerateObject())
            {
                if (property.Value.TryGetProperty("description", out var description))
                {
                    texts.Add(($"{name}.{property.Name}", description.GetString() ?? string.Empty));
                }
            }

            foreach (var (where, text) in texts)
            {
                foreach (var term in rules.GetProperty("forbiddenTerms").EnumerateArray().Select(e => e.GetString()!))
                {
                    if (Regex.IsMatch(text, $"(?<![A-Za-z]){Regex.Escape(term)}(?![A-Za-z])", RegexOptions.IgnoreCase))
                    {
                        problems.Add($"{where} contains forbidden term '{term}'");
                    }
                }

                foreach (var other in notOffered.Where(n => Regex.IsMatch(text, $@"\b{n}\b")))
                {
                    problems.Add($"{where} mentions {other}, which the hosted profile does not offer");
                }
            }
        }

        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    private static JsonElement HostedRules()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "src", "InfoSlides.Mcp.Tools", "Instructions", "hosted-rules.json")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return JsonDocument.Parse(File.ReadAllText(Path.Combine(dir.FullName, "src", "InfoSlides.Mcp.Tools", "Instructions", "hosted-rules.json"))).RootElement.Clone();
    }

    [Fact]
    public async Task ProfileTool_ReturnsAStableOpaqueIdAndTheName_AndNothingElse()
    {
        var subject = Guid.NewGuid().ToString();
        var first = await CallAsync(factory.MintToken(surface: "chatgpt", name: "Alice Example", subject: subject), "get_user_profile", new { });
        var second = await CallAsync(factory.MintToken(surface: "chatgpt", name: "Alice Example", subject: subject), "get_user_profile", new { });
        var other = await CallAsync(factory.MintToken(surface: "chatgpt", name: "Bob", subject: Guid.NewGuid().ToString()), "get_user_profile", new { });

        var a = JsonDocument.Parse(first.GetProperty("content")[0].GetProperty("text").GetString()!).RootElement;
        var b = JsonDocument.Parse(second.GetProperty("content")[0].GetProperty("text").GetString()!).RootElement;
        var c = JsonDocument.Parse(other.GetProperty("content")[0].GetProperty("text").GetString()!).RootElement;
        Assert.Equal(a.GetProperty("id").GetString(), b.GetProperty("id").GetString());
        Assert.NotEqual(a.GetProperty("id").GetString(), c.GetProperty("id").GetString());
        Assert.DoesNotContain(subject, a.GetProperty("id").GetString()!);
        Assert.Equal("Alice Example", a.GetProperty("name").GetString());
        Assert.Equal(new[] { "id", "name" }, a.EnumerateObject().Select(p => p.Name).OrderBy(n => n).ToArray());
    }

    [Theory]
    [InlineData("chatgpt", false)]
    [InlineData("gemini", true)]
    public async Task Initialize_ReturnsTheInstructionsOfTheCallersProfile(string surface, bool full)
    {
        var response = await factory.CreateClient().SendAsync(Rpc(Initialize(), factory.MintToken(surface: surface)));
        var instructions = (await ReadRpcAsync(response)).GetProperty("result").GetProperty("instructions").GetString();

        Assert.Equal(full ? InfoSlidesServerInstructions.Full : InfoSlidesServerInstructions.Hosted, instructions);
    }

    /// <summary>Muse callers are not offered the AI slide tools, so the instructions they get must not point at them.</summary>
    [Fact]
    public async Task Initialize_ForMuse_NamesNoAiSlideTool()
    {
        var response = await factory.CreateClient().SendAsync(Rpc(Initialize(), factory.MintToken(surface: "muse")));
        var instructions = (await ReadRpcAsync(response)).GetProperty("result").GetProperty("instructions").GetString()!;

        Assert.Equal(InfoSlidesServerInstructions.Hosted, instructions);
        Assert.All(AiSlideTools, tool => Assert.DoesNotContain(tool, instructions));
        Assert.Contains("get_tenant_info", instructions);
    }

    [Fact]
    public async Task ToolList_IsCachedPerCaller()
    {
        var response = await factory.CreateClient().SendAsync(Rpc(new { jsonrpc = "2.0", id = 2, method = "tools/list" }, factory.MintToken(surface: "chatgpt")));
        var result = (await ReadRpcAsync(response)).GetProperty("result");

        Assert.Equal(3600000, result.GetProperty("ttlMs").GetInt64());
        Assert.Equal("private", result.GetProperty("cacheScope").GetString());
    }
}

/// <summary>A tiny rate limit, in its own host so the other tests are unaffected.</summary>
public sealed class McpHostRateLimitTests : IClassFixture<McpHostRateLimitTests.LimitedFactory>
{
    private readonly LimitedFactory _factory;

    /// <summary>Creates the test class around a host that allows three requests a minute per caller.</summary>
    /// <param name="factory">The limited host.</param>
    public McpHostRateLimitTests(LimitedFactory factory) => _factory = factory;

    /// <summary>A host configured with three requests per minute.</summary>
    public sealed class LimitedFactory : McpHostFactory
    {
        /// <summary>Sets the limit.</summary>
        public LimitedFactory() => Settings["McpHost:RequestsPerMinute"] = "3";
    }

    [Fact]
    public async Task OneCallerIsLimited_AnotherIsNot()
    {
        var client = _factory.CreateClient();
        var busy = _factory.MintToken(surface: "chatgpt", subject: Guid.NewGuid().ToString());
        var calm = _factory.MintToken(surface: "chatgpt", subject: Guid.NewGuid().ToString());

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 5; i++)
        {
            statuses.Add((await client.SendAsync(Rpc(Initialize(), busy))).StatusCode);
        }

        Assert.Contains(HttpStatusCode.TooManyRequests, statuses);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Rpc(Initialize(), calm))).StatusCode);
    }
}
