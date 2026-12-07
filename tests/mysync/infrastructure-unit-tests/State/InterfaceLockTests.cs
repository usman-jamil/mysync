using System.Globalization;
using MySync.Application.Abstractions.State;
using MySync.Domain.State;
using MySync.Infrastructure.FileSystem;
using MySync.Infrastructure.State;
using MySync.Testing;
using SharedKernel;
using Shouldly;
using Xunit;

namespace MySync.Infrastructure.UnitTests.State;

/// <summary><c>.mysynctool.ui</c> (CLAUDE.md §10d, §10g): one interface per folder, tui or web.</summary>
public sealed class InterfaceLockTests : IDisposable
{
    private readonly TempShareFolder _temp = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ASecondInterface_Should_BeToldWhichOneRuns_WithItsProcessAndPort()
    {
        InterfaceLock first = new(new ShareRoot(_temp.Path));
        InterfaceLock second = new(new ShareRoot(_temp.Path));

        Result<IHeldInterfaceLock> held = await first.AcquireAsync(InterfaceKind.Web, Ct);
        held.IsSuccess.ShouldBeTrue();
        await held.Value.RecordPortAsync(54321, Ct);

        Result<IHeldInterfaceLock> refused = await second.AcquireAsync(InterfaceKind.Tui, Ct);

        refused.Error.Code.ShouldBe("Tui.AlreadyRunning");
        if (!OperatingSystem.IsWindows())
        {
            // Windows locks the file against reads too: there the message names nobody.
            refused.Error.Description.ShouldStartWith(string.Create(
                CultureInfo.InvariantCulture,
                $"mysync web is already running in this folder (process {Environment.ProcessId}, port 54321)."));
        }

        await held.Value.DisposeAsync();
        Result<IHeldInterfaceLock> again = await second.AcquireAsync(InterfaceKind.Tui, Ct);
        again.IsSuccess.ShouldBeTrue();
        await again.Value.DisposeAsync();
    }

    [Fact]
    public async Task ThePort_Should_BeRewritten_AndTheFileGoOnRelease()
    {
        InterfaceLock interfaceLock = new(new ShareRoot(_temp.Path));
        Result<IHeldInterfaceLock> held = await interfaceLock.AcquireAsync(InterfaceKind.Web, Ct);
        await held.Value.RecordPortAsync(2000, Ct);
        await held.Value.RecordPortAsync(40000, Ct); // rewritten, never appended

        Result<IHeldInterfaceLock> refused = await new InterfaceLock(new ShareRoot(_temp.Path)).AcquireAsync(InterfaceKind.Web, Ct);
        await held.Value.DisposeAsync();

        if (!OperatingSystem.IsWindows())
        {
            refused.Error.Description.ShouldContain("port 40000)");
        }

        _temp.Exists(StateFileNames.InterfaceLock).ShouldBeFalse();
    }

    [Fact]
    public async Task AFileLeftByACrash_Should_BeTakenOver()
    {
        await File.WriteAllTextAsync(Path.Combine(_temp.Path, StateFileNames.InterfaceLock), "99999\nweb\n5000\n", Ct);
        InterfaceLock interfaceLock = new(new ShareRoot(_temp.Path));

        Result<IHeldInterfaceLock> held = await interfaceLock.AcquireAsync(InterfaceKind.Tui, Ct);

        held.IsSuccess.ShouldBeTrue();
        await held.Value.DisposeAsync();
    }

    [Theory]
    [InlineData("4242\nweb\n54321\n", "web", 4242, 54321)]
    [InlineData("4242\ntui\n\n", "tui", 4242, null)]
    [InlineData("4242", null, 4242, null)] // an older mysync wrote the ID alone
    [InlineData("", null, null, null)]
    [InlineData("x\nshell\n99999\n", null, null, null)]
    public void Parse_Should_ReadWhatItCan(string text, string? holder, int? pid, int? port) =>
        InterfaceLock.Parse(text).ShouldBe((holder, pid, port));

    public void Dispose() => _temp.Dispose();
}
