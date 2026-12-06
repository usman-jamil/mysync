using System.Text;
using MySync.Domain.Manifests;
using MySync.Domain.Notes;
using SharedKernel;
using Shouldly;
using Xunit;

namespace MySync.Domain.UnitTests.Notes;

public class NoteIdTests
{
    private static readonly DateTimeOffset Time = new(2026, 12, 6, 5, 29, 1, 123, TimeSpan.Zero);

    [Fact]
    public void Create_Should_WriteTheDocumentedForm()
    {
        var id = NoteId.Create(Time.AddTicks(4567), [0xa1, 0xb2, 0xc3, 0xd4]);

        id.Value.ShouldBe("20261206-052901123Z-a1b2c3d4");
        id.ShortId.ShouldBe("a1b2c3d4");
        id.CreatedUtc.ShouldBe(Time);
    }

    [Fact]
    public void Create_Should_UseUtc_WhateverTheOffset()
    {
        var id = NoteId.Create(new DateTimeOffset(2026, 12, 6, 7, 29, 1, 123, TimeSpan.FromHours(2)), [0, 0, 0, 1]);

        id.Value.ShouldBe("20261206-052901123Z-00000001");
    }

    [Fact]
    public void New_Should_BeRandom_AndParseBack()
    {
        var first = NoteId.New(Time);
        var second = NoteId.New(Time);

        first.ShouldNotBe(second);
        NoteId.TryParse(first.Value, out NoteId? parsed).ShouldBeTrue();
        parsed.ShouldBe(first);
        parsed.CreatedUtc.ShouldBe(Time);
    }

    [Fact]
    public void OrdinalOrder_Should_BeTimeOrder()
    {
        NoteId[] ids =
        [
            NoteId.Create(Time.AddDays(400), [0, 0, 0, 0]),
            NoteId.Create(Time.AddMilliseconds(1), [0, 0, 0, 0]),
            NoteId.Create(Time, [0xff, 0, 0, 0]),
            NoteId.Create(Time.AddSeconds(-1), [0xff, 0xff, 0xff, 0xff]),
        ];

        NoteId.Order(ids).ShouldBe([ids[3], ids[2], ids[1], ids[0]]);
    }

    [Theory]
    [InlineData("20261206-052901123Z-A1B2C3D4")] // uppercase hex
    [InlineData("20261206-052901123Z-a1b2c3d")] // short
    [InlineData("20261206-052901123Z-a1b2c3d45")] // long
    [InlineData("20261206-052901123z-a1b2c3d4")] // lowercase z
    [InlineData("20261206_052901123Z-a1b2c3d4")]
    [InlineData("20261306-052901123Z-a1b2c3d4")] // month 13
    [InlineData("20261206-252901123Z-a1b2c3d4")] // hour 25
    [InlineData("2026120+-052901123Z-a1b2c3d4")]
    [InlineData("20261206-05290112３Z-a1b2c3d4")] // a non-ASCII digit
    [InlineData(" 0261206-052901123Z-a1b2c3d4")]
    [InlineData("20261206-052901123Z-a1b2c3dg")]
    [InlineData("")]
    [InlineData(null)]
    public void TryParse_Should_RefuseAnythingElse(string? value) => NoteId.TryParse(value, out _).ShouldBeFalse();
}

public class NoteTextTests
{
    private static readonly NoteId Id = NoteId.Create(new DateTimeOffset(2026, 12, 6, 5, 29, 1, 123, TimeSpan.Zero), [1, 2, 3, 4]);

    private static Result<Note> Make(string text) => Note.Create(Id, Id.CreatedUtc, "usman@LAPTOP7", Revision.Initial, text);

    [Theory]
    [InlineData("Deployed build 412.", "Deployed build 412.")]
    [InlineData("a\r\nb\rc\n", "a\nb\nc")]
    [InlineData("\n \n\t\n  indented first line\nsecond  \n\n  \t", "  indented first line\nsecond")]
    [InlineData("tabs\tinside\tare kept", "tabs\tinside\tare kept")]
    [InlineData("inner\n\n\nblank lines kept", "inner\n\n\nblank lines kept")]
    [InlineData("ünïcode 🔑 kept", "ünïcode 🔑 kept")]
    public void Create_Should_NormaliseTheText(string text, string expected) => Make(text).Value.Text.ShouldBe(expected);

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\r\n\t \n")]
    public void Create_Should_RefuseEmptyText(string text) => Make(text).Error.Code.ShouldBe("Notes.Empty");

    [Theory]
    [InlineData("colour \u001b[31mred")]
    [InlineData("bell \u0007")]
    [InlineData("nul \0")]
    [InlineData("del \u007f")]
    [InlineData("c1 \u009b")]
    [InlineData("vertical\u000btab")]
    [InlineData("form\u000cfeed")]
    public void Create_Should_RefuseControlCharactersAndBrokenText(string text)
    {
        Error error = Make(text).Error;

        error.Code.ShouldBe("Notes.InvalidText");
        error.Description.ShouldNotContain(text);
    }

    [Fact]
    public void Create_Should_RefuseUnpairedSurrogates()
    {
        // Built here: attribute arguments can't hold an unpaired surrogate (it becomes U+FFFD).
        Make("lone " + (char)0xD800 + " high").Error.Code.ShouldBe("Notes.InvalidText");
        Make("lone low " + (char)0xDC00).Error.Code.ShouldBe("Notes.InvalidText");
        Make("paired " + char.ConvertFromUtf32(0x1F511)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public void Create_Should_AllowExactly16KiB_AndRefuseOneByteMore()
    {
        string limit = new string('é', Note.MaxTextBytes / 2);
        Encoding.UTF8.GetByteCount(limit).ShouldBe(Note.MaxTextBytes);

        Make(limit).IsSuccess.ShouldBeTrue();
        Make(limit + "x").Error.Code.ShouldBe("Notes.TooLong");
        Make(limit + "\n\n   ").IsSuccess.ShouldBeTrue(); // measured after trimming
    }

    [Fact]
    public void FirstLine_Should_BeTheTextUpToTheFirstLineBreak()
    {
        Make("one\ntwo").Value.FirstLine.ShouldBe("one");
        Make("only").Value.FirstLine.ShouldBe("only");
    }
}

public class NoteIdResolverTests
{
    private static readonly DateTimeOffset Time = new(2026, 12, 6, 5, 29, 1, 123, TimeSpan.Zero);
    private static readonly NoteId A = NoteId.Create(Time, [0xa1, 0xb2, 0xc3, 0xd4]);
    private static readonly NoteId B = NoteId.Create(Time.AddMinutes(1), [0xa1, 0xb2, 0xff, 0x00]);
    private static readonly NoteId C = NoteId.Create(Time.AddMinutes(2), [0x9f, 0x3e, 0x77, 0xc0]);
    private static readonly NoteId[] Ids = [A, B, C];

    [Theory]
    [InlineData("20261206-052901123Z-a1b2c3d4")]
    [InlineData("a1b2c3d4")]
    [InlineData("A1B2C3D4")]
    [InlineData("a1b2c")]
    [InlineData(" a1b2c3 ")]
    public void Resolve_Should_FindOneNote(string typed) => NoteIdResolver.Resolve(typed, Ids).Value.ShouldBe(A);

    [Fact]
    public void Resolve_Should_FindByAFourDigitPrefix() => NoteIdResolver.Resolve("9f3e", Ids).Value.ShouldBe(C);

    [Fact]
    public void AnAmbiguousPrefix_Should_NameEveryMatch()
    {
        Error error = NoteIdResolver.Resolve("a1b2", Ids).Error;

        error.Code.ShouldBe("Notes.AmbiguousId");
        error.Description.ShouldContain(A.Value);
        error.Description.ShouldContain(B.Value);
        error.Description.ShouldNotContain(C.Value);
    }

    [Theory]
    [InlineData("a1b")] // too short
    [InlineData("a1b2c3d4e")] // too long for a short ID
    [InlineData("zzzz")]
    [InlineData("ffff")]
    [InlineData("20261206-052901123Z-ffffffff")] // a full ID that isn't there
    [InlineData("")]
    public void Resolve_Should_SayNotFound(string typed) => NoteIdResolver.Resolve(typed, Ids).Error.Code.ShouldBe("Notes.NotFound");

    [Fact]
    public void TheSameShortIdTwice_Should_BeAmbiguous_ButTheFullIdShouldWork()
    {
        var twin = NoteId.Create(Time.AddDays(1), [0xa1, 0xb2, 0xc3, 0xd4]);

        NoteIdResolver.Resolve("a1b2c3d4", [A, twin]).Error.Code.ShouldBe("Notes.AmbiguousId");
        NoteIdResolver.Resolve(twin.Value, [A, twin]).Value.ShouldBe(twin);
    }
}
