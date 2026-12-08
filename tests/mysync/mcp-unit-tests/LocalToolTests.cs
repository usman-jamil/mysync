using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Shouldly;
using Xunit;

namespace MySync.Mcp.UnitTests;

/// <summary><c>list_local_folder</c>, <c>read_local_text</c> and <c>search_local_text</c> on a real disk (CLAUDE.md §10h).</summary>
public sealed class LocalToolTests
{
    private readonly McpWorld _world = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ListLocalFolder_Should_GiveEntries_ByName_WithKindSizeAndTime()
    {
        (McpHarness mcp, string root) = await StartAsync();
        await using McpHarness _ = mcp;
        await File.WriteAllTextAsync(Path.Combine(root, "b.txt"), "12345", Token);
        Directory.CreateDirectory(Path.Combine(root, "a-folder"));

        JsonElement listed = (await mcp.CallAsync("list_local_folder", new JsonObject { ["folder"] = root })).ShouldSucceed();

        listed.GetProperty("folder").GetString().ShouldBe(root);
        JsonElement[] items = [.. listed.GetProperty("items").EnumerateArray()];
        items.Select(item => item.GetProperty("name").GetString()).ShouldBe(["a-folder", "b.txt"]);
        items[0].GetProperty("kind").GetString().ShouldBe("folder");
        items[0].GetProperty("size").ValueKind.ShouldBe(JsonValueKind.Null);
        items[1].GetProperty("kind").GetString().ShouldBe("file");
        items[1].GetProperty("size").GetInt64().ShouldBe(5);
        items[1].GetProperty("modifiedUtc").GetString().ShouldEndWith("Z");
        listed.GetProperty("more").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task ListLocalFolder_Should_StopAtItsCap_AndSaySo()
    {
        (McpHarness mcp, string root) = await StartAsync();
        await using McpHarness _ = mcp;
        for (int index = 0; index < 510; index++)
        {
            await File.WriteAllTextAsync(Path.Combine(root, $"f{index:D4}.txt"), "", Token);
        }

        JsonElement listed = (await mcp.CallAsync("list_local_folder", new JsonObject { ["folder"] = root })).ShouldSucceed();

        listed.GetProperty("items").GetArrayLength().ShouldBe(500);
        listed.GetProperty("total").GetInt32().ShouldBe(510);
        listed.GetProperty("more").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task ListLocalFolder_Should_SayWhenItIsAFileOrMissing()
    {
        (McpHarness mcp, string root) = await StartAsync();
        await using McpHarness _ = mcp;
        await File.WriteAllTextAsync(Path.Combine(root, "a.txt"), "x", Token);

        (await mcp.CallAsync("list_local_folder", new JsonObject { ["folder"] = Path.Combine(root, "a.txt") })).ShouldFail("Local.NotAFolder");
        (await mcp.CallAsync("list_local_folder", new JsonObject { ["folder"] = Path.Combine(root, "nope") })).ShouldFail("Local.NotFound");
        (await mcp.CallAsync("list_local_folder", [])).ShouldFail("Mcp.InvalidArgument");
    }

    [Fact]
    public async Task ReadLocalText_Should_GiveLines_WithTotalsAndWhetherMoreFollows()
    {
        (McpHarness mcp, string root) = await StartAsync();
        await using McpHarness _ = mcp;
        string file = Path.Combine(root, "ten.txt");
        await File.WriteAllTextAsync(file, string.Concat(Enumerable.Range(1, 10).Select(n => $"line {n}\n")), Token);

        JsonElement read = (await mcp.CallAsync("read_local_text", new JsonObject { ["file"] = file, ["start_line"] = 3, ["max_lines"] = 4 })).ShouldSucceed();

        read.GetProperty("lines").EnumerateArray().Select(line => line.GetString()).ShouldBe(["line 3", "line 4", "line 5", "line 6"]);
        read.GetProperty("startLine").GetInt32().ShouldBe(3);
        read.GetProperty("endLine").GetInt64().ShouldBe(6);
        read.GetProperty("totalLines").GetInt64().ShouldBe(10);
        read.GetProperty("more").GetBoolean().ShouldBeTrue();
        read.GetProperty("encoding").GetString().ShouldBe("utf-8");
        read.GetProperty("lineEndings").GetString().ShouldBe("lf");

        JsonElement last = (await mcp.CallAsync("read_local_text", new JsonObject { ["file"] = file, ["start_line"] = 7 })).ShouldSucceed();
        last.GetProperty("lines").GetArrayLength().ShouldBe(4);
        last.GetProperty("more").GetBoolean().ShouldBeFalse();

        JsonElement past = (await mcp.CallAsync("read_local_text", new JsonObject { ["file"] = file, ["start_line"] = 50 })).ShouldSucceed();
        past.GetProperty("lines").GetArrayLength().ShouldBe(0);
        past.GetProperty("totalLines").GetInt64().ShouldBe(10);
    }

    [Fact]
    public async Task ReadLocalText_Should_TakeAtMost500Lines_And64KiB()
    {
        (McpHarness mcp, string root) = await StartAsync();
        await using McpHarness _ = mcp;
        string many = Path.Combine(root, "many.txt");
        await File.WriteAllTextAsync(many, string.Concat(Enumerable.Range(1, 2000).Select(n => $"{n}\n")), Token);
        string wide = Path.Combine(root, "wide.txt");
        await File.WriteAllTextAsync(wide, string.Concat(Enumerable.Range(1, 100).Select(_ => new string('w', 2000) + "\n")), Token);

        (await mcp.CallAsync("read_local_text", new JsonObject { ["file"] = many, ["max_lines"] = 501 })).ShouldFail("Mcp.InvalidArgument");
        JsonElement read = (await mcp.CallAsync("read_local_text", new JsonObject { ["file"] = many, ["max_lines"] = 500 })).ShouldSucceed();
        read.GetProperty("lines").GetArrayLength().ShouldBe(500);
        read.GetProperty("totalLines").GetInt64().ShouldBe(2000);

        JsonElement capped = (await mcp.CallAsync("read_local_text", new JsonObject { ["file"] = wide, ["max_lines"] = 500 })).ShouldSucceed();
        int bytes = capped.GetProperty("lines").EnumerateArray().Sum(line => Encoding.UTF8.GetByteCount(line.GetString()!));
        bytes.ShouldBeLessThanOrEqualTo(64 * 1024);
        capped.GetProperty("lines").GetArrayLength().ShouldBe(32);
        capped.GetProperty("more").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task AHugeFile_WithOneEndlessLine_Should_BeReadCut_InBoundedMemory()
    {
        (McpHarness mcp, string root) = await StartAsync();
        await using McpHarness _ = mcp;
        string file = Path.Combine(root, "huge.log");
        await using (FileStream stream = File.Create(file))
        {
            byte[] chunk = Encoding.ASCII.GetBytes(new string('x', 1024 * 1024));
            for (int index = 0; index < 48; index++)
            {
                await stream.WriteAsync(chunk, Token);
            }

            await stream.WriteAsync("\nsecond line\n"u8.ToArray(), Token);
        }

#pragma warning disable S1215 // measuring what a read holds on to is the point of this test
        long before = GC.GetTotalMemory(forceFullCollection: true);
        JsonElement read = (await mcp.CallAsync("read_local_text", new JsonObject { ["file"] = file })).ShouldSucceed();
        long held = GC.GetTotalMemory(forceFullCollection: false) - before;
#pragma warning restore S1215

        read.GetProperty("lines")[0].GetString()!.Length.ShouldBe(8 * 1024);
        read.GetProperty("lines")[1].GetString().ShouldBe("second line");
        read.GetProperty("cutLines").EnumerateArray().Select(line => line.GetInt64()).ShouldBe([1L]);
        read.GetProperty("totalLines").GetInt64().ShouldBe(2);
        read.GetProperty("size").GetInt64().ShouldBe(48 * 1024 * 1024 + 13);
        // The whole process's heap, so tests running alongside count too (22.8 MB once on Windows): the bound is
        // only below what holding the line would take, 48 MB of bytes (96 MB as a string).
        held.ShouldBeLessThan(40 * 1024 * 1024, "a 48 MB line must never be held whole");
    }

    [Fact]
    public async Task ABinaryFile_Should_BeRefused_WithItsSizeAndType()
    {
        (McpHarness mcp, string root) = await StartAsync();
        await using McpHarness _ = mcp;
        string file = Path.Combine(root, "photo.png");
        await File.WriteAllBytesAsync(file, [0x89, 0x50, 0x4E, 0x47, 0x00, 0x01, 0x02], Token);

        ToolResult result = await mcp.CallAsync("read_local_text", new JsonObject { ["file"] = file });

        result.ShouldFail("Local.NotText");
        result.Text.ShouldContain("7 bytes");
        result.Text.ShouldContain("image/png");
    }

    [Fact]
    public async Task InvalidUtf8AtTheStart_Should_BeNotText_ButLaterBeReplaced()
    {
        (McpHarness mcp, string root) = await StartAsync();
        await using McpHarness _ = mcp;
        string early = Path.Combine(root, "early.txt");
        await File.WriteAllBytesAsync(early, [(byte)'a', 0xC3, 0x28, (byte)'\n'], Token);
        string late = Path.Combine(root, "late.txt");
        await File.WriteAllBytesAsync(late, [.. Encoding.ASCII.GetBytes(new string('a', 9000) + "\n"), 0xFF, (byte)'b', (byte)'\n'], Token);

        (await mcp.CallAsync("read_local_text", new JsonObject { ["file"] = early })).ShouldFail("Local.NotText");
        JsonElement read = (await mcp.CallAsync("read_local_text", new JsonObject { ["file"] = late })).ShouldSucceed();
        read.GetProperty("lines")[1].GetString().ShouldBe("�b");
        read.GetProperty("invalidBytesReplaced").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task CrlfLines_Should_ComeWithoutTheirCarriageReturn()
    {
        (McpHarness mcp, string root) = await StartAsync();
        await using McpHarness _ = mcp;
        string file = Path.Combine(root, "windows.txt");
        await File.WriteAllTextAsync(file, "one\r\ntwo\r\nthree", Token);

        JsonElement read = (await mcp.CallAsync("read_local_text", new JsonObject { ["file"] = file })).ShouldSucceed();

        read.GetProperty("lines").EnumerateArray().Select(line => line.GetString()).ShouldBe(["one", "two", "three"]);
        read.GetProperty("lineEndings").GetString().ShouldBe("crlf");
        read.GetProperty("totalLines").GetInt64().ShouldBe(3);
    }

    [Fact]
    public async Task Utf16WithABom_AndAnEmptyFile_Should_BeRead()
    {
        (McpHarness mcp, string root) = await StartAsync();
        await using McpHarness _ = mcp;
        string utf16 = Path.Combine(root, "utf16.txt");
        await File.WriteAllTextAsync(utf16, "héllo\nwörld\n", Encoding.Unicode, Token);
        string empty = Path.Combine(root, "empty.txt");
        await File.WriteAllTextAsync(empty, "", Token);

        JsonElement read = (await mcp.CallAsync("read_local_text", new JsonObject { ["file"] = utf16 })).ShouldSucceed();
        read.GetProperty("lines").EnumerateArray().Select(line => line.GetString()).ShouldBe(["héllo", "wörld"]);
        read.GetProperty("encoding").GetString().ShouldBe("utf-16le");

        JsonElement nothing = (await mcp.CallAsync("read_local_text", new JsonObject { ["file"] = empty })).ShouldSucceed();
        nothing.GetProperty("totalLines").GetInt64().ShouldBe(0);
    }

    [Fact]
    public async Task ReadLocalText_Should_SayWhenItIsAFolderOrMissing()
    {
        (McpHarness mcp, string root) = await StartAsync();
        await using McpHarness _ = mcp;

        (await mcp.CallAsync("read_local_text", new JsonObject { ["file"] = root })).ShouldFail("Local.NotAFile");
        (await mcp.CallAsync("read_local_text", new JsonObject { ["file"] = Path.Combine(root, "nope.txt") })).ShouldFail("Local.NotFound");
    }

    [Fact]
    public async Task Search_Should_FindLines_WithContext_InEveryTextFileBelow()
    {
        (McpHarness mcp, string root) = await StartAsync();
        await using McpHarness _ = mcp;
        Directory.CreateDirectory(Path.Combine(root, "logs", "old"));
        await File.WriteAllTextAsync(Path.Combine(root, "logs", "app.log"), "start\nERROR disk full\nretry\n", Token);
        await File.WriteAllTextAsync(Path.Combine(root, "logs", "old", "app.1.log"), "error: timeout\n", Token);
        await File.WriteAllBytesAsync(Path.Combine(root, "logs", "core.bin"), [0, (byte)'E', (byte)'R', (byte)'R', (byte)'O', (byte)'R'], Token);

        JsonElement found = (await mcp.CallAsync("search_local_text", new JsonObject { ["path"] = root, ["pattern"] = "error", ["ignore_case"] = true })).ShouldSucceed();

        JsonElement[] matches = [.. found.GetProperty("matches").EnumerateArray()];
        matches.Length.ShouldBe(2);
        matches[0].GetProperty("file").GetString().ShouldBe(Path.Combine(root, "logs", "app.log"));
        matches[0].GetProperty("line").GetInt64().ShouldBe(2);
        matches[0].GetProperty("text").GetString().ShouldBe("ERROR disk full");
        matches[0].GetProperty("before").GetString().ShouldBe("start");
        matches[0].GetProperty("after").GetString().ShouldBe("retry");
        matches[1].GetProperty("before").ValueKind.ShouldBe(JsonValueKind.Null);
        matches[1].GetProperty("after").ValueKind.ShouldBe(JsonValueKind.Null);
        found.GetProperty("filesSkipped").GetInt32().ShouldBe(1);
        found.GetProperty("filesSearched").GetInt32().ShouldBe(2);

        JsonElement exact = (await mcp.CallAsync("search_local_text", new JsonObject { ["path"] = root, ["pattern"] = "error" })).ShouldSucceed();
        exact.GetProperty("matches").GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task Search_Should_TakeRegularExpressions_AndRefuseBadOnes()
    {
        (McpHarness mcp, string root) = await StartAsync();
        await using McpHarness _ = mcp;
        string file = Path.Combine(root, "a.txt");
        await File.WriteAllTextAsync(file, "id=42\nid=x\n", Token);

        JsonElement found = (await mcp.CallAsync("search_local_text", new JsonObject { ["path"] = file, ["pattern"] = @"^id=\d+$", ["regex"] = true })).ShouldSucceed();
        found.GetProperty("matches").EnumerateArray().Select(match => match.GetProperty("text").GetString()).ShouldBe(["id=42"]);

        (await mcp.CallAsync("search_local_text", new JsonObject { ["path"] = file, ["pattern"] = "(unclosed", ["regex"] = true })).ShouldFail("Local.InvalidPattern");
        (await mcp.CallAsync("search_local_text", new JsonObject { ["path"] = file, ["pattern"] = @"(a)\1", ["regex"] = true })).ShouldFail("Local.InvalidPattern");
        (await mcp.CallAsync("search_local_text", new JsonObject { ["path"] = file, ["pattern"] = new string('a', 1001) })).ShouldFail("Local.InvalidPattern");
    }

    [Fact]
    public async Task Search_Should_StopAtMaxMatches_AndSaySo()
    {
        (McpHarness mcp, string root) = await StartAsync();
        await using McpHarness _ = mcp;
        string file = Path.Combine(root, "a.txt");
        await File.WriteAllTextAsync(file, string.Concat(Enumerable.Range(1, 300).Select(n => $"hit {n}\n")), Token);

        JsonElement three = (await mcp.CallAsync("search_local_text", new JsonObject { ["path"] = file, ["pattern"] = "hit", ["max_matches"] = 3 })).ShouldSucceed();
        three.GetProperty("matches").GetArrayLength().ShouldBe(3);
        three.GetProperty("matches")[2].GetProperty("after").GetString().ShouldBe("hit 4");
        three.GetProperty("more").GetBoolean().ShouldBeTrue();

        (await mcp.CallAsync("search_local_text", new JsonObject { ["path"] = file, ["pattern"] = "hit", ["max_matches"] = 201 })).ShouldFail("Mcp.InvalidArgument");
        JsonElement all = (await mcp.CallAsync("search_local_text", new JsonObject { ["path"] = file, ["pattern"] = "hit", ["max_matches"] = 200 })).ShouldSucceed();
        all.GetProperty("matches").GetArrayLength().ShouldBe(200);
    }

    [Fact]
    public async Task ARunawayPattern_Should_EndQuickly()
    {
        (McpHarness mcp, string root) = await StartAsync();
        await using McpHarness _ = mcp;
        string file = Path.Combine(root, "a.txt");
        await File.WriteAllTextAsync(file, string.Concat(Enumerable.Range(1, 200).Select(_ => new string('a', 5000) + "!\n")), Token);

        var clock = Stopwatch.StartNew();
        JsonElement found = (await mcp.CallAsync("search_local_text", new JsonObject { ["path"] = file, ["pattern"] = "(a+)+$", ["regex"] = true })).ShouldSucceed();

        clock.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(10));
        found.GetProperty("matches").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task TheTimeLimit_Should_EndASearch_WithWhatItFound()
    {
        McpMachine machine = _world.DiskMachine("laptop");
        string root = machine.Folder.RootPath;
        await File.WriteAllTextAsync(Path.Combine(root, "a.txt"), "needle\n", Token);
        await using McpHarness mcp = machine.Connect(options => options with { SearchTimeLimit = TimeSpan.Zero });
        await mcp.InitializeAsync();

        JsonElement found = (await mcp.CallAsync("search_local_text", new JsonObject { ["path"] = root, ["pattern"] = "needle" })).ShouldSucceed();

        found.GetProperty("timedOut").GetBoolean().ShouldBeTrue();
    }

    private async Task<(McpHarness Mcp, string Root)> StartAsync()
    {
        McpMachine machine = _world.DiskMachine("laptop");
        McpHarness mcp = machine.Connect();
        await mcp.InitializeAsync();
        return (mcp, machine.Folder.RootPath);
    }
}
