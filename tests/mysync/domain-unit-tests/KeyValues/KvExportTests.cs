using System.Text.Json;
using MySync.Domain.KeyValues;
using Shouldly;
using Xunit;

namespace MySync.Domain.UnitTests.KeyValues;

/// <summary>
/// The exact text of each format. Running the output in real shells is
/// <c>infrastructure-unit-tests/KeyValues/KvExportExecutionTests</c>.
/// </summary>
public class KvExportTests
{
    private static KeyValuePair<KvKey, string> Pair(string key, string value) => new(KvKey.Create(key).Value, value);

    [Fact]
    public void Dotenv_Should_EscapeInsideDoubleQuotes()
    {
        KvExportOutput output = KvExport.Write(
            [Pair("B", "a\\b\"c$d`e\nf\rg\th 'i' ü"), Pair("A", "plain")], KvExportFormat.Dotenv);

        output.Text.ShouldBe("A=\"plain\"\nB=\"a\\\\b\\\"c\\$d\\`e\\nf\\rg\\th 'i' ü\"\n");
        output.LeftOut.ShouldBeEmpty();
    }

    [Fact]
    public void Shell_Should_SingleQuote_WithEmbeddedQuotesClosedAndReopened()
    {
        KvExportOutput output = KvExport.Write([Pair("K", "it's $(rm -rf ~) `x` ; && \"q\"\nline 2\n")], KvExportFormat.Shell);

        output.Text.ShouldBe("export K='it'\\''s $(rm -rf ~) `x` ; && \"q\"\nline 2\n'\n");
    }

    [Fact]
    public void PowerShell_Should_DoubleEveryKindOfSingleQuote_OnOneLine()
    {
        KvExportOutput output = KvExport.Write(
            [Pair("K", "it's ‘curly’ ‚low‛ $env:HOME `n \"q\""), Pair("E", string.Empty)], KvExportFormat.PowerShell);

        output.Text.ShouldBe("$env:E = ''\n$env:K = 'it''s ‘‘curly’’ ‚‚low‛‛ $env:HOME `n \"q\"'\n");
    }

    [Theory]
    [InlineData("a\nb", "'a' + \"`n\" + 'b'")]
    [InlineData("a\r\nb\n", "'a' + \"`r\" + \"`n\" + 'b' + \"`n\"")]
    [InlineData("\n'@\nx", "\"`n\" + '''@' + \"`n\" + 'x'")]
    [InlineData("\n", "\"`n\"")]
    [InlineData("", "''")]
    public void PowerShell_Should_JoinLines_SoEveryPairIsOneLine(string value, string expected) =>
        KvExport.PowerShellQuote(value).ShouldBe(expected);

    [Fact]
    public void Json_Should_KeepEveryKey_InOrdinalOrder()
    {
        KvExportOutput output = KvExport.Write([Pair("b.key", "x\"y\n"), Pair("A-1", "é"), Pair("_z", string.Empty)], KvExportFormat.Json);

        output.LeftOut.ShouldBeEmpty();
        using var document = JsonDocument.Parse(output.Text);
        document.RootElement.EnumerateObject().Select(property => (property.Name, property.Value.GetString())).ShouldBe(
            [("A-1", "é"), ("_z", string.Empty), ("b.key", "x\"y\n")]);
        output.Text.ShouldEndWith("}\n");
    }

    [Theory]
    [InlineData(KvExportFormat.Dotenv)]
    [InlineData(KvExportFormat.Shell)]
    [InlineData(KvExportFormat.PowerShell)]
    public void KeysThatArentEnvironmentNames_Should_BeLeftOut_AndReported(KvExportFormat format)
    {
        KvExportOutput output = KvExport.Write([Pair("api.url", "x"), Pair("OK", "y"), Pair("my-key", "z")], format);

        output.LeftOut.Select(key => key.Value).ShouldBe(["api.url", "my-key"]);
        output.Text.ShouldNotContain("api.url");
        output.Text.ShouldNotContain("my-key");
        output.Text.ShouldContain("OK");
    }

    [Fact]
    public void Keys_Should_BeWrittenInOrdinalOrder()
    {
        KvExportOutput output = KvExport.Write([Pair("b", "1"), Pair("B", "2"), Pair("_", "3"), Pair("a", "4")], KvExportFormat.Shell);

        output.Text.ShouldBe("export B='2'\nexport _='3'\nexport a='4'\nexport b='1'\n");
    }

    [Fact]
    public void NoPairs_Should_BeEmptyText_OrAnEmptyObject()
    {
        KvExport.Write([], KvExportFormat.Shell).Text.ShouldBe(string.Empty);
        KvExport.Write([], KvExportFormat.Json).Text.ShouldBe("{}\n");
    }
}
