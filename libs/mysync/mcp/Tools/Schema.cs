using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace MySync.Mcp.Tools;

/// <summary>Builds a tool's input schema (JSON Schema): an object of named properties, nothing else accepted.</summary>
internal static class Schema
{
    public static string Share { get; } = String("share", "The share's name (or its share ID).");

    public static string Object(IReadOnlyList<string> required, params string[] properties) =>
        "{\"type\":\"object\",\"properties\":{" + string.Join(",", properties) + "},\"required\":["
        + string.Join(",", required.Select(Quote)) + "],\"additionalProperties\":false}";

    public static string String(string name, string description) =>
        $"{Quote(name)}:{{\"type\":\"string\",\"description\":{Quote(description)}}}";

    public static string Strings(string name, string description) =>
        $"{Quote(name)}:{{\"type\":\"array\",\"items\":{{\"type\":\"string\"}},\"description\":{Quote(description)}}}";

    public static string Boolean(string name, string description, bool fallback = false) =>
        $"{Quote(name)}:{{\"type\":\"boolean\",\"default\":{(fallback ? "true" : "false")},\"description\":{Quote(description)}}}";

    public static string Integer(string name, int minimum, int maximum, int fallback, string description) =>
        $"{Quote(name)}:{{\"type\":\"integer\",\"minimum\":{Number(minimum)},\"maximum\":{Number(maximum)},\"default\":{Number(fallback)},\"description\":{Quote(description)}}}";

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Quote(string text) => "\"" + JsonEncodedText.Encode(text, JavaScriptEncoder.UnsafeRelaxedJsonEscaping) + "\"";
}
