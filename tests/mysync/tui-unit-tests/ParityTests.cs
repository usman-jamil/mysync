using System.Reflection;
using MySync.Application.Session;
using Shouldly;
using Xunit;

namespace MySync.Tui.UnitTests;

/// <summary>
/// The parity rule (CLAUDE.md §10d, §17): every member of <see cref="IFolderSession"/> is used by a key
/// or screen of the TUI. Its twin in the web host's tests does the same for the page.
/// </summary>
public sealed class ParityTests
{
    [Fact]
    public void EverySessionMember_Should_HaveAKeyOrScreen()
    {
        string[] members =
        [
            .. typeof(IFolderSession).GetMembers(BindingFlags.Public | BindingFlags.Instance)
                .Where(member => member is PropertyInfo || member is MethodInfo { IsSpecialName: false })
                .Select(member => member.Name)
                .Distinct(StringComparer.Ordinal),
        ];

        members.Except(TuiParity.Keys.Keys).ShouldBeEmpty("a session member the TUI doesn't use: add it to the TUI and to TuiParity");
        TuiParity.Keys.Keys.Except(members).ShouldBeEmpty("TuiParity names a member the session doesn't have");
        TuiParity.Keys.Values.ShouldAllBe(where => !string.IsNullOrWhiteSpace(where));
    }
}
