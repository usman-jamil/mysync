using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using MySync.Application.Abstractions.FileSystem;
using MySync.Application.Abstractions.Storage;
using MySync.Application.Shares.CloneInto;
using MySync.Application.Shares.Init;
using MySync.Application.Shares.Preview;
using MySync.Application.Sync.Pull;
using MySync.Application.Sync.Push;
using MySync.Application.Sync.Run;
using MySync.Domain.Manifests;
using MySync.Domain.Paths;
using MySync.Domain.Shares;
using MySync.Domain.Sync;
using MySync.JsonContract;
using MySync.Mcp.Jobs;
using SharedKernel;

namespace MySync.Mcp.Tools;

/// <summary>
/// The tools that move files (CLAUDE.md §10h): each runs as a job (<see cref="Transfers"/>), takes
/// <c>dry_run</c>, and never answers one of the CLI's go-ahead checks on its own: the large first upload,
/// the mass-delete check and files in a pull's way come back as a <see cref="ConfirmationJson"/>.
/// </summary>
internal static class TransferTools
{
    private const string Waits =
        "Runs as a job: if it takes longer than about 20 seconds, the answer is the job's ID and progress; follow it with job_status (wait_seconds). " +
        "Cancelling this call stops only the waiting, not the transfer: cancel_job does that.";

    private const string DryRunFirst = "Use dry_run first when you don't know how much will be transferred.";

    private const string GoAhead = "needs the person's go-ahead: ask them before setting it";

    public static ToolDefinition ShareFolder { get; } = new(
        "share_folder",
        "Upload a folder as a share",
        "The way to upload a folder from this machine so other machines can get it. If the folder isn't a share yet, it becomes a new share " +
        "(named after the folder, or name, or a new random name with random_name) and its files are uploaded; if it already is a share, it is synced. " +
        "Returns the share's name and ID, the revision, the counts, and serverCommands: the commands a person runs on another machine to get the files " +
        "(you can't reach other machines; give the person those lines). Use push only when the person asked for a push. " +
        DryRunFirst + " " + Waits,
        Schema.Object(
            ["folder"],
            Schema.String("folder", "The folder to upload, an absolute path inside the connector's allowed folders."),
            Schema.String("name", "A name for the new share: 3-40 of a-z, 0-9 and '-'. Leave out to use the folder's name. Ignored when the folder already is a share."),
            Schema.Boolean("random_name", "Let mysync make up a new, unused name (the folder's name plus 6 random characters). Not with name."),
            Schema.Boolean("compress", "A new share stores files compressed where that helps (the default). false stores them as they are.", fallback: true),
            Schema.Boolean("confirm_large", $"Go ahead with a first upload of more than 1,000 files or 1 GB; {GoAhead}."),
            Schema.Boolean("allow_mass_delete", $"Go ahead with a sync that deletes more than half the files on either side; {GoAhead}."),
            Schema.Boolean("dry_run", "Report what would be uploaded, changing nothing.")),
        ToolEffect.Changes,
        Idempotent: false,
        async (call, cancellationToken) =>
        {
            Result<CanonicalPath> folder = ExistingFolder(call, "folder");
            Result<string?> typedName = call.Arguments.OptionalString("name");
            Result<bool> randomName = call.Arguments.OptionalBool("random_name");
            Result<bool> compress = call.Arguments.OptionalBool("compress", fallback: true);
            Result<bool> confirmLarge = call.Arguments.OptionalBool("confirm_large");
            Result<bool> allowMassDelete = call.Arguments.OptionalBool("allow_mass_delete");
            Result<bool> dryRun = call.Arguments.OptionalBool("dry_run");
            if (Checks.First(folder, typedName, randomName, compress, confirmLarge, allowMassDelete, dryRun) is { IsFailure: true } invalid)
            {
                return Result.Failure<JsonElement>(invalid.Error);
            }

            ShareName? name = null;
            if (typedName.Value is { Length: > 0 } typed)
            {
                if (randomName.Value)
                {
                    return Result.Failure<JsonElement>(Domain.Mcp.McpErrors.InvalidArgument(call.Tool, "give name or random_name, not both."));
                }

                Result<ShareName> parsed = ShareName.Create(typed);
                if (parsed.IsFailure)
                {
                    return Result.Failure<JsonElement>(parsed.Error);
                }

                name = parsed.Value;
            }

            ShareFolderRequest request = new(
                folder.Value.FullPath,
                name,
                randomName.Value,
                compress.Value ? null : CompressionSetting.None,
                confirmLarge.Value,
                allowMassDelete.Value,
                dryRun.Value);
            return await Transfers.RunAsync(
                call,
                request.Folder,
                (progress, token) => Transfers.InFolderAsync(call, request.Folder, services => ShareFolderAsync(call, services, request, progress, token)),
                cancellationToken);
        });

    public static ToolDefinition SyncFolder { get; } = new(
        "sync_folder",
        "Sync a shared folder",
        "Two-way sync of a local folder that is already a share (made by share_folder or clone_share): uploads what changed here, downloads what changed " +
        "in the share. When both sides changed a file, that is a conflict: it is reported with the commands that decide it, and never decided here " +
        "(the person decides it with mysync resolve, mysync tui or mysync web). " + DryRunFirst + " " + Waits,
        Schema.Object(
            ["folder"],
            Schema.String("folder", "The share's folder, an absolute path inside the connector's allowed folders."),
            Schema.Boolean("no_delete", "Delete nothing on either side; deletions wait for a later sync."),
            Schema.Boolean("allow_mass_delete", $"Go ahead with a sync that deletes more than half the files on either side; {GoAhead}."),
            Schema.Boolean("confirm_large", $"Go ahead with a first upload of more than 1,000 files or 1 GB; {GoAhead}."),
            Schema.Boolean("dry_run", "Report what the sync would do, changing nothing.")),
        ToolEffect.Changes,
        Idempotent: false,
        async (call, cancellationToken) =>
        {
            Result<CanonicalPath> folder = ExistingFolder(call, "folder");
            Result<bool> noDelete = call.Arguments.OptionalBool("no_delete");
            Result<bool> allowMassDelete = call.Arguments.OptionalBool("allow_mass_delete");
            Result<bool> confirmLarge = call.Arguments.OptionalBool("confirm_large");
            Result<bool> dryRun = call.Arguments.OptionalBool("dry_run");
            if (Checks.First(folder, noDelete, allowMassDelete, confirmLarge, dryRun) is { IsFailure: true } invalid)
            {
                return Result.Failure<JsonElement>(invalid.Error);
            }

            string path = folder.Value.FullPath;
            return await Transfers.RunAsync(
                call,
                path,
                (progress, token) => Transfers.InFolderAsync(call, path, async services =>
                {
                    progress.SetPhase("preparing");
                    Result<FolderPreview> preview = await ToolCall.QueryAsync<PreviewFolderQuery, FolderPreview>(services, new PreviewFolderQuery(), token);
                    if (preview.IsFailure)
                    {
                        return Result.Failure<JsonElement>(preview.Error);
                    }

                    if (preview.Value.ShareId is not null && !dryRun.Value && !confirmLarge.Value && IsLarge(call.Options, preview.Value))
                    {
                        return LargeUpload(call, path, preview.Value);
                    }

                    Result<SyncReport> synced = await ToolCall.CommandAsync<RunSyncCommand, SyncReport>(
                        services,
                        new RunSyncCommand(dryRun.Value, noDelete.Value, allowMassDelete.Value, Progress: progress),
                        token);
                    if (synced.IsFailure)
                    {
                        return synced.Error.Code == "Sync.MassDeleteBlocked" ? MassDelete(call, synced.Error) : Result.Failure<JsonElement>(synced.Error);
                    }

                    int exitCode = call.Options.SyncExitCodeOf(synced.Value);
                    return McpJson.Element(
                        new FolderSyncJson(call.Tool, path, SyncDocument(synced.Value, dryRun.Value ? "status" : "sync", exitCode), ConflictCommands(synced.Value), exitCode),
                        McpDocumentsContext.Relaxed.FolderSyncJson);
                }),
                cancellationToken);
        });

    public static ToolDefinition CloneShare { get; } = new(
        "clone_share",
        "Clone a share into a folder",
        "Downloads a whole share into a local folder that then syncs with it (mysync clone): sync_folder keeps it up to date afterwards. " +
        "The folder must be inside the connector's allowed folders; it is created if missing, and must be empty unless force is set " +
        "(force merges: files on both sides that differ become conflicts, nothing is overwritten). For a one-off copy that doesn't sync, use pull. " + Waits,
        Schema.Object(
            ["share", "folder"],
            Schema.Share,
            Schema.String("folder", "The folder to clone into, an absolute path inside the connector's allowed folders."),
            Schema.Boolean("force", "Clone into a folder that already has files, merging them.")),
        ToolEffect.Changes,
        Idempotent: false,
        async (call, cancellationToken) =>
        {
            Result<ShareReference> share = call.Share("share");
            Result<CanonicalPath> folder = call.LocalPath("folder");
            Result<bool> force = call.Arguments.OptionalBool("force");
            if (Checks.First(share, folder, force) is { IsFailure: true } invalid)
            {
                return Result.Failure<JsonElement>(invalid.Error);
            }

            string path = folder.Value.FullPath;
            return await Transfers.RunAsync(
                call,
                path,
                (progress, token) => Transfers.InRootAsync(call, async services =>
                    (await ToolCall.CommandAsync<CloneIntoFolderCommand, CloneIntoFolderResponse>(
                        services,
                        new CloneIntoFolderCommand(share.Value, path, Progress: progress, Force: force.Value),
                        token))
                    .ToJson(cloned => McpJson.Element(JsonDocuments.Clone(cloned, call.Options.SyncExitCodeOf(cloned.Report)), McpJson.Contract.SyncJson))),
                cancellationToken);
        });

    public static ToolDefinition Pull { get; } = new(
        "pull",
        "Download from a share",
        "Downloads a share, or folders and files of it, into a local folder inside the connector's allowed folders (mysync pull). Read-only: the share is " +
        "never changed, and the folder doesn't become a share. With latest, takes each host's newest push folder (list_pushes shows them). " +
        "A local file with other content in the way stops the pull; overwrite replaces such files. search_local_text and read_local_text can then read " +
        "what came down. " + DryRunFirst + " " + Waits,
        Schema.Object(
            ["share", "to"],
            Schema.Share,
            Schema.Strings("paths", "Folders and files of the share to download, with '/' (list_share_files shows them). Leave out for the whole share."),
            Schema.String("to", "The local folder to download into, an absolute path inside the connector's allowed folders. Created if missing."),
            Schema.Boolean("latest", "Download each host's newest push folder instead of paths."),
            Schema.Strings("hosts", "With latest: only these hosts."),
            Schema.Boolean("overwrite", $"Replace local files that have other content; {GoAhead}."),
            Schema.Boolean("dry_run", "Report what would be downloaded, writing nothing.")),
        ToolEffect.Changes,
        Idempotent: true,
        async (call, cancellationToken) =>
        {
            Result<ShareReference> share = call.Share("share");
            Result<IReadOnlyList<string>> paths = call.Arguments.OptionalStrings("paths");
            Result<CanonicalPath> to = call.LocalPath("to");
            Result<bool> latest = call.Arguments.OptionalBool("latest");
            Result<IReadOnlyList<string>> hosts = call.Arguments.OptionalStrings("hosts");
            Result<bool> overwrite = call.Arguments.OptionalBool("overwrite");
            Result<bool> dryRun = call.Arguments.OptionalBool("dry_run");
            if (Checks.First(share, paths, to, latest, hosts, overwrite, dryRun) is { IsFailure: true } invalid)
            {
                return Result.Failure<JsonElement>(invalid.Error);
            }

            string destination = to.Value.FullPath;
            PullCommand command = new(
                share.Value,
                paths.Value,
                destination,
                latest.Value,
                hosts.Value.Count > 0 ? hosts.Value : null,
                overwrite.Value,
                dryRun.Value);
            return await Transfers.RunAsync(
                call,
                destination,
                (progress, token) => Transfers.InRootAsync(call, async services =>
                {
                    Result<PullReport> pulled = await ToolCall.CommandAsync<PullCommand, PullReport>(services, command with { Progress = progress }, token);
                    if (pulled.IsFailure)
                    {
                        return pulled.Error.Code == "Pull.DestinationOccupied" && !command.Overwrite
                            ? Confirmation(call, "overwrite", pulled.Error.Description + " Nothing was downloaded. Ask the person; if they agree, call pull again with overwrite: true " +
                                "(a folder where a file goes, or the reverse, still stops it).", "overwrite", files: null, bytes: null)
                            : Result.Failure<JsonElement>(pulled.Error);
                    }

                    return McpJson.Element(JsonDocuments.Pull(pulled.Value, pulled.Value.Skipped.Length > 0 ? 9 : 0), McpJson.Contract.PullJson);
                }),
                cancellationToken);
        });

    public static ToolDefinition Push { get; } = new(
        "push",
        "Push files into a share",
        "Use only when the person asked for a push; to upload a folder, use share_folder. Adds local files and folders, one way, to a new folder " +
        "<host>/<UTC time>/ of a share (mysync push): nothing is downloaded, replaced or deleted. create makes the share if no share has that name and pushes " +
        "into an existing one otherwise; new_share always makes a new share and fails if the name is taken (without share: a new random name). " +
        "The result has pullCommand (and deleteCommand for a share this push made): give those to the person for the machine that fetches the files. " +
        DryRunFirst + " " + Waits,
        Schema.Object(
            ["paths"],
            Schema.String("share", "The share's name (or its share ID). May be left out only with new_share, for a new random name."),
            Schema.Strings("paths", "Local files and folders to push, absolute paths inside the connector's allowed folders. A folder lands as <its name>/..."),
            Schema.Boolean("create", "Create the share (by name) if it doesn't exist; push into it if it does."),
            Schema.Boolean("new_share", "Create a new share and push into it; fails if the name is taken. Without share, mysync makes up a new name."),
            Schema.String("host", "The host folder's name instead of this machine's name."),
            Schema.String("updated_since", "Only files modified since: a duration back (30m, 2h, 1d, 1w), a time (2026-11-23T04:00:00Z), or last (since this host's last push)."),
            Schema.Strings("include", "gitignore patterns: only files matching one are pushed."),
            Schema.Strings("exclude", "gitignore patterns: files matching one are not pushed."),
            Schema.String("max_size", "Leave out files larger than this (e.g. 50M, 1.5G)."),
            Schema.Boolean("dry_run", "Report what would be pushed, uploading nothing.")),
        ToolEffect.Changes,
        Idempotent: false,
        async (call, cancellationToken) =>
        {
            Result<string?> typedShare = call.Arguments.OptionalString("share");
            Result<IReadOnlyList<CanonicalPath>> paths = call.LocalPaths("paths");
            Result<bool> create = call.Arguments.OptionalBool("create");
            Result<bool> newShare = call.Arguments.OptionalBool("new_share");
            Result<string?> host = call.Arguments.OptionalString("host");
            Result<string?> updatedSince = call.Arguments.OptionalString("updated_since");
            Result<IReadOnlyList<string>> include = call.Arguments.OptionalStrings("include");
            Result<IReadOnlyList<string>> exclude = call.Arguments.OptionalStrings("exclude");
            Result<string?> maxSize = call.Arguments.OptionalString("max_size");
            Result<bool> dryRun = call.Arguments.OptionalBool("dry_run");
            if (Checks.First(typedShare, paths, create, newShare, host, updatedSince, include, exclude, maxSize, dryRun) is { IsFailure: true } invalid)
            {
                return Result.Failure<JsonElement>(invalid.Error);
            }

            if (paths.Value.Count == 0)
            {
                return Result.Failure<JsonElement>(Domain.Mcp.McpErrors.InvalidArgument(call.Tool, "'paths' is required: the files and folders to push."));
            }

            ShareReference? share = null;
            if (typedShare.Value is { Length: > 0 } typed)
            {
                Result<ShareReference> parsed = ShareReference.Parse(typed);
                if (parsed.IsFailure)
                {
                    return Result.Failure<JsonElement>(parsed.Error);
                }

                share = parsed.Value;
            }
            else if (!newShare.Value)
            {
                return Result.Failure<JsonElement>(Domain.Mcp.McpErrors.InvalidArgument(call.Tool, "'share' is required, unless new_share is true (then mysync makes up a new name)."));
            }

            PushCommand command = new(
                share ?? ShareReference.For(NewShareNames.Generate(FolderName(paths.Value[0]))),
                [.. paths.Value.Select(path => path.FullPath)],
                host.Value,
                Create: create.Value && !newShare.Value,
                DryRun: dryRun.Value,
                UpdatedSince: updatedSince.Value,
                Include: include.Value.Count > 0 ? include.Value : null,
                Exclude: exclude.Value.Count > 0 ? exclude.Value : null,
                MaxSize: maxSize.Value)
            { MustCreate = newShare.Value };
            bool generated = share is null;
            string firstName = FolderName(paths.Value[0]);

            return await Transfers.RunAsync(
                call,
                folder: null,
                (progress, token) => Transfers.InRootAsync(call, async services =>
                {
                    var pushed = Result.Failure<PushReport>(Error.NullValue);
                    for (int attempt = 1; attempt <= NewShareNames.MaxAttempts; attempt++)
                    {
                        PushCommand thisTry = generated && attempt > 1
                            ? command with { Share = ShareReference.For(NewShareNames.Generate(firstName)) }
                            : command;
                        pushed = await ToolCall.CommandAsync<PushCommand, PushReport>(services, thisTry with { Progress = progress }, token);
                        if (!generated || pushed.IsSuccess || pushed.Error.Code != "Shares.NameTaken")
                        {
                            break;
                        }
                    }

                    return pushed.ToJson(report => McpJson.Element(JsonDocuments.Push(report, report.Skipped.Length > 0 ? 9 : 0), McpJson.Contract.PushJson));
                }),
                cancellationToken);
        });

    /// <summary>What <c>share_folder</c> was asked to do.</summary>
    private sealed record ShareFolderRequest(
        string Folder,
        ShareName? Name,
        bool RandomName,
        CompressionSetting? Compression,
        bool ConfirmLarge,
        bool AllowMassDelete,
        bool DryRun);

    private static async Task<Result<JsonElement>> ShareFolderAsync(ToolCall call, IServiceProvider services, ShareFolderRequest request, JobProgress progress, CancellationToken cancellationToken)
    {
        progress.SetPhase("preparing");
        Result<FolderPreview> preview = await ToolCall.QueryAsync<PreviewFolderQuery, FolderPreview>(services, new PreviewFolderQuery(), cancellationToken);
        if (preview.IsFailure)
        {
            return Result.Failure<JsonElement>(preview.Error);
        }

        bool large = IsLarge(call.Options, preview.Value);
        List<string> warnings = [];
        JsonElement? init = null;
        ShareId shareId;
        ShareName? name;
        bool created = false;
        if (preview.Value.ShareId is { } existing)
        {
            shareId = existing;
            name = await FirstNameAsync(services, existing, cancellationToken);
            if (request.Name is not null || request.RandomName)
            {
                warnings.Add($"{request.Folder} already is the share {name?.Value ?? existing.ToString()}: it was synced, and no new name was given to it.");
            }

            if (large && !request.ConfirmLarge && !request.DryRun)
            {
                return LargeUpload(call, request.Folder, preview.Value);
            }
        }
        else
        {
            ShareName? suggested = request.Name ?? (request.RandomName ? null : ShareName.SuggestFrom(System.IO.Path.GetFileName(request.Folder)));
            if (request.DryRun)
            {
                return McpJson.Element(
                    new ShareFolderJson(
                        call.Tool, request.Folder, null, suggested?.Value, Created: false, DryRun: true, preview.Value.FileCount, preview.Value.TotalBytes,
                        null, null, [], [], warnings, ExitCode: 0),
                    McpDocumentsContext.Relaxed.ShareFolderJson);
            }

            if (large && !request.ConfirmLarge)
            {
                return LargeUpload(call, request.Folder, preview.Value);
            }

            progress.SetPhase("creating the share");
            Result<InitShareResponse> made = await InitAsync(services, request, cancellationToken);
            if (made.IsFailure)
            {
                return Result.Failure<JsonElement>(made.Error);
            }

            init = McpJson.Element(JsonDocuments.Init(made.Value, preview.Value, exitCode: 0), McpJson.Contract.InitJson);
            shareId = made.Value.ShareId;
            name = made.Value.Name;
            created = true;
        }

        Result<SyncReport> synced = await ToolCall.CommandAsync<RunSyncCommand, SyncReport>(
            services,
            new RunSyncCommand(request.DryRun, AllowMassDelete: request.AllowMassDelete, Progress: progress),
            cancellationToken);
        if (synced.IsFailure)
        {
            return synced.Error.Code == "Sync.MassDeleteBlocked" ? MassDelete(call, synced.Error) : Result.Failure<JsonElement>(synced.Error);
        }

        int exitCode = call.Options.SyncExitCodeOf(synced.Value);
        string reference = name?.Value ?? shareId.ToString();
        return McpJson.Element(
            new ShareFolderJson(
                call.Tool,
                request.Folder,
                shareId.ToString(),
                name?.Value,
                created,
                request.DryRun,
                null,
                null,
                init,
                SyncDocument(synced.Value, request.DryRun ? "status" : "sync", exitCode),
                ConflictCommands(synced.Value),
                [$"mysync pull {reference}", $"mysync clone {reference}"],
                warnings,
                exitCode),
            McpDocumentsContext.Relaxed.ShareFolderJson);
    }

    /// <summary><c>init</c> with the name asked for, or a new random one, tried again (a few times) while taken.</summary>
    private static async Task<Result<InitShareResponse>> InitAsync(IServiceProvider services, ShareFolderRequest request, CancellationToken cancellationToken)
    {
        if (!request.RandomName)
        {
            return await ToolCall.CommandAsync<InitShareCommand, InitShareResponse>(services, new InitShareCommand(request.Name, request.Compression), cancellationToken);
        }

        string folderName = System.IO.Path.GetFileName(request.Folder);
        var made = Result.Failure<InitShareResponse>(Error.NullValue);
        for (int attempt = 0; attempt < NewShareNames.MaxAttempts; attempt++)
        {
            made = await ToolCall.CommandAsync<InitShareCommand, InitShareResponse>(
                services, new InitShareCommand(NewShareNames.Generate(folderName), request.Compression), cancellationToken);
            if (made.IsSuccess || made.Error.Code != "Shares.NameTaken")
            {
                break;
            }
        }

        return made;
    }

    private static async Task<ShareName?> FirstNameAsync(IServiceProvider services, ShareId shareId, CancellationToken cancellationToken)
    {
        Result<IReadOnlyList<AliasRecord>> names = await services.GetRequiredService<IAliasStore>().FindByShareAsync(shareId, cancellationToken);
        return names.IsSuccess ? names.Value.Select(alias => alias.Name).OrderBy(alias => alias.Value, StringComparer.Ordinal).FirstOrDefault() : null;
    }

    private static Result<CanonicalPath> ExistingFolder(ToolCall call, string argument)
    {
        Result<CanonicalPath> folder = call.LocalPath(argument);
        if (folder.IsFailure || folder.Value.Kind == LocalEntryKind.Directory)
        {
            return folder;
        }

        return Result.Failure<CanonicalPath>(folder.Value.Kind == LocalEntryKind.None
            ? LocalBrowseErrors.NotFound(folder.Value.FullPath)
            : LocalBrowseErrors.NotAFolder(folder.Value.FullPath));
    }

    /// <summary>The name a pushed path's share is named after: a folder's own name, a file's folder's.</summary>
    private static string FolderName(CanonicalPath path) =>
        System.IO.Path.GetFileName(path.Kind == LocalEntryKind.File ? System.IO.Path.GetDirectoryName(path.FullPath) ?? "" : path.FullPath);

    private static bool IsLarge(McpConnectorOptions options, FolderPreview preview) =>
        preview.FirstUpload && (preview.FileCount > options.LargeFileCount || preview.TotalBytes > options.LargeTotalBytes);

    private static JsonElement SyncDocument(SyncReport report, string command, int exitCode) =>
        McpJson.Element(JsonDocuments.Sync(report, command, exitCode), McpJson.Contract.SyncJson);

    private static Result<JsonElement> LargeUpload(ToolCall call, string folder, FolderPreview preview) => Confirmation(
        call,
        "large-first-upload",
        $"{folder} has {preview.FileCount} files ({preview.TotalBytes} bytes) to upload, more than the {call.Options.LargeFileCount} files or " +
        $"{call.Options.LargeTotalBytes / 1024 / 1024 / 1024} GB a first upload may have without the person's go-ahead. Nothing was uploaded. " +
        $"Ask the person; if they agree, call {call.Tool} again with confirm_large: true.",
        "confirm_large",
        preview.FileCount,
        preview.TotalBytes);

    private static Result<JsonElement> MassDelete(ToolCall call, Error blocked) => Confirmation(
        call,
        "mass-delete",
        $"{blocked.Description} Nothing was changed. Check the folder is the right one and nothing is missing from it, then ask the person; " +
        $"if they agree, call {call.Tool} again with allow_mass_delete: true.",
        "allow_mass_delete",
        files: null,
        bytes: null);

    private static Result<JsonElement> Confirmation(ToolCall call, string check, string description, string retryWith, int? files, long? bytes) =>
        McpJson.Element(
            new ConfirmationJson(call.Tool, ConfirmationRequired: true, check, description, retryWith, files, bytes, Changed: false, ExitCode: 2),
            McpDocumentsContext.Relaxed.ConfirmationJson);

    /// <summary>For each open conflict, the commands that look at and decide it, run in the share's folder.</summary>
    private static List<ConflictCommandsJson> ConflictCommands(SyncReport report) =>
    [
        .. report.Conflicts.Select(conflict =>
        {
            string path = Quote(conflict.Path.Value);
            return new ConflictCommandsJson(
                conflict.Path.Value,
                conflict.Kind.ToCode(),
                $"mysync diff {path}",
                $"mysync resolve {path} --keep local",
                $"mysync resolve {path} --keep remote");
        }),
    ];

    /// <summary>A path for a POSIX shell or PowerShell: bare when only <c>[A-Za-z0-9._/-]</c>, else in single quotes.</summary>
    private static string Quote(string path) =>
        path.Length > 0 && path[0] != '-' && path.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '/' or '-')
            ? path
            : "'" + path.Replace("'", "'\\''", StringComparison.Ordinal) + "'";
}
