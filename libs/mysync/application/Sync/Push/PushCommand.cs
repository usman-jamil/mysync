using System.Collections.Immutable;
using System.Text;
using FluentValidation;
using Microsoft.Extensions.Logging;
using MySync.Application.Abstractions.Environment;
using MySync.Application.Abstractions.FileSystem;
using MySync.Application.Abstractions.Hashing;
using MySync.Application.Abstractions.Ignore;
using MySync.Application.Abstractions.Messaging;
using MySync.Application.Abstractions.Progress;
using MySync.Application.Abstractions.Storage;
using MySync.Application.Shares;
using MySync.Application.Sync.Pipeline;
using MySync.Application.Sync.Run;
using MySync.Domain.Manifests;
using MySync.Domain.Paths;
using MySync.Domain.Shares;
using MySync.Domain.State;
using MySync.Domain.Storage;
using MySync.Domain.Sync.Push;
using SharedKernel;

namespace MySync.Application.Sync.Push;

/// <summary>
/// <c>mysync push &lt;share&gt; [&lt;path&gt;...]</c> (CLAUDE.md §10b): a one-way, add-only upload into
/// a new folder <c>&lt;host&gt;/&lt;UTC start&gt;/</c> of an existing share. Never downloads, never
/// deletes, never conflicts, and never reads or writes this machine's sync state.
/// </summary>
/// <param name="Share">The share, by name or ID.</param>
/// <param name="Paths">Files and folders to push; none means the current folder's contents (with <see cref="StdinName"/>: nothing but standard input).</param>
/// <param name="Host">The host folder's name (<c>--host</c>); the machine name by default.</param>
/// <param name="Create">Create the share (by name) if it doesn't exist.</param>
/// <param name="WriteInfo">Add <c>_mysync-push.json</c> to the target folder (off with <c>--no-info</c>).</param>
/// <param name="Force">Allow the home folder or a drive root as a source. Never overrides <c>Push.SourceIsTheShare</c>.</param>
/// <param name="UpdatedSince"><c>--updated-since</c>: a duration, a time or <c>last</c> (<see cref="PushSince"/>).</param>
/// <param name="Include"><c>--include</c> patterns: if any, only files matching one are pushed.</param>
/// <param name="Exclude"><c>--exclude</c> patterns: files matching one are not pushed (exclude wins).</param>
/// <param name="MaxSize"><c>--max-size</c>: files larger than this are not pushed (<see cref="ByteSize"/>).</param>
/// <param name="Compression">
/// With <see cref="Create"/>: the setting a share this push creates starts with; <c>null</c> for
/// <see cref="CompressionSettings.DefaultForNewShares"/> (on), <see cref="CompressionSetting.None"/> for
/// <c>--no-compress</c>. A share that exists always keeps its own setting; asking for the other one gets a warning.
/// </param>
public sealed record PushCommand(
    ShareReference Share,
    IReadOnlyList<string> Paths,
    string? Host = null,
    bool Create = false,
    bool WriteInfo = true,
    bool DryRun = false,
    bool Force = false,
    int? Parallelism = null,
    ISyncProgressReporter? Progress = null,
    string? UpdatedSince = null,
    IReadOnlyList<string>? Include = null,
    IReadOnlyList<string>? Exclude = null,
    string? MaxSize = null,
    CompressionSetting? Compression = null) : ICommand<PushReport>
{
    /// <summary>
    /// <c>--stdin &lt;name&gt;</c>: push <see cref="StandardInput"/>, read to its end, as this file in the
    /// push folder. With no <see cref="Paths"/> only that file is pushed (not the current folder). The
    /// filters don't apply to it; its bytes are stored exactly as they arrive.
    /// </summary>
    public string? StdinName { get; init; }

    /// <summary>What <see cref="StdinName"/> reads: the process's standard input, or a stream in tests. Required with it.</summary>
    public Stream? StandardInput { get; init; }

    /// <summary>
    /// Create the share by its name and fail if it exists: <see cref="ShareErrors.NameTaken"/> when the name
    /// already points at a share (finished or not) or another machine claims it first, before anything is
    /// uploaded. Implies <see cref="Create"/>, but never joins someone else's share. Used by <c>mysync mcp</c>'s
    /// <c>push</c> with <c>new_share</c> (CLAUDE.md §10h); the CLI never sets it.
    /// </summary>
    public bool MustCreate { get; init; }

    /// <summary><see cref="Create"/> or <see cref="MustCreate"/>.</summary>
    internal bool CreatesShare => Create || MustCreate;

    /// <summary>Any filter option was given.</summary>
    public bool HasFilters => UpdatedSince is not null || Include is { Count: > 0 } || Exclude is { Count: > 0 } || MaxSize is not null;
}

/// <summary>What a push did (or, with <c>--dry-run</c>, would do). Skipped paths make it exit 9; it never has conflicts.</summary>
/// <param name="ShareId"><c>null</c> only for a dry run of <c>--create</c> for a share that doesn't exist yet.</param>
/// <param name="Target">The target folder, e.g. <c>web01/20261121-051207Z</c> (with its suffix, if it got one).</param>
/// <param name="Revision">The revision committed; HEAD's for a dry run or when there was nothing to push.</param>
/// <param name="Created">The share was created by this push (<c>--create</c>), or would be.</param>
/// <param name="Files">Pushed files (the push record not counted) and their size.</param>
/// <param name="Uploaded">Files this run sent; <see cref="TransferTotals.StoredBytes"/> is what went over the wire.</param>
/// <param name="AlreadyStored">Files the share already stored (content-addressed): not sent again.</param>
/// <param name="IgnoredByShare">Pushed files the share's root <c>.mysyncignore</c> matches: machines that sync it won't download them.</param>
/// <param name="Filters">The filters given, with the resolved cutoff; <c>null</c> when none was.</param>
/// <param name="FilteredOut">Files the filters left out (not skipped: they don't make a push exit 9).</param>
/// <param name="Planned">For a dry run: the files that would be pushed, relative to the target folder.</param>
/// <param name="Compression">The share's compression setting, which this push's uploads followed (for a dry run of <c>--create</c>, the new share's).</param>
public sealed record PushReport(
    ShareId? ShareId,
    ShareName? ShareName,
    string Target,
    Revision? Revision,
    bool Committed,
    bool DryRun,
    bool Created,
    int Files,
    long Bytes,
    TransferTotals Uploaded,
    TransferTotals AlreadyStored,
    int CommitAttempts,
    ImmutableArray<SkippedPath> Skipped,
    ImmutableArray<string> Warnings,
    int IgnoredByShare,
    PushFilterSettings? Filters,
    PushFilteredOut FilteredOut,
    ImmutableArray<string> Planned,
    CompressionSetting Compression)
{
    /// <summary>The file pushed from standard input (<c>--stdin</c>): its name in the push folder and size; <c>null</c> without it.</summary>
    public PushStdinReport? Stdin { get; init; }

    /// <summary>No file to push (after skips): nothing was committed.</summary>
    public bool NothingToPush => Files == 0;

    /// <summary>
    /// The commands that fetch this push's files on another machine (and, for a share this push
    /// created, remove it afterwards); <c>null</c> when nothing was pushed (<see cref="PushHandOff"/>).
    /// </summary>
    public PushHandOff? HandOff => !NothingToPush && Share() is { } share ? PushHandOff.For(share, Target, Created) : null;

    // As people type it: the name when it has one (a dry run of --create has no ID yet).
    private ShareReference? Share()
    {
        if (ShareName is { } name)
        {
            return ShareReference.For(name);
        }

        return ShareId is { } id ? ShareReference.For(id) : null;
    }
}

/// <param name="Name">Where it is in the push folder.</param>
/// <param name="Bytes">How many bytes arrived on standard input.</param>
public sealed record PushStdinReport(string Name, long Bytes);

internal sealed class PushCommandValidator : AbstractValidator<PushCommand>
{
    public PushCommandValidator()
    {
        RuleFor(command => command.Share).NotNull();
        RuleFor(command => command.Paths).NotNull();
        RuleForEach(command => command.Paths).NotEmpty().WithMessage("A path to push can't be empty.");
        RuleFor(command => command.Host)
            .Must(host => host is null || !string.IsNullOrWhiteSpace(host))
            .WithErrorCode("Push.HostEmpty")
            .WithMessage("--host needs a name.");
        RuleFor(command => command.Parallelism).ValidParallelism();

        RuleFor(command => command.UpdatedSince).Custom((value, context) =>
        {
            if (value is not null && PushSince.Parse(value) is { IsFailure: true } parsed)
            {
                context.AddFailure(Failure(nameof(PushCommand.UpdatedSince), parsed.Error));
            }
        });

        RuleFor(command => command.MaxSize).Custom((value, context) =>
        {
            if (value is not null && ByteSize.Parse(value) is { IsFailure: true } parsed)
            {
                context.AddFailure(Failure(nameof(PushCommand.MaxSize), parsed.Error));
            }
        });

        RuleFor(command => command.StdinName).Custom((value, context) =>
        {
            if (value is not null && PushStdin.ParseName(value) is { IsFailure: true } parsed)
            {
                context.AddFailure(Failure(nameof(PushCommand.StdinName), parsed.Error));
            }
        });
        RuleFor(command => command.StandardInput)
            .NotNull()
            .When(command => command.StdinName is not null)
            .WithMessage("--stdin needs standard input.");

        RuleForEach(command => command.Include).Custom((pattern, context) => CheckPattern(PushPatterns.IncludeOption, pattern, context));
        RuleForEach(command => command.Exclude).Custom((pattern, context) => CheckPattern(PushPatterns.ExcludeOption, pattern, context));
    }

    private static void CheckPattern(string option, string pattern, ValidationContext<PushCommand> context)
    {
        if (PushPatterns.Check(option, pattern ?? string.Empty) is { IsFailure: true } checkedPattern)
        {
            context.AddFailure(Failure(option, checkedPattern.Error));
        }
    }

    private static FluentValidation.Results.ValidationFailure Failure(string property, Error error) =>
        new(property, error.Description) { ErrorCode = error.Code };
}

internal sealed class PushCommandHandler(
    ILocalSources sources,
    IInputSpool spool,
    IShareStore store,
    IAliasStore aliases,
    ShareResolver resolver,
    PushFiles files,
    ObjectTransfers transfers,
    ObjectCodec codec,
    RemoteCommitter committer,
    IContentHasher hasher,
    IIgnoreRulesLoader ignoreRules,
    IPushRecordSerializer recordSerializer,
    IMachineIdentity machine,
    IDateTimeProvider clock,
    TimeProvider timeProvider,
    SyncOptions options,
    ILogger<PushCommandHandler> logger)
    : ICommandHandler<PushCommand, PushReport>
{
    /// <summary>How often a push with <c>--create</c> looks again for a share another machine is creating right now.</summary>
    private const int CreatorWaits = 5;

    private const int ShownIgnoredPaths = 5;

    private static readonly SharePath RecordPath = SharePath.Create(PushRecord.FileName).Value;
    private static readonly IReadOnlyList<(string Name, SharePath Path)> IgnoreFilePaths =
        [.. StateFileNames.IgnoreFiles.Select(name => (name, SharePath.Create(name).Value))];

    public async Task<Result<PushReport>> Handle(PushCommand command, CancellationToken cancellationToken)
    {
        ISyncProgressReporter progress = command.Progress ?? NullSyncProgressReporter.Instance;
        DateTimeOffset started = Now();
        int parallelism = command.Parallelism ?? options.MaxParallelism;

        if (command.CreatesShare && command.Share.Name is null)
        {
            return Result.Failure<PushReport>(PushErrors.CreateNeedsName());
        }

        Result<PushTarget> target = PushTarget.Create(command.Host ?? machine.HostName, started);
        if (target.IsFailure)
        {
            return Result.Failure<PushReport>(target.Error);
        }

        SharePath? stdin = command.StdinName is { } stdinName ? PushStdin.ParseName(stdinName).Value : null;
        Result<PickedSources> picked = PickSources(command);
        if (picked.IsFailure)
        {
            return Result.Failure<PushReport>(picked.Error);
        }

        // A duration or a time is resolved before storage is touched (a time in the future is refused); last needs HEAD.
        PushSince? since = command.UpdatedSince is { } spec ? PushSince.Parse(spec).Value : null;
        DateTimeOffset? cutoff = null;
        if (since is { Kind: not PushSinceKind.Last })
        {
            Result<DateTimeOffset?> resolved = since.Resolve(started, timeProvider.LocalTimeZone, sharePaths: null, target.Value.Host);
            if (resolved.IsFailure)
            {
                return Result.Failure<PushReport>(resolved.Error);
            }

            cutoff = resolved.Value;
        }

        Result<PushShare?> found = command.MustCreate
            ? await CheckNameFreeAsync(command.Share.Name!, cancellationToken)
            : await FindShareAsync(command.Share, allowMissing: command.Create, waitForCreator: command.Create, cancellationToken);
        if (found.IsFailure)
        {
            return Result.Failure<PushReport>(found.Error);
        }

        PushShare? share = found.Value;
        if (share is not null)
        {
            Result notTheShare = await CheckNotSyncedWithAsync(picked.Value, share, cancellationToken);
            if (notTheShare.IsFailure)
            {
                return Result.Failure<PushReport>(notTheShare.Error);
            }
        }

        // From the HEAD just read, once: the cutoff doesn't move on a commit retry. No share yet (--create): no cutoff.
        if (since is { Kind: PushSinceKind.Last })
        {
            cutoff = since.Resolve(started, timeProvider.LocalTimeZone, share?.Head.Manifest.Entries.Keys, target.Value.Host).Value;
        }

        var selection = PushSelection.Create(command, cutoff, ignoreRules);

        progress.PhaseStarted(SyncPhase.Scanning);
        Result<SourceListing> listed = await sources.ListAsync(picked.Value.ToList, cancellationToken);
        if (listed.IsFailure)
        {
            return Result.Failure<PushReport>(listed.Error);
        }

        SourceListing listing = listed.Value;
        List<SkippedPath> skipped = [.. picked.Value.Skipped, .. listing.Skipped.Select(ToSkip)];

        // The filters, on the listing: nothing they leave out is opened, hashed or counted as skipped.
        Selected selected = selection.Apply(listing, picked.Value.NamedFiles);
        FilterSummary filters = new(selection.Settings, selected.FilteredOut);
        List<string> warnings = [.. selected.Warnings];
        WarnIfCompressIgnored(command, share, warnings);

        if (stdin is not null)
        {
            Result apart = PushStdin.CheckCollision(stdin, [.. selected.Files.Select(file => file.Path), .. selected.EmptyFolders]);
            if (apart.IsFailure)
            {
                return Result.Failure<PushReport>(apart.Error);
            }
        }
        else if (selected.Files.IsEmpty)
        {
            return NothingToPush(share, command, target.Value, skipped, warnings, created: share is null && command.DryRun, filters);
        }

        // Standard input is read to its end before anything is uploaded (a dry run too, so the command
        // on the left of the pipe isn't cut off): its hash, the object's key, is known only then.
        Result<ISpooledInput?> spooledInput = await SpoolAsync(command, stdin, cancellationToken);
        if (spooledInput.IsFailure)
        {
            return Result.Failure<PushReport>(spooledInput.Error);
        }

        await using ISpooledInput? spooled = spooledInput.Value;
        PushInput? input = stdin is not null && spooled is not null ? new PushInput(stdin, spooled, Now()) : null;
        PushStdinReport? stdinReport = input is null ? null : new PushStdinReport(input.Path.Value, input.Spool.Size);
        if (input is { Spool.Size: 0 })
        {
            warnings.Add(PushStdin.EmptyWarning(input.Path));
        }

        bool created = false;
        if (share is null && !command.DryRun)
        {
            CompressionSetting setting = command.Compression ?? CompressionSettings.DefaultForNewShares;
            Result<PushShare> made = await CreateOrJoinAsync(command.Share.Name!, setting, picked.Value, command.MustCreate, cancellationToken);
            if (made.IsFailure)
            {
                return Result.Failure<PushReport>(made.Error);
            }

            share = made.Value;
            created = share.CreatedHere;
            if (!created)
            {
                // Another machine created it first: this is an ordinary push into its share.
                WarnIfCompressIgnored(command, share, warnings);
            }
        }

        // Fail before anything is uploaded if this host's folder can't go into the share.
        Result<SharePath> folder = share is null
            ? target.Value.Candidate(1)
            : PushPlanner.ChooseFolder(share.Head.Manifest.Entries, target.Value);
        if (folder.IsFailure)
        {
            return Result.Failure<PushReport>(folder.Error);
        }

        CompressionSetting compression = CompressionOf(share, command);
        PushFilesOutcome read = await files.RunAsync(share?.ShareId, selected.Files, input, compression, upload: !command.DryRun, progress, parallelism, cancellationToken);
        skipped.AddRange(read.Skipped);

        if (read.Files.Count == 0)
        {
            return NothingToPush(share, command, target.Value, skipped, warnings, created: created || share is null && command.DryRun, filters, stdinReport);
        }

        List<PushedEntry> pushed = [
            .. read.Files.Select(file => new PushedEntry(file.Path, file.Entry)),
            .. selected.EmptyFolders.Select(path => new PushedEntry(path, DirectoryEntry.Instance))];
        warnings.AddRange(NameWarnings(pushed));

        bool withRecord = command.WriteInfo;
        if (withRecord && pushed.Any(entry => entry.Path == RecordPath))
        {
            withRecord = false;
            warnings.Add($"A pushed file is named {PushRecord.FileName} at the target folder's root, so the push record was left out.");
        }

        if (command.DryRun)
        {
            if (share is not null)
            {
                IgnoredByShare ignored = await CheckShareIgnoreAsync(share, share.Head.Manifest, folder.Value, pushed, cancellationToken);
                warnings.AddRange(ignored.Warnings);
                return Report(share, command, folder.Value, share.Head.Manifest.Revision, committed: false, created: false, read, 0, skipped, warnings, ignored.Count, filters, stdinReport);
            }

            return Report(null, command, folder.Value, null, committed: false, created: true, read, 0, skipped, warnings, 0, filters, stdinReport);
        }

        IReadOnlyList<string> sourcePaths = [
            .. picked.Value.Chosen.Select(source => source.Info.FullPath),
            .. stdinReport is null ? [] : new[] { PushStdin.SourceLabel }];
        return await CommitAsync(command, share!, target.Value, started, sourcePaths, pushed, withRecord, read, skipped, warnings, created, filters, stdinReport, progress, cancellationToken);
    }

    /// <returns>Standard input spooled (<c>--stdin</c>), or <c>null</c> without it.</returns>
    private async Task<Result<ISpooledInput?>> SpoolAsync(PushCommand command, SharePath? stdin, CancellationToken cancellationToken)
    {
        if (stdin is null)
        {
            return Result.Success<ISpooledInput?>(null);
        }

        Result<ISpooledInput> spooled = await spool.SpoolAsync(command.StandardInput!, cancellationToken);
        return spooled.IsSuccess ? Result.Success<ISpooledInput?>(spooled.Value) : Result.Failure<ISpooledInput?>(spooled.Error);
    }

    // The sources as given, each checked and mapped to where it lands, before anything is read.
    private Result<PickedSources> PickSources(PushCommand command)
    {
        List<(LocalSourceInfo Info, PushSourceRoot Root)> chosen = [];

        if (command.Paths.Count == 0 && command.StdinName is not null)
        {
            // Only standard input: a pipe run from the wrong folder must not upload that folder.
        }
        else if (command.Paths.Count == 0)
        {
            LocalSourceInfo current = sources.CurrentFolder();
            chosen.Add((current, PushSourceLayout.CurrentFolder(current.FullPath)));
        }
        else
        {
            List<LocalSourceInfo> infos = [];
            foreach (string path in command.Paths)
            {
                LocalSourceInfo info = sources.Inspect(path);
                if (info.Kind == LocalSourceKind.Missing)
                {
                    return Result.Failure<PickedSources>(PushErrors.SourceNotFound(path));
                }

                infos.Add(info);
            }

            Result<IReadOnlyList<PushSourceRoot>> mapped = PushSourceLayout.Map([.. infos.Select(info =>
                new PushSource(info.Argument, info.Kind == LocalSourceKind.Folder ? PushSourceKind.Folder : PushSourceKind.File, info.Name))]);
            if (mapped.IsFailure)
            {
                return Result.Failure<PickedSources>(mapped.Error);
            }

            chosen.AddRange(infos.Zip(mapped.Value));
        }

        if (!command.Force && chosen.FirstOrDefault(source => source.Info.Kind == LocalSourceKind.Folder && source.Info.IsUnsafeRoot) is { Info: { } unsafeRoot })
        {
            return Result.Failure<PickedSources>(ShareErrors.UnsafeRoot(unsafeRoot.FullPath));
        }

        List<SkippedPath> skipped = [];
        List<SourceToList> toList = [];
        foreach ((LocalSourceInfo info, PushSourceRoot root) in chosen)
        {
            if (info.Kind == LocalSourceKind.Symlink)
            {
                skipped.Add(new SkippedPath(root.Root?.Value ?? info.Argument, SkipCause.Symlink, "symlinks and junctions are not pushed"));
            }
            else
            {
                toList.Add(new SourceToList(info.FullPath, info.Kind == LocalSourceKind.Folder, root.Root));
            }
        }

        HashSet<SharePath> named = [.. chosen.Where(source => source.Info.Kind == LocalSourceKind.File).Select(source => source.Root.Root).OfType<SharePath>()];
        return new PickedSources(chosen, toList, skipped, named);
    }

    /// <summary>
    /// <see cref="PushCommand.MustCreate"/>: the name must point at nothing, not even an unfinished share.
    /// Succeeds with <c>null</c> (no share yet); a taken name is <see cref="ShareErrors.NameTaken"/>.
    /// </summary>
    private async Task<Result<PushShare?>> CheckNameFreeAsync(ShareName name, CancellationToken cancellationToken)
    {
        Result<ResolvedShare> resolved = await resolver.ResolveAsync(ShareReference.For(name), cancellationToken);
        if (resolved.IsSuccess)
        {
            return Result.Failure<PushShare?>(ShareErrors.NameTaken(name, resolved.Value.ShareId));
        }

        return resolved.Error.Code == "Shares.NameNotFound" ? Result.Success<PushShare?>(null) : Result.Failure<PushShare?>(resolved.Error);
    }

    /// <returns>The share and its HEAD, or <c>null</c> when it doesn't exist and <paramref name="allowMissing"/>.</returns>
    private async Task<Result<PushShare?>> FindShareAsync(ShareReference reference, bool allowMissing, bool waitForCreator, CancellationToken cancellationToken)
    {
        Result<ResolvedShare> resolved = await resolver.ResolveAsync(reference, cancellationToken);
        if (resolved.IsFailure)
        {
            return allowMissing && resolved.Error.Code == "Shares.NameNotFound"
                ? Result.Success<PushShare?>(null)
                : Result.Failure<PushShare?>(resolved.Error);
        }

        ShareId shareId = resolved.Value.ShareId;
        for (int wait = 0; wait <= CreatorWaits; wait++)
        {
            Result<ManifestSnapshot?> head = await store.GetManifestAsync(shareId, cancellationToken);
            if (head.IsFailure)
            {
                return Result.Failure<PushShare?>(head.Error);
            }

            if (head.Value is { } snapshot)
            {
                return snapshot.Manifest.Deletion is { } deletion
                    ? Result.Failure<PushShare?>(ShareErrors.Deleted(shareId, deletion))
                    : new PushShare(shareId, resolved.Value.Name, snapshot, CreatedHere: false);
            }

            if (resolved.Value.Name is not { } name)
            {
                return Result.Failure<PushShare?>(ShareErrors.NotFound(shareId));
            }

            // A name with no manifest: an unfinished share, or another push --create a moment from committing it.
            if (!waitForCreator || wait >= CreatorWaits)
            {
                return Result.Failure<PushShare?>(ShareErrors.Incomplete(name, shareId));
            }

            await Task.Delay(committer.BackOff(wait + 1), timeProvider, cancellationToken);
        }

        return Result.Failure<PushShare?>(ShareErrors.NotFound(shareId));
    }

    /// <summary>
    /// <c>--create</c>: claim the name (<c>If-None-Match: *</c>), then commit an empty revision 1 at
    /// once, so other machines pushing with <c>--create</c> right now find a share to push into
    /// rather than an unfinished one. The files then go in as an ordinary push (revision 2). If
    /// another machine claimed the name first, this push joins that share.
    /// </summary>
    private async Task<Result<PushShare>> CreateOrJoinAsync(ShareName name, CompressionSetting compression, PickedSources picked, bool mustCreate, CancellationToken cancellationToken)
    {
        Result ready = await store.EnsureReadyForNewShareAsync(cancellationToken);
        if (ready.IsFailure)
        {
            return Result.Failure<PushShare>(ready.Error);
        }

        var shareId = ShareId.New();
        DateTimeOffset now = Now();
        Result<string> claimed = await aliases.CreateAsync(new AliasRecord(name, shareId, now, machine.Name), cancellationToken);
        if (claimed.IsFailure)
        {
            if (claimed.Error.Code != "Storage.AlreadyExists")
            {
                return Result.Failure<PushShare>(claimed.Error);
            }

            if (mustCreate)
            {
                Result<PushShare?> taken = await CheckNameFreeAsync(name, cancellationToken);
                return Result.Failure<PushShare>(taken.IsFailure ? taken.Error : ShareErrors.NameTaken(name, shareId));
            }

            logger.LogInformation("Share {Name} was created by another machine meanwhile; pushing into it", name);
            Result<PushShare?> joined = await FindShareAsync(ShareReference.For(name), allowMissing: false, waitForCreator: true, cancellationToken);
            if (joined.IsFailure)
            {
                return Result.Failure<PushShare>(joined.Error);
            }

            Result notTheShare = await CheckNotSyncedWithAsync(picked, joined.Value!, cancellationToken);
            return notTheShare.IsFailure ? Result.Failure<PushShare>(notTheShare.Error) : joined.Value!;
        }

        Result<Manifest> empty = Manifest.CreateNew(shareId, [], now, machine.Name, compression);
        if (empty.IsFailure)
        {
            return Result.Failure<PushShare>(empty.Error);
        }

        Result<string> committed = await store.CreateManifestAsync(shareId, empty.Value, cancellationToken);
        if (committed.IsFailure)
        {
            return Result.Failure<PushShare>(committed.Error);
        }

        await committer.WriteHistoryAsync(shareId, empty.Value, cancellationToken);
        return new PushShare(shareId, name, new ManifestSnapshot(empty.Value, committed.Value), CreatedHere: true);
    }

    /// <summary>
    /// A source folder that (or whose parent) already syncs with this share would come back as a
    /// second copy on its next sync: refused, whatever <c>--force</c> says.
    /// </summary>
    private async Task<Result> CheckNotSyncedWithAsync(PickedSources picked, PushShare share, CancellationToken cancellationToken)
    {
        // A file's folder is found by the source itself: Path here would split by this OS's rules.
        IEnumerable<string> paths = picked.Chosen.Select(source => source.Info.FullPath).Distinct(StringComparer.Ordinal);

        foreach (string path in paths)
        {
            Result<IReadOnlyList<SyncedFolder>> synced = await sources.FindSyncedFoldersAsync(path, cancellationToken);
            if (synced.IsFailure)
            {
                return Result.Failure(synced.Error);
            }

            if (synced.Value.FirstOrDefault(found => found.ShareId == share.ShareId) is { } same)
            {
                return Result.Failure(PushErrors.SourceIsTheShare(same.FullPath, share.Name?.Value ?? share.ShareId.ToString()));
            }
        }

        return Result.Success();
    }

    private async Task<Result<PushReport>> CommitAsync(
        PushCommand command,
        PushShare share,
        PushTarget target,
        DateTimeOffset started,
        IReadOnlyList<string> sourcePaths,
        IReadOnlyList<PushedEntry> pushed,
        bool withRecord,
        PushFilesOutcome read,
        List<SkippedPath> skipped,
        List<string> warnings,
        bool created,
        FilterSummary filters,
        PushStdinReport? stdin,
        ISyncProgressReporter progress,
        CancellationToken cancellationToken)
    {
        HashSet<Domain.Content.ContentHash> sent = [.. read.Sent];
        SharePath? committedFolder = null;
        bool recordLeftOut = false;

        progress.PhaseStarted(SyncPhase.Committing);
        Result<CommitOutcome> outcome = await committer.CommitAsync(
            share.ShareId,
            async (head, ct) =>
            {
                // Re-planned on every attempt: the same entries, added to whatever HEAD is now, in a folder still free there.
                Result<SharePath> folder = PushPlanner.ChooseFolder(head.Manifest.Entries, target);
                if (folder.IsFailure)
                {
                    return Result.Failure<Manifest?>(folder.Error);
                }

                List<PushedEntry> entries = [.. pushed];
                if (withRecord)
                {
                    PushedEntry? record = await UploadRecordAsync(share, head.Manifest, target, started, sourcePaths, folder.Value, read, skipped, filters, stdin, sent, ct);
                    recordLeftOut = record is null;
                    if (record is not null)
                    {
                        entries.Add(record);
                    }
                }

                Result<PushPlan> plan = PushPlanner.Plan(head.Manifest, entries, target, Now(), machine.Name);
                if (plan.IsFailure)
                {
                    return Result.Failure<Manifest?>(plan.Error);
                }

                committedFolder = plan.Value.Folder;
                return plan.Value.Manifest;
            },
            cancellationToken,
            options.MaxPushCommitAttempts);

        if (outcome.IsFailure)
        {
            if (outcome.Error.Code == "Shares.Deleted")
            {
                await RemoveSentAsync(share.ShareId, sent, cancellationToken);
            }

            return Result.Failure<PushReport>(outcome.Error);
        }

        CommitOutcome done = outcome.Value;
        if (recordLeftOut)
        {
            warnings.Add($"The push record ({PushRecord.FileName}) could not be uploaded, so it was left out; the files were pushed.");
        }

        if (!done.HistoryWritten)
        {
            warnings.Add("The push was committed, but the history copy of its revision could not be written.");
        }

        IgnoredByShare ignored = await CheckShareIgnoreAsync(share, done.Remote.Manifest, committedFolder!, pushed, cancellationToken);
        warnings.AddRange(ignored.Warnings);

        return Report(share, command, committedFolder!, done.Committed!.Revision, committed: true, created, read, done.Attempts, skipped, warnings, ignored.Count, filters, stdin);
    }

    /// <returns>The record's entry, or <c>null</c> if it couldn't be uploaded (the push goes on without it).</returns>
    private async Task<PushedEntry?> UploadRecordAsync(
        PushShare share,
        Manifest head,
        PushTarget target,
        DateTimeOffset started,
        IReadOnlyList<string> sourcePaths,
        SharePath folder,
        PushFilesOutcome read,
        IReadOnlyList<SkippedPath> skipped,
        FilterSummary filters,
        PushStdinReport? stdin,
        HashSet<Domain.Content.ContentHash> sent,
        CancellationToken cancellationToken)
    {
        DateTimeOffset finished = Now();
        PushRecord record = new(
            target.Host,
            machine.UserName,
            machine.OperatingSystem,
            machine.MysyncVersion,
            started,
            finished,
            sourcePaths,
            folder.Value,
            read.Files.Count,
            read.Files.Sum(file => file.Entry.Size),
            [.. skipped.Select(skip => new PushRecordSkip(skip.Path, SkipCauseCodes.Of(skip.Cause), skip.Detail))],
            filters.Settings,
            filters.Settings is null ? null : filters.FilteredOut,
            stdin is null ? null : new PushRecordStdin(stdin.Name, stdin.Bytes));

        byte[] bytes = recordSerializer.Serialize(record);
        using MemoryStream content = new(bytes, writable: false);
        Domain.Content.ContentHash hash = await hasher.HashAsync(content, cancellationToken);
        Result<FileEntry> entry = FileEntry.Create(hash, bytes.LongLength, finished, executable: false);
        if (entry.IsFailure)
        {
            return null;
        }

        Result<long?> uploaded = await transfers.UploadOneAsync(
            share.ShareId,
            RecordPath,
            entry.Value,
            _ => Task.FromResult(Result.Success<Stream>(new MemoryStream(bytes, writable: false))),
            head.Compression,
            NullSyncProgressReporter.Instance,
            cancellationToken);
        if (uploaded.IsFailure)
        {
            logger.LogWarning("Could not upload the push record: {Error}", uploaded.Error.Code);
            return null;
        }

        if (uploaded.Value is not null)
        {
            sent.Add(hash);
        }

        return new PushedEntry(RecordPath, entry.Value);
    }

    /// <summary>
    /// Clones apply the share's root <c>.mysyncignore</c> and <c>.gitignore</c> (a union) to
    /// downloads, so pushed files they match would sit in the share unseen: they are pushed anyway,
    /// with a warning that says so.
    /// </summary>
    private async Task<IgnoredByShare> CheckShareIgnoreAsync(PushShare share, Manifest head, SharePath folder, IReadOnlyList<PushedEntry> pushed, CancellationToken cancellationToken)
    {
        List<IIgnoreMatcher> matchers = [];
        List<string> names = [];
        List<string> warnings = [];

        foreach ((string name, SharePath path) in IgnoreFilePaths)
        {
            if (head.Entries.GetValueOrDefault(path) is not FileEntry file)
            {
                continue;
            }

            Result<string> rules = await ReadIgnoreFileAsync(share.ShareId, name, file, cancellationToken);
            if (rules.IsFailure)
            {
                warnings.Add($"The share's {name} couldn't be read ({rules.Error.Description}), so the pushed files weren't checked against it.");
                continue;
            }

            matchers.Add(ignoreRules.Compile(rules.Value));
            names.Add(name);
        }

        if (matchers.Count == 0)
        {
            return warnings.Count == 0 ? IgnoredByShare.None : new IgnoredByShare(0, warnings);
        }

        IIgnoreMatcher matcher = matchers.Count == 1 ? matchers[0] : new UnionIgnoreMatcher(matchers);
        List<string> matched = [.. pushed
            .Where(entry => entry.Entry is FileEntry)
            .Select(entry => PushPlanner.Under(folder, entry.Path))
            .Where(path => matcher.IsIgnoredOrInsideIgnored(path, isDirectory: false))
            .Select(path => path.Value)];

        if (matched.Count == 0)
        {
            return warnings.Count == 0 ? IgnoredByShare.None : new IgnoredByShare(0, warnings);
        }

        string shown = string.Join(", ", matched.Take(ShownIgnoredPaths).Select(PathErrors.Display));
        warnings.Add(string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{matched.Count} pushed files match the share's {string.Join(" and ", names)}, so machines that sync this share won't download them: {shown}{(matched.Count > ShownIgnoredPaths ? ", …" : string.Empty)}"));
        return new IgnoredByShare(matched.Count, warnings);
    }

    private async Task<Result<string>> ReadIgnoreFileAsync(ShareId shareId, string name, FileEntry file, CancellationToken cancellationToken)
    {
        const int MaxBytes = 1024 * 1024;
        if (file.Size > MaxBytes)
        {
            return Result.Failure<string>(LocalFileErrors.Unreadable(name, $"it is larger than {MaxBytes / 1024} KB"));
        }

        Result<Stream> opened = await codec.OpenDecodedAsync(shareId, file, cancellationToken);
        if (opened.IsFailure)
        {
            return Result.Failure<string>(opened.Error);
        }

        try
        {
            await using Stream stream = opened.Value;
            using MemoryStream buffer = new();
            await stream.CopyToAsync(buffer, cancellationToken);
            buffer.Position = 0;
            if (await hasher.HashAsync(buffer, cancellationToken) != file.Sha256)
            {
                return Result.Failure<string>(StorageErrors.CorruptObject(name, "it doesn't match its hash"));
            }

            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetString(buffer.ToArray()).TrimStart('\uFEFF');
        }
        catch (IOException exception)
        {
            return Result.Failure<string>(LocalFileErrors.Unreadable(name, exception.Message));
        }
    }

    private static IEnumerable<string> NameWarnings(IReadOnlyList<PushedEntry> pushed)
    {
        foreach (PushedEntry entry in pushed)
        {
            Result windows = PathRules.CheckWindowsCompatible(entry.Path);
            if (windows.IsFailure)
            {
                yield return $"{windows.Error.Description} Windows machines won't be able to download it.";
            }
        }

        foreach (CaseCollision collision in PathRules.FindCaseCollisions(pushed.Select(entry => entry.Path)))
        {
            yield return $"These pushed paths differ only in case, so case-insensitive machines (Windows, macOS) won't be able to download them: {string.Join(", ", collision.Spellings.Select(PathErrors.Display))}";
        }
    }

    private async Task RemoveSentAsync(ShareId shareId, IEnumerable<Domain.Content.ContentHash> sent, CancellationToken cancellationToken)
    {
        foreach (Domain.Content.ContentHash hash in sent)
        {
            Result removed = await store.DeleteObjectAsync(shareId, hash, cancellationToken);
            if (removed.IsFailure)
            {
                logger.LogWarning("Could not remove an object pushed to the deleted share: {Error}", removed.Error.Code);
            }
        }
    }

    private static PushReport NothingToPush(
        PushShare? share, PushCommand command, PushTarget target, List<SkippedPath> skipped, List<string> warnings, bool created, FilterSummary filters, PushStdinReport? stdin = null) =>
        new(
            share?.ShareId,
            share?.Name ?? command.Share.Name,
            target.Candidate(1).Value,
            share?.Head.Manifest.Revision,
            Committed: false,
            command.DryRun,
            created,
            0,
            0,
            TransferTotals.None,
            TransferTotals.None,
            0,
            [.. skipped.OrderBy(skip => skip.Path, StringComparer.Ordinal)],
            [.. warnings],
            0,
            filters.Settings,
            filters.FilteredOut,
            [],
            CompressionOf(share, command))
        {
            Stdin = stdin,
        };

    private static PushReport Report(
        PushShare? share,
        PushCommand command,
        SharePath folder,
        Revision? revision,
        bool committed,
        bool created,
        PushFilesOutcome read,
        int attempts,
        List<SkippedPath> skipped,
        List<string> warnings,
        int ignored,
        FilterSummary filters,
        PushStdinReport? stdin)
    {
        List<CapturedFile> sentFiles = [.. read.Files.Where(file => file.Uploaded)];
        List<CapturedFile> storedFiles = [.. read.Files.Where(file => !file.Uploaded)];

        return new PushReport(
            share?.ShareId,
            share?.Name ?? command.Share.Name,
            folder.Value,
            revision,
            committed,
            command.DryRun,
            created,
            read.Files.Count,
            read.Files.Sum(file => file.Entry.Size),
            new TransferTotals(sentFiles.Count, sentFiles.Sum(file => file.Entry.Size), sentFiles.Sum(file => file.StoredBytes)),
            new TransferTotals(storedFiles.Count, storedFiles.Sum(file => file.Entry.Size)),
            attempts,
            [.. skipped.OrderBy(skip => skip.Path, StringComparer.Ordinal)],
            [.. warnings],
            ignored,
            filters.Settings,
            filters.FilteredOut,
            command.DryRun ? [.. read.Files.Select(file => file.Path.Value)] : [],
            CompressionOf(share, command))
        {
            Stdin = stdin,
        };
    }

    /// <summary>
    /// The setting this push uploads with: the share's own, or for a share it is about to create
    /// (a dry run of <c>--create</c>) the one it would start with: the default, unless <c>--no-compress</c>.
    /// </summary>
    private static CompressionSetting CompressionOf(PushShare? share, PushCommand command) =>
        share?.Head.Manifest.Compression
        ?? command.Compression ?? CompressionSettings.DefaultForNewShares;

    /// <summary>
    /// The asked-for setting only decides how a share this push creates starts. For a share that exists
    /// it changes nothing (as <c>mysync compression</c> would); say so when the share's setting differs.
    /// </summary>
    private static void WarnIfCompressIgnored(PushCommand command, PushShare? share, List<string> warnings)
    {
        if (command.Compression is not { } asked || share is not { CreatedHere: false } || share.Head.Manifest.Compression == asked)
        {
            return;
        }

        string name = share.Name?.Value ?? share.ShareId.ToString();
        warnings.Add(asked == CompressionSetting.Gzip
            ? $"Compression is a setting of the share. Turn it on with: mysync compression on --share {name}"
            : $"Compression is a setting of the share. Turn it off with: mysync compression off --share {name}");
    }

    private static SkippedPath ToSkip(SkippedLocalPath local) => new(local.Path, local.Reason switch
    {
        LocalSkipReason.Unreadable => SkipCause.Unreadable,
        LocalSkipReason.InvalidName => SkipCause.InvalidName,
        LocalSkipReason.Symlink => SkipCause.Symlink,
        _ => SkipCause.Unstable,
    }, local.Detail);

    private DateTimeOffset Now() => new(clock.UtcNow, TimeSpan.Zero);

    /// <param name="NamedFiles">Where each file named as an argument lands (a filter leaving one out gets a warning).</param>
    private sealed record PickedSources(
        IReadOnlyList<(LocalSourceInfo Info, PushSourceRoot Root)> Chosen,
        IReadOnlyList<SourceToList> ToList,
        IReadOnlyList<SkippedPath> Skipped,
        IReadOnlySet<SharePath> NamedFiles);

    /// <summary>The filters given (<c>null</c>: none) and what they left out, for the report and the record.</summary>
    private sealed record FilterSummary(PushFilterSettings? Settings, PushFilteredOut FilteredOut);

    /// <param name="CreatedHere">This push created it (<c>--create</c>).</param>
    private sealed record PushShare(ShareId ShareId, ShareName? Name, ManifestSnapshot Head, bool CreatedHere);

    private sealed record IgnoredByShare(int Count, IReadOnlyList<string> Warnings)
    {
        public static IgnoredByShare None { get; } = new(0, []);
    }
}
