using System.Text.Json.Serialization;

namespace MySync.Cli.Hosting;

/// <summary>
/// How ConsoleAppFramework reads an array option given as JSON (<c>["*.log","a,b"]</c>): the form
/// <c>KnownCommands.ArrangeForParsing</c> gathers repeated <c>--include</c>, <c>--exclude</c> and
/// <c>--host</c> into. Source-generated, because the trimmed binary has no reflection-based JSON
/// (and the CLI build turns it off too, so the tests see the same). Every type a command takes as
/// JSON belongs here.
/// </summary>
[JsonSerializable(typeof(string[]))]
internal sealed partial class CliArgumentsJsonContext : JsonSerializerContext;
