using System.Text.Json;
using MySync.Domain.State;
using MySync.Testing;
using Shouldly;
using Xunit;

namespace MySync.EndToEndTests.Cli;

/// <summary>
/// The real <c>mysync</c> binary, run as a process in temp folders against real Azure storage: exit codes
/// (CLAUDE.md §10), stdout for output and stderr for everything else, <c>--json</c>, the one
/// prompt, and no secret anywhere. Nothing in <c>apps/mysync/Rendering</c> has unit tests; this is
/// where the CLI's behaviour is held.
/// </summary>
public sealed class CliTests : IDisposable
{
    private readonly AzureTestStorage _azure;
    private readonly TempShareFolder _a = new();
    private readonly TempShareFolder _b = new();
    private readonly string _container = AzureTestStorage.NewContainerName();

    public CliTests(StorageFixture storage) => _azure = storage.AzureStorage;

    [Theory]
    [InlineData("--help")]
    [InlineData("--version")]
    [InlineData("sync", "--help")]
    [InlineData("init", "--help")]
    public async Task HelpAndVersion_Should_Work_WithNothingConfigured(params string[] arguments)
    {
        CliResult result = await CliProcess.RunAsync(_a.Path, new Dictionary<string, string?>(), arguments);

        result.ExitCode.ShouldBe(0, result.ToString());
        result.StdOut.ShouldNotBeEmpty();
    }

    [Theory]
    [InlineData("init")]
    [InlineData("push")]
    public async Task Help_Should_ListNoCompress_AndNotTheDeprecatedCompress(string command)
    {
        CliResult result = await CliProcess.RunAsync(_a.Path, new Dictionary<string, string?>(), command, "--help");

        result.ExitCode.ShouldBe(0, result.ToString());
        result.StdOut.ShouldContain("--no-compress");
        result.StdOut.ShouldNotContain("--compress");
    }

    [Theory]
    [InlineData("init", "--compress", "--no-compress")]
    [InlineData("push", "logs", "--create", "--no-compress", "--compress")]
    public async Task CompressWithNoCompress_Should_ExitTwo_BeforeAnyStorageCall(params string[] arguments)
    {
        CliResult result = await CliProcess.RunWithoutStorageAsync(_a.Path, arguments);

        result.ExitCode.ShouldBe(2, result.ToString());
        result.StdErr.ShouldContain("--compress and --no-compress can't be used together");
        _a.Exists(StateFileNames.State).ShouldBeFalse();
    }

    [Theory]
    [InlineData("snyc")]
    [InlineData("sync", "--no-such-option")]
    [InlineData("sync", "--parallel", "0")]
    [InlineData("init", "--name", "Bad Name!")]
    [InlineData("rename")]
    [InlineData("compression", "maybe")]
    [InlineData("info", "{" + "0b6f3c1e-8f0a-4c43-9d3e-5a1f2b7c9e10" + "}")]
    public async Task UsageErrors_Should_ExitTwo_WithTheMessageOnStderr(params string[] arguments)
    {
        CliResult result = await RunAsync(_a, arguments);

        result.ExitCode.ShouldBe(2, result.ToString());
        result.StdErr.ShouldNotBeEmpty();
        result.StdOut.ShouldBeEmpty();
    }

    [Fact]
    public async Task CreateCloneAndSync_Should_PrintTheShareId_AndExitZero()
    {
        _a.WriteFile("docs/readme.md", "# hi").WriteFile("notes.txt", "n");

        CliResult created = await InitAsync(_a);
        string shareId = ShareIdOf(_a);
        CliResult uploaded = await RunAsync(_a, "sync");
        CliResult cloned = await RunAsync(_b, "clone", shareId, ".");
        _a.WriteFile("notes.txt", "edited on a");
        CliResult synced = await RunAsync(_a, "sync");
        CliResult pulled = await RunAsync(_b, "sync");

        created.ExitCode.ShouldBe(0, created.ToString());
        created.StdOut.ShouldContain($"({shareId}). Nothing is uploaded yet.");
        created.StdOut.ShouldContain("Upload with:    mysync sync (2 files, 5 B)");
        created.StdOut.ShouldContain("Share it with:  mysync clone cli-"); // by name; this test clones by ID
        uploaded.ExitCode.ShouldBe(0, uploaded.ToString());
        uploaded.StdOut.ShouldContain("↑ 2 files 5 B");
        uploaded.StdOut.ShouldContain("committed revision 2"); // 1 is init's empty revision
        cloned.ExitCode.ShouldBe(0, cloned.ToString());
        cloned.StdOut.ShouldContain($"Cloned share {shareId}");
        synced.ExitCode.ShouldBe(0, synced.ToString());
        synced.StdOut.ShouldContain("committed revision 3");
        pulled.ExitCode.ShouldBe(0, pulled.ToString());
        _b.Files().ShouldBe(_a.Files());
    }

    [Theory]
    [InlineData("NOT_A_CI", "1")]
    [InlineData("GITHUB_ACTIONS", "true")] // Spectre turns ANSI on for these unless told otherwise
    [InlineData("TF_BUILD", "True")]
    public async Task Progress_Should_GoToStderr_AsPlainLines_WhenThereIsNoTerminal_EvenInCi(string variable, string value)
    {
        _a.WriteFile("a.txt", "a");
        (await InitAsync(_a)).ExitCode.ShouldBe(0);

        CliResult created = await RunAsync(_a, new Dictionary<string, string?> { [variable] = value }, "sync");

        created.StdErr.ShouldContain("Scanning the folder…");
        created.StdErr.ShouldContain("↑ Uploading 1 file");
        created.StdOut.ShouldNotContain("Scanning");
        (created.StdOut + created.StdErr).ShouldNotContain("\u001b[", customMessage: "no ANSI escapes when output is redirected");
    }

    [Fact]
    public async Task Json_Should_PrintOneDocumentOnStdout_AndNothingElse()
    {
        _a.WriteFile("a.txt", "a");

        CliResult created = await InitAsync(_a, "--json");
        CliResult synced = await RunAsync(_a, "sync", "--json");

        created.ExitCode.ShouldBe(0, created.ToString());
        using (var json = JsonDocument.Parse(created.StdOut))
        {
            json.RootElement.GetProperty("command").GetString().ShouldBe("init");
            json.RootElement.GetProperty("shareId").GetString().ShouldBe(ShareIdOf(_a));
            json.RootElement.GetProperty("name").GetString()!.ShouldStartWith("cli-");
            json.RootElement.GetProperty("revision").GetInt64().ShouldBe(1);
            json.RootElement.GetProperty("fileCount").GetInt32().ShouldBe(1);
            json.RootElement.GetProperty("syncCommand").GetString().ShouldBe("mysync sync");
            json.RootElement.GetProperty("exitCode").GetInt32().ShouldBe(0);
        }

        created.StdErr.ShouldBeEmpty();
        synced.ExitCode.ShouldBe(0, synced.ToString());
        using (var json = JsonDocument.Parse(synced.StdOut))
        {
            json.RootElement.GetProperty("command").GetString().ShouldBe("sync");
            json.RootElement.GetProperty("uploaded").GetProperty("files").GetInt32().ShouldBe(1);
            json.RootElement.TryGetProperty("folder", out _).ShouldBeFalse(); // clone's fields only
            json.RootElement.TryGetProperty("createdFolder", out _).ShouldBeFalse();
        }

        synced.StdErr.ShouldBeEmpty();
    }

    [Fact]
    public async Task AConflict_Should_ExitThree_AndBeListed_InTextAndJson()
    {
        await CreateAndCloneAsync(("report.txt", "base"));
        _a.WriteFile("report.txt", "a's edit");
        (await RunAsync(_a, "sync")).ExitCode.ShouldBe(0);
        _b.WriteFile("report.txt", "b's edit");

        CliResult text = await RunAsync(_b, "sync");
        CliResult json = await RunAsync(_b, "sync", "--json");

        text.ExitCode.ShouldBe(3, text.ToString());
        text.StdOut.ShouldContain("1 conflict");
        text.StdOut.ShouldContain("report.txt");
        text.StdOut.ShouldContain("modify/modify");
        json.ExitCode.ShouldBe(3);
        using var document = JsonDocument.Parse(json.StdOut);
        JsonElement conflict = document.RootElement.GetProperty("conflicts").EnumerateArray().Single();
        conflict.GetProperty("path").GetString().ShouldBe("report.txt");
        conflict.GetProperty("kind").GetString().ShouldBe("modify/modify");
        document.RootElement.GetProperty("exitCode").GetInt32().ShouldBe(3);
        _b.ReadText("report.txt").ShouldBe("b's edit");
    }

    [Fact]
    public async Task ASkippedPath_Should_ExitNine_AndSayWhy()
    {
        _a.WriteFile("real.txt", "r");
        try
        {
            File.CreateSymbolicLink(_a.Combine("link.txt"), _a.Combine("real.txt"));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Assert.Skip($"symlinks need Developer Mode on Windows: {exception.Message}");
        }

        (await InitAsync(_a)).ExitCode.ShouldBe(0);
        CliResult created = await RunAsync(_a, "sync");

        created.ExitCode.ShouldBe(9, created.ToString());
        created.StdOut.ShouldContain("1 path skipped");
        created.StdOut.ShouldContain("link.txt");
        created.StdOut.ShouldContain("symlink");
    }

    [Fact]
    public async Task CloningAShareThatDoesNotExist_Should_ExitEight()
    {
        CliResult result = await RunAsync(_b, "clone", Guid.NewGuid().ToString(), ".");

        result.ExitCode.ShouldBe(8, result.ToString());
        result.StdErr.ShouldContain("not found", Case.Insensitive);
    }

    [Fact]
    public async Task MissingConfiguration_Should_ExitTwo_NamingTheVariable_AlsoInJson()
    {
        _a.WriteFile("a.txt", "a");

        CliResult text = await CliProcess.RunAsync(_a.Path, new Dictionary<string, string?>(), "sync");
        CliResult json = await CliProcess.RunAsync(_a.Path, new Dictionary<string, string?>(), "sync", "--json");

        text.ExitCode.ShouldBe(2, text.ToString());
        text.StdErr.ShouldContain("AZURE_STORAGE_CONNECTION_STRING");
        json.ExitCode.ShouldBe(2);
        using var document = JsonDocument.Parse(json.StdOut);
        document.RootElement.GetProperty("error").GetProperty("code").GetString().ShouldBe("Configuration.Missing");
        _a.Exists(StateFileNames.State).ShouldBeFalse();
    }

    [Theory]
    [InlineData("MYSYNC_PARALLELISM", "lots")]
    [InlineData("MYSYNC_PARALLELISM", "65")]
    [InlineData("MYSYNC_CONTAINER", "Not_Valid")]
    public async Task AnInvalidSetting_Should_ExitTwo_NamingTheVariable(string variable, string value)
    {
        _a.WriteFile("a.txt", "a");

        CliResult result = await RunAsync(_a, new Dictionary<string, string?> { [variable] = value }, "sync");

        result.ExitCode.ShouldBe(2, result.ToString());
        result.StdErr.ShouldContain(variable);
    }

    [Fact]
    public async Task AWrongKey_Should_ExitEight_AndNoOutputShouldCarryTheKey_EvenVerbose()
    {
        _a.WriteFile("a.txt", "a");
        string wrongKey = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(64));
        string connectionString = string.Join(';', _azure.ConnectionString.Split(';')
            .Select(part => part.StartsWith("AccountKey=", StringComparison.OrdinalIgnoreCase) ? $"AccountKey={wrongKey}" : part));

        CliResult result = await RunAsync(_a, new Dictionary<string, string?> { ["AZURE_STORAGE_CONNECTION_STRING"] = connectionString }, "init", "--name", "cli-wrong-key", "--verbose");

        result.ExitCode.ShouldBe(8, result.ToString());
        result.StdErr.ShouldContain("rejected the credentials");
        (result.StdOut + result.StdErr).ShouldNotContain(wrongKey);
        (result.StdOut + result.StdErr).ShouldNotContain(wrongKey[..20]);
    }

    [Fact]
    public async Task DeletingMostFiles_Should_ExitSeven_UntilAllowed()
    {
        (string Path, string Content)[] files = [.. Enumerable.Range(0, 12).Select(i => ($"f{i:D2}.txt", $"{i}"))];
        await CreateAndCloneAsync(files);
        foreach ((string path, _) in files)
        {
            File.Delete(_a.Combine(path));
        }

        CliResult blocked = await RunAsync(_a, "sync");
        CliResult allowed = await RunAsync(_a, "sync", "--allow-mass-delete");

        blocked.ExitCode.ShouldBe(7, blocked.ToString());
        blocked.StdErr.ShouldContain("--allow-mass-delete");
        allowed.ExitCode.ShouldBe(0, allowed.ToString());
    }

    [Fact]
    public async Task DryRun_Should_ShowThePlan_AndChangeNothing()
    {
        await CreateAndCloneAsync(("a.txt", "a"));
        _a.WriteFile("a.txt", "edited").WriteFile("new.txt", "new");
        string stateBefore = _a.ReadText(StateFileNames.State);

        CliResult dryRun = await RunAsync(_a, "sync", "--dry-run");
        CliResult other = await RunAsync(_b, "sync");

        dryRun.ExitCode.ShouldBe(0, dryRun.ToString());
        dryRun.StdOut.ShouldContain("Dry run");
        dryRun.StdOut.ShouldContain("↑ upload (2)");
        dryRun.StdOut.ShouldContain("new.txt");
        _a.ReadText(StateFileNames.State).ShouldBe(stateBefore);
        other.StdOut.ShouldContain("Already up to date");
    }

    [Fact]
    public async Task ALargeFolder_Should_NeedYes_WhenThereIsNoTerminal_AndUploadNothingWithout()
    {
        foreach (int i in Enumerable.Range(0, SyncThreshold + 1))
        {
            _a.WriteFile($"many/{i:D4}.txt", $"{i}"); // different contents: each one is its own upload
        }

        CliResult created = await InitAsync(_a);
        CliResult refused = await RunAsync(_a, "sync");

        created.ExitCode.ShouldBe(0, created.ToString()); // init uploads nothing, so it doesn't ask
        refused.ExitCode.ShouldBe(2, refused.ToString());
        refused.StdErr.ShouldContain("--yes");
        (await RunAsync(_a, "info", "--json")).StdOut.ShouldContain("\"remoteRevision\": 1");

        CliResult confirmed = await RunAsync(_a, "sync", "--yes");

        confirmed.ExitCode.ShouldBe(0, confirmed.ToString());
        confirmed.StdOut.ShouldContain($"↑ {SyncThreshold + 1} files");

        _a.WriteFile("many/one-more.txt", "");
        (await RunAsync(_a, "sync")).ExitCode.ShouldBe(0, "only the first upload asks");
    }

    [Fact]
    public async Task AFolderInUse_Should_ExitSix()
    {
        await CreateAndCloneAsync(("a.txt", "a"));
        await using FileStream held = new(_a.Combine(StateFileNames.Lock), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

        CliResult result = await RunAsync(_a, "sync");

        result.ExitCode.ShouldBe(6, result.ToString());
        result.StdErr.ShouldContain("Another mysync process");
    }

    [Fact]
    public async Task ADryRunAfterInit_Should_PlanEveryFileAsAnUpload_AndUploadNothing()
    {
        _a.WriteFile("a.txt", "12345");
        (await InitAsync(_a)).ExitCode.ShouldBe(0);

        CliResult result = await RunAsync(_a, "sync", "--dry-run");

        result.ExitCode.ShouldBe(0, result.ToString());
        result.StdOut.ShouldContain("↑ upload (1)");
        (await RunAsync(_a, "info", "--json")).StdOut.ShouldContain("\"remoteRevision\": 1");
    }

    [Theory]
    [InlineData("sync", "next-wave")]
    [InlineData("sync", "--name", "next-wave")]
    [InlineData("sync", "--compress")]
    [InlineData("tui", "--name", "next-wave")]
    [InlineData("tui", "--compress")]
    public async Task TheOldWaysToCreateOrClone_Should_ExitTwo_SayingWhatReplacedThem(params string[] arguments)
    {
        CliResult result = await CliProcess.RunAsync(_a.Path, new Dictionary<string, string?>(), arguments);

        result.ExitCode.ShouldBe(2, result.ToString());
        result.StdErr.ShouldContain(arguments.Contains("next-wave") && !arguments.Contains("--name") ? "mysync clone next-wave" : "mysync init");
        if (arguments.Contains("--compress"))
        {
            result.StdErr.ShouldContain("Run 'mysync init' first");
            result.StdErr.ShouldContain("new shares are compressed by default");
            result.StdErr.ShouldNotContain("init --compress");
        }

        _a.Exists(StateFileNames.State).ShouldBeFalse();
    }

    [Fact]
    public async Task StatusConflictsAndInfo_Should_ShowTheConflict_WithoutChangingAnything()
    {
        await ConflictOnBAsync();
        string stateBefore = _b.ReadText(StateFileNames.State);

        CliResult status = await RunAsync(_b, "status");
        CliResult conflicts = await RunAsync(_b, "conflicts", "--json");
        CliResult conflictsText = await RunAsync(_b, "conflicts");
        CliResult info = await RunAsync(_b, "info", "--json");

        status.ExitCode.ShouldBe(3, status.ToString());
        status.StdOut.ShouldContain("Status");
        status.StdOut.ShouldContain("report.txt");
        conflicts.ExitCode.ShouldBe(0, conflicts.ToString());
        using var listed = JsonDocument.Parse(conflicts.StdOut);
        listed.RootElement.GetProperty("conflicts").EnumerateArray().Single().GetProperty("path").GetString().ShouldBe("report.txt");
        conflictsText.StdOut.ShouldContain("See what differs:  mysync diff");
        conflictsText.StdOut.ShouldContain("  mysync diff report.txt");
        info.ExitCode.ShouldBe(0, info.ToString());
        using var described = JsonDocument.Parse(info.StdOut);
        described.RootElement.GetProperty("openConflicts").GetInt32().ShouldBe(1);
        described.RootElement.GetProperty("accountName").GetString().ShouldBe(_azure.AccountName);
        described.RootElement.GetProperty("remoteRevision").GetInt64().ShouldBe(3); // init, the first sync, a's edit
        _b.ReadText(StateFileNames.State).ShouldBe(stateBefore);
    }

    [Fact]
    public async Task ResolveKeepLocal_Should_ExitZero_AndTheOtherMachineGetsThatVersion()
    {
        await ConflictOnBAsync();

        CliResult resolved = await RunAsync(_b, "resolve", "./report.txt", "--keep", "local");
        CliResult pulled = await RunAsync(_a, "sync");
        CliResult conflicts = await RunAsync(_b, "conflicts");

        resolved.ExitCode.ShouldBe(0, resolved.ToString());
        resolved.StdOut.ShouldContain("Resolved 1 conflict");
        pulled.ExitCode.ShouldBe(0, pulled.ToString());
        _a.ReadText("report.txt").ShouldBe("b's edit");
        conflicts.StdOut.ShouldContain("No open conflicts");
        _b.ReadText(StateFileNames.ConflictLog).ShouldContain("RESOLVED keep-local report.txt");
    }

    [Fact]
    public async Task ResolveAllKeepRemote_Should_TakeTheSharesVersion_AsJson()
    {
        await ConflictOnBAsync();

        CliResult resolved = await RunAsync(_b, "resolve", "--all", "--keep", "remote", "--json");

        resolved.ExitCode.ShouldBe(0, resolved.ToString());
        using var json = JsonDocument.Parse(resolved.StdOut);
        json.RootElement.GetProperty("command").GetString().ShouldBe("resolve");
        json.RootElement.GetProperty("resolved").EnumerateArray().Select(path => path.GetString()).ShouldBe(["report.txt"]);
        _b.ReadText("report.txt").ShouldBe("a's edit");
    }

    [Theory]
    [InlineData("resolve", "report.txt")]                                // no --keep
    [InlineData("resolve", "--keep", "both", "report.txt")]
    [InlineData("resolve", "--keep", "local")]                           // no path, no --all
    [InlineData("gc", "--keep-revisions", "0")]
    [InlineData("gc", "--grace-hours", "0")]
    [InlineData("diff", "--print", "remote")]                                 // no path
    [InlineData("diff", "report.txt", "notes.txt", "--print", "remote")]      // two paths
    [InlineData("diff", "report.txt", "--print", "remote", "--stat")]
    [InlineData("diff", "report.txt", "--print", "base", "--base")]
    [InlineData("diff", "report.txt", "--print", "local", "--json")]
    [InlineData("diff", "report.txt", "--print", "theirs")]
    [InlineData("diff", "--context", "1001")]
    public async Task BadResolveGcAndDiffArguments_Should_ExitTwo_BeforeAnyStorageCall(params string[] arguments)
    {
        CliResult result = await CliProcess.RunWithoutStorageAsync(_b.Path, arguments);

        result.ExitCode.ShouldBe(2, result.ToString());
        result.StdErr.ShouldNotBeEmpty();
    }

    [Theory]
    [InlineData("resolve", "notes.txt", "--keep", "local")]              // not in conflict
    [InlineData("diff", "no-such.txt")]                                  // neither here nor in the share
    public async Task ResolveAndDiff_OfAPathTheyCantUse_Should_ExitTwo(params string[] arguments)
    {
        await ConflictOnBAsync();

        CliResult result = await RunAsync(_b, arguments);

        result.ExitCode.ShouldBe(2, result.ToString());
        result.StdErr.ShouldNotBeEmpty();
    }

    [Fact]
    public async Task Gc_Should_ListWhatItWouldDelete_AndDeleteNothingOnADryRun()
    {
        await CreateAndCloneAsync(("a.txt", "a"));

        CliResult dryRun = await RunAsync(_a, "gc", "--dry-run", "--json");

        dryRun.ExitCode.ShouldBe(0, dryRun.ToString());
        using var json = JsonDocument.Parse(dryRun.StdOut);
        json.RootElement.GetProperty("dryRun").GetBoolean().ShouldBeTrue();
        json.RootElement.GetProperty("deletedObjects").GetArrayLength().ShouldBe(0);
        json.RootElement.GetProperty("keptObjects").GetInt32().ShouldBe(1);
    }

    [Theory]
    [InlineData("sync")]
    [InlineData("status")]
    [InlineData("info")]
    [InlineData("conflicts")]
    [InlineData("gc")]
    public async Task ShareCommands_Should_ExitFour_InAFolderThatIsNotAShare_SayingToInitOrClone(string command)
    {
        _a.WriteFile("mine.txt", "mine");

        CliResult result = await CliProcess.RunWithoutStorageAsync(_a.Path, command);

        result.ExitCode.ShouldBe(4, result.ToString());
        result.StdErr.ShouldContain("not a share");
        result.StdErr.ShouldContain("mysync init");
        result.StdErr.ShouldContain("mysync clone <name>");
        _a.Exists(StateFileNames.State).ShouldBeFalse();
    }

    [Fact]
    public async Task Delete_Should_RefuseWithoutYes_AndChangeNothing()
    {
        string shareId = await CreateAndCloneAsync(("a.txt", "a"));

        CliResult refused = await RunAsync(_a, "delete");

        refused.ExitCode.ShouldBe(2, refused.ToString());
        refused.StdErr.ShouldContain("--yes");
        _a.Exists(StateFileNames.State).ShouldBeTrue();
        (await RunAsync(_b, "sync")).ExitCode.ShouldBe(0);
        ShareIdOf(_b).ShouldBe(shareId);
    }

    [Fact]
    public async Task Delete_Should_RemoveTheShare_AndOtherMachinesExitEight_SayingItWasDeleted()
    {
        await CreateAndCloneAsync(("secret.txt", "s3cr3t"));

        CliResult deleted = await RunAsync(_a, "delete", "--yes");
        CliResult synced = await RunAsync(_b, "sync");
        CliResult json = await RunAsync(_b, "status", "--json");

        deleted.ExitCode.ShouldBe(0, deleted.ToString());
        deleted.StdOut.ShouldContain("Deleted share");
        deleted.StdOut.ShouldContain("ordinary folder again");
        _a.Exists(StateFileNames.State).ShouldBeFalse();
        _a.ReadText("secret.txt").ShouldBe("s3cr3t");
        synced.ExitCode.ShouldBe(8, synced.ToString());
        synced.StdErr.ShouldContain("was deleted by");
        _b.ReadText("secret.txt").ShouldBe("s3cr3t");
        using var document = JsonDocument.Parse(json.StdOut);
        document.RootElement.GetProperty("error").GetProperty("code").GetString().ShouldBe("Shares.Deleted");
        document.RootElement.GetProperty("exitCode").GetInt32().ShouldBe(8);
    }

    [Fact]
    public async Task DeleteById_Should_Work_FromAnyFolder_AsJson()
    {
        string shareId = await CreateAndCloneAsync(("a.txt", "a"));
        TempShareFolder elsewhere = new();
        try
        {
            CliResult deleted = await RunAsync(elsewhere, "delete", shareId, "--yes", "--json");

            deleted.ExitCode.ShouldBe(0, deleted.ToString());
            using var json = JsonDocument.Parse(deleted.StdOut);
            json.RootElement.GetProperty("command").GetString().ShouldBe("delete");
            json.RootElement.GetProperty("shareId").GetString().ShouldBe(shareId);
            json.RootElement.GetProperty("objectsDeleted").GetInt32().ShouldBe(1);
            json.RootElement.GetProperty("localStateRemoved").GetBoolean().ShouldBeFalse();
            (await RunAsync(_b, "info")).ExitCode.ShouldBe(8);
        }
        finally
        {
            elsewhere.Dispose();
        }
    }

    [Fact]
    public async Task UpdateCheck_Should_ReportANewerRelease_FromALocalReleaseFolder_AsJson()
    {
        _a.WriteFile("releases/mysync-99.0.0/SHA256SUMS.txt", "unused for a check").WriteFile("releases/mysync-99.1.0-beta.1/SHA256SUMS.txt", "prerelease");

        CliResult text = await CliProcess.RunAsync(_a.Path, new Dictionary<string, string?> { ["MYSYNC_UPDATE_SOURCE"] = _a.Combine("releases") }, "update", "--check");
        CliResult json = await CliProcess.RunAsync(_a.Path, new Dictionary<string, string?> { ["MYSYNC_UPDATE_SOURCE"] = _a.Combine("releases") }, "update", "--check", "--json");

        text.ExitCode.ShouldBe(0, text.ToString());
        text.StdOut.ShouldContain("mysync 99.0.0 is available");
        text.StdErr.ShouldContain("significant change");
        using var document = JsonDocument.Parse(json.StdOut);
        document.RootElement.GetProperty("status").GetString().ShouldBe("available");
        document.RootElement.GetProperty("targetVersion").GetString().ShouldBe("99.0.0");
    }

    [Fact]
    public async Task Update_Should_RefuseToReplaceADevelopmentBuild_ExitFour()
    {
        if (CliProcess.IsPublishedBinary)
        {
            Assert.Skip("about dotnet mysync.dll; a published binary can update itself (tools/release/update-e2e.sh)");
        }

        _a.WriteFile("releases/mysync-99.0.0/SHA256SUMS.txt", "x");

        CliResult result = await CliProcess.RunAsync(_a.Path, new Dictionary<string, string?> { ["MYSYNC_UPDATE_SOURCE"] = _a.Combine("releases") }, "update");

        result.ExitCode.ShouldBe(4, result.ToString());
        result.StdErr.ShouldContain("can't update itself");
    }

    public void Dispose()
    {
        _a.Dispose();
        _b.Dispose();
    }

    [Fact]
    public async Task Diff_Should_ShowTextAndBinaryConflicts_AsAPatchGitApplies_AndItsResolveCommandWorks()
    {
        await CreateAndCloneAsync(("report.txt", "region,total\nnorth,1200\nsouth,980\neast,1430\n"), ("tool.bin", "MZ\0base"));
        _a.WriteFile("report.txt", "region,total\nnorth,1200\nsouth,1010\neast,1430\n");
        await File.WriteAllBytesAsync(Path.Combine(_a.Path, "tool.bin"), [0x4D, 0x5A, 0, 0xFF, 1, 2], TestContext.Current.CancellationToken);
        (await RunAsync(_a, "sync")).ExitCode.ShouldBe(0);
        _b.WriteFile("report.txt", "region,total\nnorth,1300\nsouth,999\neast,1430");
        _b.WriteFile("tool.bin", "MZ\0b's build");
        (await RunAsync(_b, "sync")).ExitCode.ShouldBe(3);

        CliResult diff = await RunAsync(_b, "diff");
        diff.ExitCode.ShouldBe(0, diff.ToString());
        diff.StdOut.ShouldContain("report.txt  modify/modify  local");
        diff.StdOut.ShouldContain("--- local/report.txt\n+++ remote/report.txt\n@@ ");
        diff.StdOut.ShouldContain("-south,999");
        diff.StdOut.ShouldContain("+south,1010");
        diff.StdOut.ShouldContain("\\ No newline at end of file");
        diff.StdOut.ShouldContain("Binary files differ: local");
        diff.StdOut.ShouldContain("Keep theirs:   mysync resolve tool.bin --keep remote");
        diff.StdOut.ShouldNotContain("\u001b"); // no colours without a terminal

        CliResult printed = await CliRawAsync(_b, "diff", "tool.bin", "--print", "remote");
        printed.ExitCode.ShouldBe(0, printed.ToString());
        _lastBytes.ShouldBe(await File.ReadAllBytesAsync(Path.Combine(_a.Path, "tool.bin"), TestContext.Current.CancellationToken));

        CliResult patch = await RunAsync(_b, "diff", "report.txt");
        if (GitIsAvailable())
        {
            string patchFile = Path.Combine(Path.GetTempPath(), $"mysync-{Guid.NewGuid():N}.patch");
            await File.WriteAllTextAsync(patchFile, patch.StdOut, TestContext.Current.CancellationToken);
            string copy = Path.Combine(Path.GetTempPath(), $"mysync-{Guid.NewGuid():N}");
            Directory.CreateDirectory(copy);
            File.Copy(Path.Combine(_b.Path, "report.txt"), Path.Combine(copy, "report.txt"));
            try
            {
                Git(copy, "apply", patchFile).ShouldBe(0);
                (await File.ReadAllTextAsync(Path.Combine(copy, "report.txt"), TestContext.Current.CancellationToken)).ShouldBe(_a.ReadText("report.txt"));
            }
            finally
            {
                File.Delete(patchFile);
                Directory.Delete(copy, recursive: true);
            }
        }

        CliResult json = await RunAsync(_b, "diff", "report.txt", "--json");
        json.ExitCode.ShouldBe(0, json.ToString());
        using var document = JsonDocument.Parse(json.StdOut);
        JsonElement item = document.RootElement.GetProperty("items").EnumerateArray().Single();
        item.GetProperty("kind").GetString().ShouldBe("modify/modify");
        JsonElement section = item.GetProperty("sections").EnumerateArray().Single();
        section.GetProperty("outcome").GetString().ShouldBe("text");
        section.GetProperty("hunks").GetArrayLength().ShouldBeGreaterThan(0);
        string keepRemote = item.GetProperty("resolve").GetProperty("keepRemote").GetString()!;
        keepRemote.ShouldBe("mysync resolve report.txt --keep remote");

        CliResult resolved = await RunAsync(_b, keepRemote.Split(' ')[1..]);
        resolved.ExitCode.ShouldBe(0, resolved.ToString());
        _b.ReadText("report.txt").ShouldBe(_a.ReadText("report.txt"));
        (await RunAsync(_b, "diff", "--stat")).StdOut.ShouldStartWith("tool.bin  binary");
    }

    [Theory]
    [InlineData("diff", "report.txt", "--stat")]
    [InlineData("diff", "--stat", "report.txt")]
    [InlineData("diff", "-U", "0", "report.txt", "notes.txt", "--stat")]
    public async Task DiffOptions_Should_ParseBeforeOrAfterThePaths(params string[] arguments)
    {
        await ConflictOnBAsync();

        CliResult result = await RunAsync(_b, arguments);

        result.ExitCode.ShouldBe(0, result.ToString());
        result.StdOut.ShouldStartWith("report.txt  +1 −1");
    }

    [Fact]
    public async Task Diff_Should_PrintFileContentLiterally_WhenItIsNotATerminal()
    {
        await CreateAndCloneAsync(("evil.txt", "safe\n"), ("notes.txt", "n"));
        _a.WriteFile("evil.txt", "[red]boom[/] \u001b[31mred\u001b[0m\n");
        (await RunAsync(_a, "sync")).ExitCode.ShouldBe(0);

        CliResult result = await RunAsync(_b, "diff", "evil.txt");

        result.ExitCode.ShouldBe(0, result.ToString());
        result.StdOut.ShouldContain("+[red]boom[/] \u001b[31mred\u001b[0m\n"); // byte-exact patch line, not interpreted
        result.StdOut.Split('\u001b').Length.ShouldBe(3); // the file's two ESC bytes, no styling of ours
        result.StdOut.ShouldNotContain("Keep yours"); // not a conflict: no resolve footer
    }

    private byte[] _lastBytes = [];

    private async Task<CliResult> CliRawAsync(TempShareFolder folder, params string[] arguments)
    {
        (CliResult result, byte[] bytes) = await CliProcess.RunForBytesAsync(folder.Path, Environment(), arguments);
        _lastBytes = bytes;
        return result;
    }

    private static bool GitIsAvailable()
    {
        try
        {
            return Git(Path.GetTempPath(), "--version") == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private static int Git(string directory, params string[] arguments)
    {
        System.Diagnostics.ProcessStartInfo start = new("git") { WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using System.Diagnostics.Process git = System.Diagnostics.Process.Start(start)!;
        git.StandardOutput.ReadToEnd();
        git.StandardError.ReadToEnd();
        git.WaitForExit();
        return git.ExitCode;
    }

    // a and b both edit report.txt; a syncs first, so b holds the conflict. notes.txt is not in conflict.
    private async Task ConflictOnBAsync()
    {
        await CreateAndCloneAsync(("report.txt", "base"), ("notes.txt", "n"));
        _a.WriteFile("report.txt", "a's edit");
        (await RunAsync(_a, "sync")).ExitCode.ShouldBe(0);
        _b.WriteFile("report.txt", "b's edit");
        (await RunAsync(_b, "sync")).ExitCode.ShouldBe(3);
    }

    private const int SyncThreshold = 1000;

    private async Task<string> CreateAndCloneAsync(params (string Path, string Content)[] files)
    {
        foreach ((string path, string content) in files)
        {
            _a.WriteFile(path, content);
        }

        (await InitAsync(_a)).ExitCode.ShouldBe(0);
        (await RunAsync(_a, "sync")).ExitCode.ShouldBe(0);
        string shareId = ShareIdOf(_a);
        (await RunAsync(_b, "clone", shareId, ".")).ExitCode.ShouldBe(0);
        return shareId;
    }

    [Fact]
    public async Task PublishPublicationsAndUnpublish_Should_Work_AndAnUnverifiedPublicationExitTen()
    {
        _ = _azure.PublishConnectionString; // skips (or fails in CI) without a publishing account
        _a.WriteFile("docs/readme.md", "# hi");
        (await InitAsync(_a)).ExitCode.ShouldBe(0);
        (await RunAsync(_a, "sync")).ExitCode.ShouldBe(0);
        Dictionary<string, string?> publishing = new()
        {
            ["MYSYNC_PUBLISH_CONNECTION_STRING"] = _azure.PublishConnectionString,
            ["MYSYNC_PUBLISH_BASE_URL"] = "https://mysyncpublish.invalid", // nothing answers there: verification fails
        };

        CliResult published = await RunAsync(_a, publishing, "publish", "--title", "Q3 reports", "--json");

        published.ExitCode.ShouldBe(10, published.ToString());
        using var publishJson = JsonDocument.Parse(published.StdOut);
        publishJson.RootElement.GetProperty("verified").GetBoolean().ShouldBeFalse();
        publishJson.RootElement.GetProperty("files").GetInt32().ShouldBe(1);
        publishJson.RootElement.GetProperty("exitCode").GetInt32().ShouldBe(10);
        string publishId = publishJson.RootElement.GetProperty("publishId").GetString()!;
        publishJson.RootElement.GetProperty("url").GetString().ShouldBe($"https://mysyncpublish.invalid/p/{publishId}/");
        publishJson.RootElement.GetProperty("shellCommand").GetString().ShouldBe($"curl -fsSL https://mysyncpublish.invalid/p/{publishId}/download.sh | sh");

        CliResult listed = await RunAsync(_a, "publications", "--json");
        listed.ExitCode.ShouldBe(0, listed.ToString());
        using var listJson = JsonDocument.Parse(listed.StdOut);
        JsonElement record = listJson.RootElement.GetProperty("publications").EnumerateArray().Single();
        record.GetProperty("id").GetString().ShouldBe(publishId);
        record.GetProperty("status").GetString().ShouldBe("published");
        record.GetProperty("title").GetString().ShouldBe("Q3 reports");

        CliResult human = await RunAsync(_a, publishing, "publish");
        human.ExitCode.ShouldBe(10, human.ToString());
        human.StdOut.ShouldContain("Published");
        human.StdErr.ShouldContain("couldn't be opened anonymously");
        human.StdErr.ShouldContain("MYSYNC_PUBLISH_BASE_URL");

        CliResult removed = await RunAsync(_a, publishing, "unpublish", publishId);
        removed.ExitCode.ShouldBe(0, removed.ToString());
        removed.StdOut.ShouldContain($"Unpublished {publishId}");

        CliResult gone = await RunAsync(_a, publishing, "unpublish", publishId);
        gone.ExitCode.ShouldBe(8, gone.ToString());

        foreach (CliResult result in (CliResult[])[published, listed, human, removed, gone])
        {
            (result.StdOut + result.StdErr).ShouldNotContain(_azure.AccountKey);
        }
    }

    [Fact]
    public async Task PublishingWithoutItsSettings_Should_ExitTwo_NamingTheVariable_AndDeleteShouldRefuse()
    {
        _ = _azure.PublishConnectionString; // skips (or fails in CI) without a publishing account
        _a.WriteFile("a.txt", "a");
        (await InitAsync(_a)).ExitCode.ShouldBe(0);
        (await RunAsync(_a, "sync")).ExitCode.ShouldBe(0);

        CliResult noBaseUrl = await RunAsync(_a, new Dictionary<string, string?> { ["MYSYNC_PUBLISH_CONNECTION_STRING"] = _azure.PublishConnectionString }, "publish");
        noBaseUrl.ExitCode.ShouldBe(2, noBaseUrl.ToString());
        noBaseUrl.StdErr.ShouldContain("MYSYNC_PUBLISH_BASE_URL");

        CliResult published = await RunAsync(_a, new Dictionary<string, string?>
        {
            ["MYSYNC_PUBLISH_CONNECTION_STRING"] = _azure.PublishConnectionString,
            ["MYSYNC_PUBLISH_BASE_URL"] = "https://mysyncpublish.invalid",
        }, "publish");
        published.ExitCode.ShouldBe(10, published.ToString());

        CliResult delete = await RunAsync(_a, "delete", "--yes");
        delete.ExitCode.ShouldBe(2, delete.ToString());
        delete.StdErr.ShouldContain("1 publication(s)");
        File.Exists(Path.Combine(_a.Path, StateFileNames.State)).ShouldBeTrue("nothing was deleted");
    }

    private Task<CliResult> RunAsync(TempShareFolder folder, params string[] arguments) =>
        RunAsync(folder, new Dictionary<string, string?>(), arguments);

    [Fact]
    public async Task Names_Should_CarryAShareFromCreateToCloneRenameAndDelete_AndThenBeFreeAgain()
    {
        _a.WriteFile("docs/readme.md", "# hi").WriteFile("notes.txt", "n");
        using TempShareFolder c = new();

        CliResult created = await RunAsync(_a, "init", "--name", "next-wave");
        string shareId = ShareIdOf(_a);
        created.ExitCode.ShouldBe(0, created.ToString());
        created.StdOut.ShouldContain($"Created share next-wave ({shareId}). Nothing is uploaded yet.");
        created.StdOut.ShouldContain("Share it with:  mysync clone next-wave");
        (await RunAsync(_a, "sync")).ExitCode.ShouldBe(0);

        CliResult listed = await RunAsync(_b, "shares");
        listed.ExitCode.ShouldBe(0, listed.ToString());
        listed.StdOut.ShouldContain("NAME");
        listed.StdOut.ShouldContain("SHARE ID");
        listed.StdOut.ShouldMatch($"next-wave +{shareId}");

        CliResult json = await RunAsync(_b, "shares", "--json");
        using (var document = JsonDocument.Parse(json.StdOut))
        {
            JsonElement share = document.RootElement.GetProperty("shares").EnumerateArray().Single();
            share.GetProperty("name").GetString().ShouldBe("next-wave");
            share.GetProperty("shareId").GetString().ShouldBe(shareId);
            share.TryGetProperty("createdUtc", out _).ShouldBeTrue();
            share.TryGetProperty("createdBy", out _).ShouldBeTrue();
            document.RootElement.GetProperty("warnings").GetArrayLength().ShouldBe(0);
            document.RootElement.GetProperty("exitCode").GetInt32().ShouldBe(0);
        }

        CliResult cloned = await RunAsync(_b, "clone", "next-wave", ".");
        cloned.ExitCode.ShouldBe(0, cloned.ToString());
        cloned.StdOut.ShouldContain($"Cloned share next-wave ({shareId})");
        _b.ReadText("docs/readme.md").ShouldBe("# hi");

        CliResult info = await RunAsync(c, "info", "next-wave");
        info.ExitCode.ShouldBe(0, info.ToString());
        info.StdOut.ShouldContain("next-wave");
        info.StdOut.ShouldContain(shareId);

        CliResult renamed = await RunAsync(_a, "rename", "renamed-wave");
        renamed.ExitCode.ShouldBe(0, renamed.ToString());
        (await RunAsync(c, "clone", "next-wave", ".")).ExitCode.ShouldBe(8);
        CliResult byNewName = await RunAsync(c, "clone", "renamed-wave", ".");
        byNewName.ExitCode.ShouldBe(0, byNewName.ToString());

        CliResult deleted = await RunAsync(c, "delete", "renamed-wave", "--yes");
        deleted.ExitCode.ShouldBe(0, deleted.ToString());
        deleted.StdOut.ShouldContain("Freed the name renamed-wave");
        (await RunAsync(_b, "shares")).StdOut.ShouldContain("No named shares yet. Name a share with: mysync rename <name>");

        using TempShareFolder again = new();
        again.WriteFile("new.txt", "new");
        (await RunAsync(again, "init", "--name", "next-wave")).ExitCode.ShouldBe(0);
        CliResult twice = await RunAsync(again, "init", "--name", "renamed-wave");
        twice.ExitCode.ShouldBe(4, twice.ToString());
        twice.StdErr.ShouldContain("already share");
    }

    [Fact]
    public async Task Init_WithoutAName_Should_NameTheShareAfterTheFolder_AndUploadNothing()
    {
        using TempShareFolder parent = new();
        string folder = Path.Combine(parent.Path, "Q3 Reports");
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "a.txt"), "a", TestContext.Current.CancellationToken);

        CliResult result = await CliProcess.RunAsync(folder, Environment(), "init");

        result.ExitCode.ShouldBe(0, result.ToString());
        result.StdOut.ShouldContain("Created share q3-reports (");
        result.StdOut.ShouldContain("Upload with:    mysync sync (1 file, 1 B)");
        File.Exists(Path.Combine(folder, StateFileNames.State)).ShouldBeTrue();
        (await RunAsync(_b, "shares")).StdOut.ShouldMatch("q3-reports +[0-9a-f-]{36}");
        (await CliProcess.RunAsync(folder, Environment(), "status")).StdOut.ShouldContain("a.txt");
    }

    [Fact]
    public async Task AFolderNameThatMakesNoShareName_Should_AskForOne_ExitTwo()
    {
        using TempShareFolder parent = new();
        string folder = Path.Combine(parent.Path, "x");
        Directory.CreateDirectory(folder);

        CliResult result = await CliProcess.RunAsync(folder, Environment(), "init");

        result.ExitCode.ShouldBe(2, result.ToString());
        result.StdErr.ShouldContain("mysync init --name <name>");
        File.Exists(Path.Combine(folder, StateFileNames.State)).ShouldBeFalse();
    }

    [Fact]
    public async Task ATakenName_Should_ExitFour_NamingTheShareThatHasIt()
    {
        _a.WriteFile("a.txt", "a");
        _b.WriteFile("b.txt", "b");
        (await RunAsync(_a, "init", "--name", "contested")).ExitCode.ShouldBe(0);

        CliResult taken = await RunAsync(_b, "init", "--name", "contested", "--json");

        taken.ExitCode.ShouldBe(4, taken.ToString());
        using var document = JsonDocument.Parse(taken.StdOut);
        document.RootElement.GetProperty("error").GetProperty("code").GetString().ShouldBe("Shares.NameTaken");
        document.RootElement.GetProperty("error").GetProperty("description").GetString()!.ShouldContain(ShareIdOf(_a));
        File.Exists(Path.Combine(_b.Path, StateFileNames.State)).ShouldBeFalse();
    }

    [Fact]
    public async Task AnUnfinishedShare_Should_ShowInShares_RefuseToClone_AndBeRemovableByName()
    {
        // What an interrupted create leaves: the name was claimed, the share never committed.
        var shareId = Guid.NewGuid();
        Azure.Storage.Blobs.BlobContainerClient container = new(_azure.ConnectionString, _container);
        await container.CreateIfNotExistsAsync(cancellationToken: TestContext.Current.CancellationToken);
        await container.GetBlobClient("aliases/half-made").UploadAsync(
            BinaryData.FromString("{}"),
            new Azure.Storage.Blobs.Models.BlobUploadOptions
            {
                Metadata = new Dictionary<string, string> { ["mysyncshareid"] = shareId.ToString(), ["mysynccreatedutc"] = "2026-11-19T08:00:00Z", ["mysynccreatedby"] = "me" },
            },
            TestContext.Current.CancellationToken);

        (await RunAsync(_a, "shares")).StdOut.ShouldMatch($"half-made +{shareId}");
        CliResult clone = await RunAsync(_b, "clone", "half-made", ".");
        clone.ExitCode.ShouldBe(8, clone.ToString());
        clone.StdErr.ShouldContain("was never finished");
        clone.StdErr.ShouldContain("mysync delete half-made --yes");

        CliResult deleted = await RunAsync(_a, "delete", "half-made", "--yes");

        deleted.ExitCode.ShouldBe(0, deleted.ToString());
        (await RunAsync(_a, "shares")).StdOut.ShouldContain("No named shares yet");
    }

    [Fact]
    public async Task Compression_Should_BeASettingOfTheShare_ShownSetAndReported()
    {
        string log = string.Concat(Enumerable.Range(0, 3000).Select(i => $"2026-11-22 INFO request {i} served\n"));
        _a.WriteFile("app.log", log);

        string name = "cli-logs-" + Guid.NewGuid().ToString("N")[..8];
        CliResult created = await RunAsync(_a, "init", "--name", name); // compressed by default
        created.ExitCode.ShouldBe(0, created.ToString());
        created.StdOut.ShouldContain("(compression on)");
        created.StdOut.ShouldNotContain("compression is off");
        created.StdErr.ShouldNotContain("--compress");
        CliResult firstSync = await RunAsync(_a, "sync");
        firstSync.ExitCode.ShouldBe(0, firstSync.ToString());
        firstSync.StdOut.ShouldMatch(@"↑ 1 file [0-9.]+ KB \(sent [0-9.]+ (KB|B)\)");

        CliResult shown = await RunAsync(_a, "compression");
        shown.StdOut.ShouldContain("Compression is on (gzip) for cli-logs-");
        shown.StdOut.ShouldNotContain("Turn it on");
        CliResult infoText = await RunAsync(_a, "info");
        infoText.StdOut.ShouldMatch(@"Compression\s+on \(gzip\)");
        infoText.StdOut.ShouldNotContain("Turn it on");
        using (var info = JsonDocument.Parse((await RunAsync(_a, "info", "--json")).StdOut))
        {
            info.RootElement.GetProperty("compression").GetString().ShouldBe("gzip");
        }

        _a.WriteFile("app.log", log + "more\n");
        CliResult synced = await RunAsync(_a, "sync", "--json");
        using (var json = JsonDocument.Parse(synced.StdOut))
        {
            JsonElement uploaded = json.RootElement.GetProperty("uploaded");
            uploaded.GetProperty("storedBytes").GetInt64().ShouldBeLessThan(uploaded.GetProperty("bytes").GetInt64());
        }

        CliResult off = await RunAsync(_a, "compression", "off", "--json");
        off.ExitCode.ShouldBe(0, off.ToString());
        using (var json = JsonDocument.Parse(off.StdOut))
        {
            json.RootElement.GetProperty("compression").GetString().ShouldBe("none");
            json.RootElement.GetProperty("changed").GetBoolean().ShouldBeTrue();
            json.RootElement.GetProperty("formatVersion").GetInt32().ShouldBe(3);
        }

        (await RunAsync(_a, "compression", "off")).StdOut.ShouldContain("already off");

        // Off: where the setting is shown, one hint on how to turn it on (never in --json).
        Lines((await RunAsync(_a, "compression")).StdOut).ShouldContain("Turn it on with: mysync compression on");
        Lines((await RunAsync(_a, "info")).StdOut).ShouldContain("Turn it on with: mysync compression on");
        (await RunAsync(_a, "info", "--json")).StdOut.ShouldNotContain("Turn it on");
        (await RunAsync(_a, "compression", "--json")).StdOut.ShouldNotContain("Turn it on");
        (await RunAsync(_b, "compression", "--share", name)).StdOut.ShouldContain($"Turn it on with: mysync compression on --share {name}");
        (await RunAsync(_b, "info", name)).StdOut.ShouldContain($"Turn it on with: mysync compression on --share {name}");
        (await RunAsync(_b, "compression", "on", "--share", ShareIdOf(_a))).StdOut.ShouldContain("Compression is on");
    }

    [Fact]
    public async Task InitWithTheDeprecatedCompress_Should_StillCompress_WithOneWarning_AndExitZero()
    {
        CliResult created = await InitAsync(_a, "--compress");
        CliResult json = await InitAsync(_b, "--compress", "--json");

        created.ExitCode.ShouldBe(0, created.ToString());
        created.StdErr.Split("--compress is no longer needed: new shares are compressed by default.").Length.ShouldBe(2, created.ToString());
        created.StdOut.ShouldContain("(compression on)");
        json.ExitCode.ShouldBe(0, json.ToString());
        json.StdErr.ShouldContain("--compress is no longer needed"); // init's --json has no warnings: stderr, as for people
        using var document = JsonDocument.Parse(json.StdOut);
        document.RootElement.GetProperty("compression").GetString().ShouldBe("gzip");
    }

    [Fact]
    public async Task InitWithNoCompress_Should_SaySo_AndMakeAnUncompressedShare()
    {
        CliResult created = await InitAsync(_a, "--no-compress");

        created.ExitCode.ShouldBe(0, created.ToString());
        created.StdOut.ShouldContain("Files are stored as they are (compression is off).");
        created.StdErr.ShouldNotContain("--compress");
        using var json = JsonDocument.Parse((await RunAsync(_a, "compression", "--json")).StdOut);
        json.RootElement.GetProperty("compression").GetString().ShouldBe("none");
        json.RootElement.GetProperty("formatVersion").GetInt32().ShouldBe(1);
    }

    [Fact]
    public async Task AStoredFileInAnEncodingThisMysyncDoesntKnow_Should_ExitEight_AndSayUpgrade()
    {
        _a.WriteFile("data.log", string.Concat(Enumerable.Repeat("line\n", 500)));
        (await RunAsync(_a, "init", "--name", "cli-enc-" + Guid.NewGuid().ToString("N")[..8])).ExitCode.ShouldBe(0);
        (await RunAsync(_a, "sync")).ExitCode.ShouldBe(0);
        Azure.Storage.Blobs.BlobContainerClient container = new(_azure.ConnectionString, _container);
        string blob = MySync.Domain.Storage.ShareLayout.For(MySync.Domain.Shares.ShareReference.Parse(ShareIdOf(_a)).Value.Id!)
            .ObjectBlob(ManifestBuilder.HashOf(string.Concat(Enumerable.Repeat("line\n", 500))));
        await container.GetBlobClient(blob).SetHttpHeadersAsync(
            new Azure.Storage.Blobs.Models.BlobHttpHeaders { ContentEncoding = "br", ContentType = "application/octet-stream" },
            cancellationToken: TestContext.Current.CancellationToken);

        CliResult printed = await RunAsync(_a, "diff", "data.log", "--print", "remote");

        printed.ExitCode.ShouldBe(8, printed.ToString());
        printed.StdErr.ShouldContain("Upgrade mysync");
    }

    private static string[] Lines(string text) => [.. text.Split('\n').Select(line => line.TrimEnd('\r'))];

    private Dictionary<string, string?> Environment() => new()
    {
        ["AZURE_STORAGE_CONNECTION_STRING"] = _azure.ConnectionString,
        ["MYSYNC_CONTAINER"] = _container,
    };

    /// <summary><c>mysync init</c> in <paramref name="folder"/> with a unique name, as a person would type one (the test folders' own names aren't share names).</summary>
    private Task<CliResult> InitAsync(TempShareFolder folder, params string[] arguments) =>
        RunAsync(folder, ["init", "--name", "cli-" + Guid.NewGuid().ToString("N")[..12], .. arguments]);

    /// <summary>Runs mysync in <paramref name="folder"/> against this test's container.</summary>
    private Task<CliResult> RunAsync(TempShareFolder folder, Dictionary<string, string?> overrides, params string[] arguments)
    {
        Dictionary<string, string?> environment = new()
        {
            ["AZURE_STORAGE_CONNECTION_STRING"] = _azure.ConnectionString,
            ["MYSYNC_CONTAINER"] = _container,
        };
        foreach ((string name, string? value) in overrides)
        {
            environment[name] = value;
        }

        return CliProcess.RunAsync(folder.Path, environment, arguments);
    }

    private static string ShareIdOf(TempShareFolder folder)
    {
        using var state = JsonDocument.Parse(folder.ReadText(StateFileNames.State));
        return state.RootElement.GetProperty("shareId").GetString()!;
    }
}
