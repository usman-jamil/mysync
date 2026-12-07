using System.Net;
using System.Text.Json;
using Shouldly;
using Xunit;

namespace MySync.LocalSiteHost.UnitTests;

/// <summary>Notes through the page: list, add, delete, and the other tabs told (CLAUDE.md §10g).</summary>
public sealed class NotesTests : IAsyncLifetime
{
    private readonly WebWorld _world = new();
    private SiteHarness _site = null!;

    public async ValueTask InitializeAsync()
    {
        WebMachine laptop = _world.Machine("laptop");
        laptop.Write("a.txt", "a");
        await laptop.CreateAsync("app-config");
        _site = await SiteHarness.StartAsync(laptop);
    }

    public ValueTask DisposeAsync() => _site.DisposeAsync();

    [Fact]
    public async Task Notes_Should_BeListedAddedAndDeleted_AndOtherTabsTold()
    {
        (await _site.GetJsonAsync("/api/notes")).GetProperty("total").GetInt32().ShouldBe(0);
        await using EventStream otherTab = await _site.EventsAsync();

        using HttpResponseMessage added = await _site.PostAsync("/api/notes", JsonSerializer.Serialize(new { text = "Deployed build 412.\nAll good." }));

        added.StatusCode.ShouldBe(HttpStatusCode.Created);
        JsonElement note = JsonDocument.Parse(await added.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).RootElement.GetProperty("note");
        note.GetProperty("text").GetString().ShouldBe("Deployed build 412.\nAll good.");
        note.GetProperty("author").GetString().ShouldBe("laptop");
        (await otherTab.NextAsync("notes-changed")).Data.GetProperty("what").GetString().ShouldBe("notes");

        JsonElement list = await _site.GetJsonAsync("/api/notes");
        list.GetProperty("total").GetInt32().ShouldBe(1);
        list.GetProperty("shareName").GetString().ShouldBe("app-config");

        using HttpResponseMessage deleted = await _site.PostAsync("/api/notes/delete", JsonSerializer.Serialize(new { id = note.GetProperty("shortId").GetString() }));
        deleted.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await otherTab.NextAsync("notes-changed")).Type.ShouldBe("notes-changed");
        (await _site.GetJsonAsync("/api/notes")).GetProperty("total").GetInt32().ShouldBe(0);
        (await _site.GetJsonAsync("/api/state")).GetProperty("activity").EnumerateArray().Select(line => line.GetProperty("text").GetString())
            .ShouldContain(text => text!.StartsWith("Added note", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ANoteOverTheLimit_Should_BeRefusedWithItsOwnError()
    {
        using HttpResponseMessage response = await _site.PostAsync("/api/notes", JsonSerializer.Serialize(new { text = new string('x', 16 * 1024 + 1) }));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("Notes.TooLong");
        _world.Notes.Operations.ShouldNotContain(operation => operation.StartsWith("create", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("{\"text\":\"\"}", "Notes.Empty")]
    [InlineData("{\"text\":\"bell \\u0007\"}", "Notes.InvalidText")]
    public async Task ABadNote_Should_BeRefused(string body, string code)
    {
        using HttpResponseMessage response = await _site.PostAsync("/api/notes", body);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain(code);
    }

    [Fact]
    public async Task DeletingAMissingNote_Should_Be404()
    {
        using HttpResponseMessage response = await _site.PostAsync("/api/notes/delete", "{\"id\":\"abcd1234\"}");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
