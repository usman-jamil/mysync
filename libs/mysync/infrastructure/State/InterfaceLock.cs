using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using MySync.Application.Abstractions.State;
using MySync.Domain.Paths;
using MySync.Domain.Session;
using MySync.Domain.State;
using MySync.Infrastructure.FileSystem;
using SharedKernel;

namespace MySync.Infrastructure.State;

/// <summary>
/// <c>.mysynctool.ui</c> held exclusively (as <see cref="FolderLock"/> holds <c>.mysynctool.lock</c>),
/// with three lines inside: the process ID, the interface (<c>tui</c> or <c>web</c>) and, once
/// <c>mysync web</c> listens, its port. Never the web token. The operating system releases the file
/// when the process ends, so a file left by a crash is simply taken over. Deleted again on release.
/// </summary>
internal sealed partial class InterfaceLock(ShareRoot root) : IInterfaceLock
{
    public async Task<Result<IHeldInterfaceLock>> AcquireAsync(InterfaceKind kind, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string path = root.Combine(StateFileNames.InterfaceLock);

#pragma warning disable CA2000 // Ownership passes to the caller, who disposes the held lock to release it.
        FileStream? handle = null;
        try
        {
            handle = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            Held held = new(handle, path, kind);
            await held.WriteAsync(port: null, cancellationToken);
            handle = null;
            return Result.Success<IHeldInterfaceLock>(held);
#pragma warning restore CA2000
        }
        catch (Exception exception) when (exception is DirectoryNotFoundException or UnauthorizedAccessException)
        {
            return Result.Failure<IHeldInterfaceLock>(LocalFileErrors.WriteFailed(StateFileNames.InterfaceLock, exception.Message));
        }
        catch (IOException)
        {
            (string? holder, int? pid, int? port) = ReadHolder(path);
            return Result.Failure<IHeldInterfaceLock>(TuiErrors.AlreadyRunning(holder, pid, port));
        }
        finally
        {
            if (handle is not null)
            {
                await handle.DisposeAsync();
            }
        }
    }

    internal static string Name(InterfaceKind kind) => kind == InterfaceKind.Web ? "web" : "tui";

    /// <summary>The lines as written: process ID, interface, port. A file of an older mysync holds the ID alone.</summary>
    internal static (string? Holder, int? ProcessId, int? Port) Parse(string text)
    {
        string[] lines = text.Split('\n', StringSplitOptions.TrimEntries);
        int? pid = lines.Length > 0 && int.TryParse(lines[0], NumberStyles.None, CultureInfo.InvariantCulture, out int p) ? p : null;
        string? holder = lines.Length > 1 && lines[1] is "tui" or "web" ? lines[1] : null;
        int? port = lines.Length > 2 && int.TryParse(lines[2], NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n is > 0 and <= 65535 ? n : null;
        return (holder, pid, port);
    }

    // Best effort. .NET's own lock on Linux and macOS (flock, advisory) refuses a FileStream even for
    // reading, so the file is read there with plain open/read, which flock doesn't stop. Windows
    // locks the file against reads too: no details there.
    private static (string? Holder, int? ProcessId, int? Port) ReadHolder(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return (null, null, null);
        }

        try
        {
            int fd = NativeMethods.Open(path, 0 /* O_RDONLY, the same on Linux and macOS */);
            if (fd < 0)
            {
                return (null, null, null);
            }

            try
            {
                byte[] buffer = new byte[64];
                nint read = NativeMethods.Read(fd, buffer, buffer.Length);
                return read > 0 ? Parse(Encoding.ASCII.GetString(buffer, 0, (int)read)) : (null, null, null);
            }
            finally
            {
                _ = NativeMethods.Close(fd);
            }
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            return (null, null, null);
        }
    }

    private static partial class NativeMethods
    {
        [LibraryImport("libc", EntryPoint = "open", StringMarshalling = StringMarshalling.Utf8)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static partial int Open(string path, int flags);

        [LibraryImport("libc", EntryPoint = "read")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static partial nint Read(int fd, [Out] byte[] buffer, nint count);

        [LibraryImport("libc", EntryPoint = "close")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static partial int Close(int fd);
    }

    private sealed class Held(FileStream handle, string path, InterfaceKind kind) : IHeldInterfaceLock
    {
        public Task RecordPortAsync(int port, CancellationToken cancellationToken) => WriteAsync(port, cancellationToken);

        public async Task WriteAsync(int? port, CancellationToken cancellationToken)
        {
            string text = string.Create(CultureInfo.InvariantCulture, $"{Environment.ProcessId}\n{Name(kind)}\n{port}\n");
            handle.SetLength(0);
            handle.Position = 0;
            await handle.WriteAsync(Encoding.ASCII.GetBytes(text), cancellationToken);
            await handle.FlushAsync(cancellationToken);
        }

        public async ValueTask DisposeAsync()
        {
            await handle.DisposeAsync();
            try
            {
                File.Delete(path);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Taken by another interface meanwhile: theirs now.
            }
        }
    }
}
