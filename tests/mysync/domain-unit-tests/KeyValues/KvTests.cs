using System.Text;
using MySync.Domain.KeyValues;
using MySync.Domain.Notes;
using MySync.Domain.Storage;
using SharedKernel;
using Shouldly;
using Xunit;
using static MySync.Domain.UnitTests.TestSupport.Fixtures;

namespace MySync.Domain.UnitTests.KeyValues;

public class KvKeyTests
{
    [Theory]
    [InlineData("A")]
    [InlineData("_")]
    [InlineData("z")]
    [InlineData("DB_PASSWORD")]
    [InlineData("api.url")]
    [InlineData("my-key")]
    [InlineData("_9.-")]
    [InlineData("a0123456789")]
    public void TryCreate_Should_AcceptTheSyntax(string value)
    {
        KvKey.TryCreate(value, out KvKey? key).ShouldBeTrue();
        key.Value.ShouldBe(value);
    }

    [Fact]
    public void TheLength_Should_BeAtMost128()
    {
        KvKey.TryCreate("K" + new string('x', 127), out _).ShouldBeTrue();
        KvKey.TryCreate("K" + new string('x', 128), out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("9LIVES")]
    [InlineData("-dash")]
    [InlineData(".dot")]
    [InlineData("has space")]
    [InlineData("slash/key")]
    [InlineData("back\\slash")]
    [InlineData("ünicode")]
    [InlineData("KEY\n")]
    [InlineData("a:b")]
    [InlineData("$HOME")]
    public void TryCreate_Should_RefuseAnythingElse(string? value) => KvKey.TryCreate(value, out _).ShouldBeFalse();

    [Fact]
    public void AnInvalidKey_Should_NotBeRepeatedInTheError()
    {
        Error error = KvKey.Create("my secret value").Error;

        error.Code.ShouldBe("Kv.InvalidKey");
        error.Description.ShouldNotContain("secret");
    }

    [Theory]
    [InlineData("DB_PASSWORD", true)]
    [InlineData("_x9", true)]
    [InlineData("api.url", false)]
    [InlineData("my-key", false)]
    public void IsEnvironmentName_Should_RefuseDotsAndDashes(string value, bool expected) =>
        KvKey.Create(value).Value.IsEnvironmentName.ShouldBe(expected);

    [Fact]
    public void Keys_Should_BeCaseSensitive() => KvKey.Create("Api_Key").Value.ShouldNotBe(KvKey.Create("API_KEY").Value);
}

public class KvEntryTests
{
    private static readonly KvKey Key = KvKey.Create("TLS_CERT").Value;

    private static Result<KvEntry> Make(string value) => KvEntry.Create(Key, value, DateTimeOffset.UnixEpoch, "usman@LAPTOP7");

    [Theory]
    [InlineData("")]
    [InlineData(" keep  spaces \n")]
    [InlineData("-----BEGIN CERTIFICATE-----\r\nMIIB\n-----END CERTIFICATE-----\n")]
    [InlineData("tab\tbell\u0007escape\u001b")]
    [InlineData("🔑 ünïcode")]
    public void Create_Should_KeepTheValueExactly(string value) => Make(value).Value.Value.ShouldBe(value);

    [Fact]
    public void Create_Should_AllowExactly64KiB_AndRefuseOneByteMore()
    {
        string limit = new string('€', KvEntry.MaxValueBytes / 3) + "x";
        Encoding.UTF8.GetByteCount(limit).ShouldBe(KvEntry.MaxValueBytes);

        Make(limit).IsSuccess.ShouldBeTrue();
        Make(limit + "x").Error.Code.ShouldBe("Kv.ValueTooLong");
    }

    [Fact]
    public void Create_Should_RefuseNulAndBrokenText_WithoutShowingTheValue()
    {
        // Built here: attribute arguments can't hold an unpaired surrogate (it becomes U+FFFD).
        foreach (string value in new[] { "s3cr3t\0after", "s3cr3t" + (char)0xD800 })
        {
            Error error = Make(value).Error;

            error.Code.ShouldBe("Kv.InvalidValue");
            error.Description.ShouldNotContain("s3cr3t");
        }
    }

    [Fact]
    public void ToString_Should_NeverShowTheValue() => Make("s3cr3t").Value.ToString().ShouldBe("TLS_CERT");

    [Fact]
    public void CaseCollision_Should_NameBothKeys()
    {
        Error error = KvErrors.CaseCollision(KvKey.Create("API_KEY").Value, KvKey.Create("Api_Key").Value);

        error.Code.ShouldBe("Kv.CaseCollision");
        error.Description.ShouldContain("API_KEY");
        error.Description.ShouldContain("Api_Key");
    }
}

public class NotesAndKvLayoutTests
{
    private static readonly ShareLayout Layout = ShareLayout.For(Share());

    [Fact]
    public void Names_Should_MatchTheDocumentedLayout()
    {
        Layout.NotesPrefix.ShouldBe("shares/0b6f3c1e-8f0a-4c43-9d3e-5a1f2b7c9e10/notes/");
        Layout.KvPrefix.ShouldBe("shares/0b6f3c1e-8f0a-4c43-9d3e-5a1f2b7c9e10/kv/");
        Layout.Note(NoteId.Create(new DateTimeOffset(2026, 12, 6, 5, 29, 1, 123, TimeSpan.Zero), [0xa1, 0xb2, 0xc3, 0xd4]))
            .ShouldBe("shares/0b6f3c1e-8f0a-4c43-9d3e-5a1f2b7c9e10/notes/20261206-052901123Z-a1b2c3d4.json");
        Layout.Kv(KvKey.Create("DB_PASSWORD").Value).ShouldBe("shares/0b6f3c1e-8f0a-4c43-9d3e-5a1f2b7c9e10/kv/DB_PASSWORD.json");
    }

    [Theory]
    [InlineData("DB_PASSWORD")]
    [InlineData("a.json")]
    [InlineData("x-")]
    [InlineData("_")]
    public void Kv_Should_RoundTrip(string key)
    {
        Layout.TryParseKv(Layout.Kv(KvKey.Create(key).Value), out KvKey? parsed).ShouldBeTrue();
        parsed.Value.ShouldBe(key);
    }

    [Fact]
    public void Note_Should_RoundTrip()
    {
        var id = NoteId.New(DateTimeOffset.UtcNow);

        Layout.TryParseNote(Layout.Note(id), out NoteId? parsed).ShouldBeTrue();
        parsed.ShouldBe(id);
    }

    [Theory]
    [InlineData("shares/0b6f3c1e-8f0a-4c43-9d3e-5a1f2b7c9e10/notes/20261206-052901123Z-a1b2c3d4")]
    [InlineData("shares/0b6f3c1e-8f0a-4c43-9d3e-5a1f2b7c9e10/notes/20261206-052901123Z-A1B2C3D4.json")]
    [InlineData("shares/0b6f3c1e-8f0a-4c43-9d3e-5a1f2b7c9e10/notes/sub/20261206-052901123Z-a1b2c3d4.json")]
    [InlineData("shares/0b6f3c1e-8f0a-4c43-9d3e-5a1f2b7c9e10/notes/readme.txt")]
    [InlineData("shares/0b6f3c1e-8f0a-4c43-9d3e-5a1f2b7c9e10/kv/20261206-052901123Z-a1b2c3d4.json")]
    [InlineData("shares/1b6f3c1e-8f0a-4c43-9d3e-5a1f2b7c9e10/notes/20261206-052901123Z-a1b2c3d4.json")]
    [InlineData("shares/0b6f3c1e-8f0a-4c43-9d3e-5a1f2b7c9e10/notes/.json")]
    public void TryParseNote_Should_RefuseAnythingElse(string blobName) => Layout.TryParseNote(blobName, out _).ShouldBeFalse();

    [Theory]
    [InlineData("shares/0b6f3c1e-8f0a-4c43-9d3e-5a1f2b7c9e10/kv/DB_PASSWORD")]
    [InlineData("shares/0b6f3c1e-8f0a-4c43-9d3e-5a1f2b7c9e10/kv/.json")]
    [InlineData("shares/0b6f3c1e-8f0a-4c43-9d3e-5a1f2b7c9e10/kv/not a key.json")]
    [InlineData("shares/0b6f3c1e-8f0a-4c43-9d3e-5a1f2b7c9e10/kv/sub/KEY.json")]
    [InlineData("shares/0b6f3c1e-8f0a-4c43-9d3e-5a1f2b7c9e10/notes/KEY.json")]
    [InlineData("shares/1b6f3c1e-8f0a-4c43-9d3e-5a1f2b7c9e10/kv/KEY.json")]
    [InlineData("shares/0b6f3c1e-8f0a-4c43-9d3e-5a1f2b7c9e10/kv/9KEY.json")]
    public void TryParseKv_Should_RefuseAnythingElse(string blobName) => Layout.TryParseKv(blobName, out _).ShouldBeFalse();
}
