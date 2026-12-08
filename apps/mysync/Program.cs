using System.Globalization;
using ConsoleAppFramework;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MySync.Application;
using MySync.Cli;
using MySync.Cli.Commands;
using MySync.Cli.Hosting;
using MySync.Cli.Rendering;
using MySync.Infrastructure;
using MySync.LocalSiteAssets;
using MySync.SiteAssets;
using MySync.Storage.Azure;
using MySync.Storage.S3;
using Serilog;
using Serilog.Core;
using Serilog.Events;

// Empty builder on purpose: the default one reads appsettings.json and user secrets from the
// content root, which for a CLI is the folder being synced. Environment variables are the
// only configuration source (CLAUDE.md §5).
HostApplicationBuilder builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
builder.Configuration.AddEnvironmentVariables();

// Set from --verbose / --quiet once the global options are parsed.
var logLevel = new LoggingLevelSwitch(LogEventLevel.Warning);

// stderr only: stdout carries --json output. While mysync tui has the screen, the log is held in
// memory instead (SwitchableLogSink), so nothing is written over the interface.
var logSink = new SwitchableLogSink(new LoggerConfiguration()
    .MinimumLevel.Verbose()
    .WriteTo.Console(
        formatProvider: CultureInfo.InvariantCulture,
        standardErrorFromLevel: LogEventLevel.Verbose)
    .CreateLogger());
builder.Services.AddSingleton(logSink);
builder.Services.AddSerilog(logger => logger
    .MinimumLevel.ControlledBy(logLevel)
    .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
    .WriteTo.Sink(logSink));

// ConsoleAppFramework owns Ctrl+C and the process lifetime; the host's banner is noise.
builder.Services.Configure<ConsoleLifetimeOptions>(options => options.SuppressStatusMessages = true);

ConsoleOutput.Configure();

// What a previous update may have left next to the executable (Windows keeps the old .exe until now).
MySync.Infrastructure.Updates.UpdateLeftovers.RemoveNextTo(Environment.ProcessPath);

// A typo ("mysync snyc") would otherwise print the help and exit 0.
if (KnownCommands.FindUnknown(args) is { } unknown)
{
    await Console.Error.WriteLineAsync($"'{unknown}' is not a mysync command. Run 'mysync --help' to see them.");
    return ExitCodes.UsageOrConfiguration;
}

// "mysync sync <share>", "mysync sync --name": say what replaced them, rather than a generic parse error.
if (KnownCommands.FindRemovedUsage(args) is { } removed)
{
    await Console.Error.WriteLineAsync(removed);
    return ExitCodes.UsageOrConfiguration;
}

// MYSYNC_PROVIDER and MYSYNC_PARALLELISM, parsed once; a bad value is reported by the first
// command that needs it, not here (CLAUDE.md §5).
var environment = new CliEnvironment(builder.Configuration);
builder.Services.AddSingleton(environment);
builder.Services.AddSingleton(environment.SyncOptions);
builder.Services.AddTransient<CommandRunner>();

// mysync clone runs the clone in the folder it picked: this same composition, built again with the
// share root set there (FolderCloneRunner). The current directory never changes.
builder.Services.AddSingleton(provider => new FolderCloneRunner(builder.Services, provider));
builder.Services.AddSingleton<MySync.Application.Abstractions.Composition.ICloneRunner>(provider => provider.GetRequiredService<FolderCloneRunner>());
builder.Services.AddSingleton<MySync.Application.Abstractions.Composition.IFolderScopes>(provider => provider.GetRequiredService<FolderCloneRunner>());

builder.Services
    .AddApplication()
    .AddInfrastructure()
    .AddSiteAssets()
    .AddLocalSiteAssets();

// An unknown provider registers nothing here; it is reported as ConfigurationErrors.UnknownProvider
// (exit 2) by the first command that needs storage, so --help and --version still work.
ReleaseSourceSelector.Register(
    builder.Services,
    builder.Configuration,
    System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "0.0.0");

switch (environment.Provider)
{
    case StorageProvider.AzureBlob:
        builder.Services.AddAzureBlobStorage();
        break;
    case StorageProvider.S3:
        builder.Services.AddS3Storage();
        break;
}

// Publications may go to another provider than the shares (MYSYNC_PUBLISH_PROVIDER); files are then
// streamed through this machine, since neither provider can read the other's objects.
switch (environment.PublishProvider)
{
    case StorageProvider.AzureBlob:
        builder.Services.AddAzureStaticWebsitePublishing();
        break;
    case StorageProvider.S3:
        builder.Services.AddS3Publishing();
        break;
    default:
        builder.Services.AddSingleton<MySync.Application.Abstractions.Publishing.IPublishTarget>(
            new UnconfiguredPublishTarget(environment.CheckPublishing().Error));
        break;
}

// ConsoleAppFramework writes its own messages (unknown option, missing argument) to stdout by
// default; they are errors, and stdout belongs to output and --json.
// Every command catches its own exceptions (CommandRunner), so anything ConsoleAppFramework
// reports itself is a usage error: exit 2, not its default 1 (CLAUDE.md §10).
bool usageError = false;
ConsoleApp.LogError = message =>
{
    usageError = true;
    Console.Error.WriteLine(message);
};

// Repeated options arrive as one JSON array (KnownCommands.ArrangeForParsing); read it without reflection.
ConsoleApp.JsonSerializerOptions = new System.Text.Json.JsonSerializerOptions { TypeInfoResolver = CliArgumentsJsonContext.Default };

// After the first Ctrl+C ConsoleAppFramework gives a command 5 s, then exits 130. mysync web waits
// for a cancelled job to stop safely instead, however long that takes; its second Ctrl+C ends it
// at once (WebCommands).
// mysync mcp likewise: its jobs are cancelled and waited for when the client goes or sends SIGTERM.
if (KnownCommands.FindCommand(args) is "web" or "mcp")
{
    ConsoleApp.Timeout = Timeout.InfiniteTimeSpan;
}

await using var serviceProviderFactory = new HostServiceProviderFactory(builder);

ConsoleApp.ConsoleAppBuilder app = ConsoleApp.Create()
    .ConfigureContainer(serviceProviderFactory)
    .ConfigureServices((context, _, services) => services.AddSingleton((GlobalOptions)context.GlobalOptions!));

app.ConfigureGlobalOptions((ref ConsoleApp.GlobalOptionsBuilder options) =>
{
    bool verbose = options.AddGlobalOption<bool>("--verbose", "Detailed logging on stderr.");
    bool quiet = options.AddGlobalOption<bool>("--quiet", "Only errors on stderr.");
    bool json = options.AddGlobalOption<bool>("--json", "One machine-readable JSON document on stdout.");
    int? parallel = options.AddGlobalOption<int?>("--parallel", "Maximum concurrent transfers (1-64).");

    logLevel.MinimumLevel = (verbose, quiet) switch
    {
        (true, _) => LogEventLevel.Debug,
        (_, true) => LogEventLevel.Error,
        _ => LogEventLevel.Warning,
    };

    return new GlobalOptions(verbose, quiet, json, parallel);
});

app.Add<InitCommands>();
app.Add<SyncCommands>();
app.Add<ConflictCommands>();
app.Add<ShareCommands>();
app.Add<MaintenanceCommands>();
app.Add<DiagnosticsCommands>();
app.Add<PublishCommands>();
app.Add<PushCommands>();
app.Add<PullCommands>();
app.Add<TuiCommands>();
app.Add<WebCommands>();
app.Add<CloneCommands>();
app.Add<NotesCommands>();
app.Add<KvCommands>();
app.Add<McpCommands>();

await app.RunAsync(KnownCommands.ArrangeForParsing(args));

return usageError && Environment.ExitCode == ExitCodes.Unexpected
    ? ExitCodes.UsageOrConfiguration
    : Environment.ExitCode;
