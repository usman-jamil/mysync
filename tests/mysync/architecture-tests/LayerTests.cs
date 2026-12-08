using System.Reflection;
using NetArchTest.Rules;
using Shouldly;
using Xunit;
using TestResult = NetArchTest.Rules.TestResult;
using static MySync.ArchitectureTests.Assemblies;

namespace MySync.ArchitectureTests;

/// <summary>
/// The dependency rules from CLAUDE.md §3. If one of these fails, fix the design, not the test.
/// </summary>
public class LayerTests
{
    [Fact]
    public void SharedKernel_Should_NotDependOnAnyMySyncProject() =>
        ShouldNotDependOn(SharedKernelAssembly, DomainNamespace, ApplicationNamespace, InfrastructureNamespace, StorageNamespace, UpdatesNamespace, SiteAssetsNamespace, CliNamespace);

    [Fact]
    public void Domain_Should_DependOnlyOnSharedKernel() =>
        ShouldNotDependOn(DomainAssembly, ApplicationNamespace, InfrastructureNamespace, StorageNamespace, UpdatesNamespace, SiteAssetsNamespace, CliNamespace, AzurePackages, AwsPackages, SpectreConsolePackage, ConsoleAppFrameworkPackage);

    [Fact]
    public void Application_Should_NotDependOnOuterLayersOrPresentationPackages() =>
        ShouldNotDependOn(ApplicationAssembly, InfrastructureNamespace, StorageNamespace, UpdatesNamespace, SiteAssetsNamespace, CliNamespace, TuiNamespace, JsonContractNamespace, McpNamespace, McpPackage, AzurePackages, AwsPackages, SpectreConsolePackage, ConsoleAppFrameworkPackage, "System.Console");

    [Fact]
    public void TheTerminalInterface_Should_DependOnlyOnTheApplicationAndInward() =>
        ShouldNotDependOn(TuiAssembly, InfrastructureNamespace, StorageNamespace, UpdatesNamespace, SiteAssetsNamespace, CliNamespace, AzurePackages, AwsPackages, SpectreConsolePackage, ConsoleAppFrameworkPackage);

    [Fact]
    public void NoLibrary_Should_ReferenceTheTerminalInterface()
    {
        Assembly[] libraries = [SharedKernelAssembly, DomainAssembly, ApplicationAssembly, InfrastructureAssembly, StorageAzureAssembly, StorageS3Assembly, UpdatesGitHubAssembly, SiteAssetsAssembly, LocalSiteHostAssembly, JsonContractAssembly, McpAssembly];

        foreach (Assembly library in libraries)
        {
            library.GetReferencedAssemblies().Select(reference => reference.Name).ShouldNotContain(TuiAssembly.GetName().Name, library.GetName().Name);
        }
    }

    /// <summary>The web host (CLAUDE.md §10g): the Application and inward only; nothing of the TUI, the CLI or a provider.</summary>
    [Fact]
    public void TheWebHost_Should_DependOnlyOnTheApplicationAndInward() =>
        ShouldNotDependOn(LocalSiteHostAssembly, InfrastructureNamespace, StorageNamespace, UpdatesNamespace, SiteAssetsNamespace, CliNamespace, TuiNamespace, AzurePackages, AwsPackages, SpectreConsolePackage, ConsoleAppFrameworkPackage, "System.Console");

    /// <summary>The page's embedded build: the web host's interface and nothing else, not even ASP.NET Core itself.</summary>
    [Fact]
    public void TheWebPageAssets_Should_DependOnlyOnTheWebHostsInterface() =>
        ShouldNotDependOn(LocalSiteAssetsAssembly, InfrastructureNamespace, StorageNamespace, UpdatesNamespace, SiteAssetsNamespace, CliNamespace, TuiNamespace, AspNetCorePackages, AzurePackages, AwsPackages, SpectreConsolePackage, ConsoleAppFrameworkPackage, "MySync.LocalSiteHost.Hosting", "System.Console");

    /// <summary>Only the CLI (and the tests) reference the web host and its page.</summary>
    [Fact]
    public void NoOtherLibrary_Should_ReferenceTheWebPageAssets()
    {
        Assembly[] libraries = [SharedKernelAssembly, DomainAssembly, ApplicationAssembly, InfrastructureAssembly, StorageAzureAssembly, StorageS3Assembly, UpdatesGitHubAssembly, SiteAssetsAssembly, TuiAssembly, LocalSiteHostAssembly];

        foreach (Assembly library in libraries)
        {
            library.GetReferencedAssemblies().Select(reference => reference.Name).ShouldNotContain(LocalSiteAssetsAssembly.GetName().Name, library.GetName().Name);
        }
    }

    /// <summary>Only the web host references ASP.NET Core, and the TUI never references the web host.</summary>
    [Fact]
    public void OnlyTheWebHost_Should_ReferenceAspNetCore()
    {
        Assembly[] libraries = [SharedKernelAssembly, DomainAssembly, ApplicationAssembly, InfrastructureAssembly, StorageAzureAssembly, StorageS3Assembly, UpdatesGitHubAssembly, SiteAssetsAssembly, TuiAssembly, JsonContractAssembly, McpAssembly];

        foreach (Assembly library in libraries)
        {
            string[] references = [.. library.GetReferencedAssemblies().Select(reference => reference.Name ?? string.Empty)];
            references.ShouldNotContain(name => name.StartsWith(AspNetCorePackages, StringComparison.Ordinal), library.GetName().Name);
            references.ShouldNotContain(LocalSiteHostAssembly.GetName().Name, library.GetName().Name);
        }

        ShouldNotDependOn(ApplicationAssembly, AspNetCorePackages, LocalSiteHostNamespace);
        ShouldNotDependOn(TuiAssembly, AspNetCorePackages, LocalSiteHostNamespace);
    }

    /// <summary>The --json documents (CLAUDE.md §10 "Output"), shared by the CLI and the connector: building only, Application and inward.</summary>
    [Fact]
    public void TheJsonContract_Should_DependOnlyOnTheApplicationAndInward() =>
        ShouldNotDependOn(JsonContractAssembly, InfrastructureNamespace, StorageNamespace, UpdatesNamespace, SiteAssetsNamespace, CliNamespace, TuiNamespace, LocalSiteHostNamespace, McpNamespace, McpPackage, AspNetCorePackages, AzurePackages, AwsPackages, SpectreConsolePackage, ConsoleAppFrameworkPackage, "System.Console");

    /// <summary>The connector (CLAUDE.md §10h): the Application, the JSON contract and the MCP SDK; no provider, no other interface, never the console.</summary>
    [Fact]
    public void TheConnector_Should_DependOnlyOnTheApplicationAndTheJsonContract() =>
        ShouldNotDependOn(McpAssembly, InfrastructureNamespace, StorageNamespace, UpdatesNamespace, SiteAssetsNamespace, CliNamespace, TuiNamespace, LocalSiteHostNamespace, LocalSiteAssetsNamespace, AspNetCorePackages, AzurePackages, AwsPackages, SpectreConsolePackage, ConsoleAppFrameworkPackage, "System.Console");

    /// <summary>Only the connector references the MCP SDK, and no library references the connector (the CLI does, as composition root).</summary>
    [Fact]
    public void OnlyTheConnector_Should_ReferenceTheMcpSdk()
    {
        Assembly[] others = [SharedKernelAssembly, DomainAssembly, ApplicationAssembly, InfrastructureAssembly, StorageAzureAssembly, StorageS3Assembly, UpdatesGitHubAssembly, SiteAssetsAssembly, TuiAssembly, LocalSiteHostAssembly, LocalSiteAssetsAssembly, JsonContractAssembly, CliAssembly];

        foreach (Assembly library in others)
        {
            string[] references = [.. library.GetReferencedAssemblies().Select(reference => reference.Name ?? string.Empty)];
            references.ShouldNotContain(name => name.StartsWith(McpPackage, StringComparison.Ordinal), library.GetName().Name);
            if (library != CliAssembly)
            {
                references.ShouldNotContain(McpAssembly.GetName().Name, library.GetName().Name);
            }
        }
    }

    [Fact]
    public void TheInterfacesUpdateAndViews_Should_NotTouchTheTerminalOrTheRuntime()
    {
        foreach (string pure in new[] { "MySync.Tui.Update", "MySync.Tui.Views", "MySync.Tui.State", "MySync.Tui.Rendering" })
        {
            TestResult result = Types.InAssembly(TuiAssembly)
                .That().ResideInNamespace(pure)
                .ShouldNot()
                .HaveDependencyOnAny(TuiTerminalNamespace, TuiRuntimeNamespace, "System.Console", "System.IO.File")
                .GetResult();

            result.IsSuccessful.ShouldBeTrue($"{pure}: {Describe(result)}");
        }
    }

    [Fact]
    public void Infrastructure_Should_NotDependOnStorageProvidersOrTheCli() =>
        ShouldNotDependOn(InfrastructureAssembly, StorageNamespace, UpdatesNamespace, SiteAssetsNamespace, CliNamespace, AzurePackages, AwsPackages, SpectreConsolePackage, ConsoleAppFrameworkPackage);

    [Fact]
    public void StorageProviders_Should_NotDependOnInfrastructureOrTheCli()
    {
        ShouldNotDependOn(StorageAzureAssembly, InfrastructureNamespace, UpdatesNamespace, SiteAssetsNamespace, CliNamespace, SpectreConsolePackage, ConsoleAppFrameworkPackage);
        ShouldNotDependOn(StorageS3Assembly, InfrastructureNamespace, UpdatesNamespace, SiteAssetsNamespace, CliNamespace, SpectreConsolePackage, ConsoleAppFrameworkPackage);
    }

    [Fact]
    public void StorageProviders_Should_NeverReferenceEachOther()
    {
        ShouldNotDependOn(StorageAzureAssembly, StorageS3Namespace, AwsPackages);
        ShouldNotDependOn(StorageS3Assembly, StorageAzureNamespace, AzurePackages);
    }

    /// <summary>Only MySync.Storage.Azure references Azure.*, only MySync.Storage.S3 references AWSSDK.*: checked on the assembly references too, not only the types used.</summary>
    [Fact]
    public void EachCloudSdk_Should_BeReferencedByItsStorageProjectOnly()
    {
        Assembly[] libraries = [SharedKernelAssembly, DomainAssembly, ApplicationAssembly, InfrastructureAssembly, StorageAzureAssembly, StorageS3Assembly, UpdatesGitHubAssembly, SiteAssetsAssembly, TuiAssembly, LocalSiteHostAssembly, LocalSiteAssetsAssembly, JsonContractAssembly, McpAssembly, CliAssembly];

        foreach (Assembly library in libraries)
        {
            string[] references = [.. library.GetReferencedAssemblies().Select(reference => reference.Name ?? string.Empty)];
            if (library != StorageAzureAssembly)
            {
                references.ShouldNotContain(name => name.StartsWith("Azure.", StringComparison.Ordinal), library.GetName().Name);
            }

            if (library != StorageS3Assembly)
            {
                references.ShouldNotContain(name => name.StartsWith("AWSSDK", StringComparison.Ordinal), library.GetName().Name);
            }
        }
    }

    [Fact]
    public void TheGitHubReleaseSource_Should_DependOnlyOnTheApplication() =>
        ShouldNotDependOn(UpdatesGitHubAssembly, InfrastructureNamespace, StorageNamespace, SiteAssetsNamespace, CliNamespace, AzurePackages, AwsPackages, SpectreConsolePackage, ConsoleAppFrameworkPackage);

    [Fact]
    public void TheSiteAssets_Should_DependOnlyOnTheApplication() =>
        ShouldNotDependOn(SiteAssetsAssembly, InfrastructureNamespace, StorageNamespace, UpdatesNamespace, CliNamespace, AzurePackages, AwsPackages, SpectreConsolePackage, ConsoleAppFrameworkPackage);

    [Fact]
    public void Handlers_Should_BeInternalAndSealed()
    {
        TestResult result = Types.InAssembly(ApplicationAssembly)
            .That().HaveNameEndingWith("Handler", StringComparison.Ordinal)
            .And().AreClasses()
            .And().DoNotResideInNamespace("MySync.Application.Abstractions")
            .Should().NotBePublic()
            .And().BeSealed()
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(Describe(result));
    }

    private static void ShouldNotDependOn(Assembly assembly, params string[] forbidden)
    {
        TestResult result = Types.InAssembly(assembly)
            .ShouldNot()
            .HaveDependencyOnAny(forbidden)
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(Describe(result));
    }

    private static string Describe(TestResult result) =>
        "Offending types: " + string.Join(", ", result.FailingTypeNames ?? []);
}
