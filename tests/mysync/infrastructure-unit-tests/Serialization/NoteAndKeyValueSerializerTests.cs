using System.Text;
using MySync.Domain.KeyValues;
using MySync.Domain.Manifests;
using MySync.Domain.Notes;
using MySync.Infrastructure.Serialization;
using SharedKernel;
using Shouldly;
using Xunit;

namespace MySync.Infrastructure.UnitTests.Serialization;

/// <summary>The stored documents of notes and key/value pairs: shapes pinned, read strictly, errors never quoting content.</summary>
public class NoteAndKeyValueSerializerTests
{
    private const string Blob = "shares/x/notes/20261206-052901123Z-a1b2c3d4.json";
    private static readonly NoteId Id = NoteId.Create(new DateTimeOffset(2026, 12, 6, 5, 29, 1, 123, TimeSpan.Zero), [0xa1, 0xb2, 0xc3, 0xd4]);
    private static readonly KvKey Key = KvKey.Create("DB_PASSWORD").Value;

    private static Note MakeNote(string text = "Deployed build 412.\nConfig is in deploy/app.yml.")
    {
        Revision.TryCreate(42, out Revision? revision).ShouldBeTrue();
        return Note.Create(Id, Id.CreatedUtc, "usman@LAPTOP7", revision, text).Value;
    }

    private static KvEntry MakeEntry(string value = "s3cr3t") =>
        KvEntry.Create(Key, value, new DateTimeOffset(2026, 12, 6, 5, 31, 44, 902, TimeSpan.Zero), "usman@LAPTOP7").Value;

    [Fact]
    public void ANote_Should_SerializeToThisExactJson()
    {
        string json = Encoding.UTF8.GetString(new NoteSerializer().Serialize(MakeNote()));

        json.ShouldBe("""{"format":1,"id":"20261206-052901123Z-a1b2c3d4","createdUtc":"2026-12-06T05:29:01.123Z","author":"usman@LAPTOP7","revision":42,"text":"Deployed build 412.\nConfig is in deploy/app.yml."}""");
    }

    [Fact]
    public void APair_Should_SerializeToThisExactJson()
    {
        string json = Encoding.UTF8.GetString(new KeyValueSerializer().Serialize(MakeEntry()));

        json.ShouldBe("""{"format":1,"key":"DB_PASSWORD","updatedUtc":"2026-12-06T05:31:44.902Z","updatedBy":"usman@LAPTOP7","value":"s3cr3t"}""");
    }

    [Fact]
    public void ANote_Should_RoundTrip()
    {
        NoteSerializer serializer = new();
        Note note = MakeNote("ünïcode 🔑 <b>&amp;</b> \"quoted\"\n\ttab");

        serializer.Deserialize(serializer.Serialize(note), Id, Blob).Value.ShouldBe(note);
    }

    [Fact]
    public void APair_Should_RoundTripEveryCharacterExactly()
    {
        KeyValueSerializer serializer = new();
        string value = "line\r\n\u2028\u001b[0m'\"\\</script>🔑" + new string('é', 1000);

        KvEntry read = serializer.Deserialize(serializer.Serialize(MakeEntry(value)), Key, Blob).Value;

        read.Value.ShouldBe(value);
        read.UpdatedUtc.ShouldBe(MakeEntry().UpdatedUtc);
        read.UpdatedBy.ShouldBe("usman@LAPTOP7");
    }

    [Fact]
    public void ANewerFormat_Should_AskForAnUpgrade()
    {
        new NoteSerializer().Deserialize("""{"format":2,"somethingNew":true}"""u8, Id, Blob).Error.Code.ShouldBe("Notes.UnsupportedFormat");
        Error error = new KeyValueSerializer().Deserialize("""{"format":2,"value":"s3cr3t"}"""u8, Key, Blob).Error;
        error.Code.ShouldBe("Kv.UnsupportedFormat");
        error.Description.ShouldContain("Upgrade mysync");
        error.Description.ShouldNotContain("s3cr3t");
    }

    [Theory]
    [InlineData("""{ "value": "s3cr3t" """)]
    [InlineData("""{"format":1,"key":"OTHER","updatedUtc":"2026-12-06T05:31:44Z","updatedBy":"x","value":"s3cr3t"}""")]
    [InlineData("""{"format":1,"key":"DB_PASSWORD","updatedUtc":"2026-12-06T05:31:44Z","updatedBy":"x"}""")]
    [InlineData("""{"format":1,"key":"DB_PASSWORD","updatedUtc":"never","updatedBy":"x","value":"s3cr3t"}""")]
    [InlineData("""{"key":"DB_PASSWORD","updatedUtc":"2026-12-06T05:31:44Z","updatedBy":"x","value":"s3cr3t"}""")]
    [InlineData("""{"format":1,"key":"DB_PASSWORD","updatedUtc":"2026-12-06T05:31:44Z","updatedBy":"x","value":"s3cr3t\u0000"}""")]
    [InlineData("""["s3cr3t"]""")]
    [InlineData("null")]
    public void AMalformedPair_Should_NameTheBlob_NeverTheValue(string json)
    {
        Error error = new KeyValueSerializer().Deserialize(Encoding.UTF8.GetBytes(json), Key, Blob).Error;

        error.Code.ShouldBe("Kv.Malformed");
        error.Description.ShouldContain(Blob);
        error.Description.ShouldNotContain("s3cr3t");
    }

    [Theory]
    [InlineData("""{"format":1,"id":"20261206-052901123Z-ffffffff","createdUtc":"2026-12-06T05:29:01.123Z","author":"a","revision":1,"text":"hi"}""")]
    [InlineData("""{"format":1,"id":"20261206-052901123Z-a1b2c3d4","createdUtc":"2026-12-06T05:29:01.123Z","author":"a","revision":0,"text":"hi"}""")]
    [InlineData("""{"format":1,"id":"20261206-052901123Z-a1b2c3d4","createdUtc":"2026-12-06T05:29:01.123Z","author":"a","revision":1,"text":"   "}""")]
    [InlineData("""{"format":1,"id":"20261206-052901123Z-a1b2c3d4","createdUtc":"2026-12-06T05:29:01.123Z","author":"a","revision":1,"text":"\u001b[2J"}""")]
    [InlineData("""{"format":1,"id":"20261206-052901123Z-a1b2c3d4","createdUtc":"2026-12-06T05:29:01.123Z","revision":1,"text":"hi"}""")]
    [InlineData("""not json""")]
    public void AMalformedNote_Should_BeReported(string json) =>
        new NoteSerializer().Deserialize(Encoding.UTF8.GetBytes(json), Id, Blob).Error.Code.ShouldBe("Notes.Malformed");

    [Fact]
    public void InvalidUtf8_Should_BeMalformed() =>
        new KeyValueSerializer().Deserialize(new byte[] { 0x7b, 0xff, 0xfe, 0x7d }, Key, Blob).Error.Code.ShouldBe("Kv.Malformed");
}
