using ConsoleAppFramework;
using MySync.Application.Shares.Init;
using MySync.Application.Shares.Preview;
using MySync.Cli.Rendering;
using MySync.Domain.Shares;
using SharedKernel;

namespace MySync.Cli.Commands;

/// <summary>
/// <c>mysync init [--name &lt;name&gt;] [--compress] [--force]</c> (CLAUDE.md §9): make this folder a
/// new, empty share, like <c>git init</c>. Nothing is uploaded: the first <c>mysync sync</c> does
/// that. A share is only ever created here (or by <c>push --create</c>), never by <c>sync</c>.
/// </summary>
internal sealed class InitCommands(CommandRunner runner)
{
    /// <summary>
    /// Make this folder a new, empty share, named after the folder unless --name is given. Nothing is
    /// uploaded: run 'mysync sync' next. Others then get it with 'mysync clone' and its name.
    /// </summary>
    /// <param name="name">The share's name (default: made from this folder's name): 3-40 letters a-z, digits and '-'.</param>
    /// <param name="compress">Store the share's files gzip-compressed (a setting of the share; see 'mysync compression').</param>
    /// <param name="force">Allow your home folder or a drive root.</param>
    /// <param name="cancellationToken">Ctrl+C.</param>
    [Command("init")]
    public Task<int> Init(string? name = null, bool compress = false, bool force = false, CancellationToken cancellationToken = default) =>
        runner.RunAsync(async () =>
        {
            ShareName? shareName = null;
            if (name is not null)
            {
                Result<ShareName> parsed = ShareName.Create(name);
                if (parsed.IsFailure)
                {
                    return runner.Fail(parsed.Error);
                }

                shareName = parsed.Value;
            }

            Result settings = runner.CheckStorage();
            if (settings.IsFailure)
            {
                return runner.Fail(settings.Error);
            }

            Result<InitShareResponse> created = await runner.SendAsync<InitShareCommand, InitShareResponse>(new InitShareCommand(shareName, compress, force), cancellationToken);
            if (created.IsFailure)
            {
                return runner.Fail(created.Error);
            }

            // What the first sync will upload (counts only, no hashing). Only a report: the share exists either way.
            Result<FolderPreview> folder = await runner.QueryAsync<PreviewFolderQuery, FolderPreview>(new PreviewFolderQuery(), cancellationToken);
            FolderPreview pending = folder.IsSuccess ? folder.Value : new FolderPreview(created.Value.ShareId, FirstUpload: true, Environment.CurrentDirectory, IsUnsafeRoot: false, 0, 0);
            if (runner.Options.Json)
            {
                return JsonOutput.Write(created.Value, pending);
            }

            SyncReportView.Render(created.Value, pending);
            return ExitCodes.Success;
        }, cancellationToken);
}
