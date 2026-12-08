using System.Reflection;
using MySync.Application.Abstractions.Messaging;
using MySync.Domain.State;
using SharedKernel;

namespace MySync.ArchitectureTests;

internal static class Assemblies
{
    public static readonly Assembly SharedKernelAssembly = typeof(Result).Assembly;
    public static readonly Assembly DomainAssembly = typeof(StateFileNames).Assembly;
    public static readonly Assembly ApplicationAssembly = typeof(ICommand).Assembly;
    public static readonly Assembly InfrastructureAssembly = typeof(MySync.Infrastructure.DependencyInjection).Assembly;
    public static readonly Assembly UpdatesGitHubAssembly = typeof(MySync.Updates.GitHub.DependencyInjection).Assembly;
    public static readonly Assembly SiteAssetsAssembly = typeof(MySync.SiteAssets.DependencyInjection).Assembly;
    public static readonly Assembly StorageAzureAssembly = typeof(MySync.Storage.Azure.AzureStorageOptions).Assembly;
    public static readonly Assembly StorageS3Assembly = typeof(MySync.Storage.S3.S3StorageOptions).Assembly;
    public static readonly Assembly TuiAssembly = typeof(MySync.Tui.Runtime.TuiRuntime).Assembly;
    public static readonly Assembly LocalSiteHostAssembly = typeof(MySync.LocalSiteHost.Hosting.LocalSiteServer).Assembly;
    public static readonly Assembly LocalSiteAssetsAssembly = typeof(MySync.LocalSiteAssets.DependencyInjection).Assembly;
    public static readonly Assembly JsonContractAssembly = typeof(MySync.JsonContract.JsonDocuments).Assembly;
    public static readonly Assembly McpAssembly = typeof(MySync.Mcp.McpConnector).Assembly;
    public static readonly Assembly CliAssembly = Assembly.Load("mysync"); // every CLI type is internal; the assembly is named after the executable

    public const string SharedKernelNamespace = "SharedKernel";
    public const string DomainNamespace = "MySync.Domain";
    public const string ApplicationNamespace = "MySync.Application";
    public const string InfrastructureNamespace = "MySync.Infrastructure";
    public const string StorageNamespace = "MySync.Storage";
    public const string StorageAzureNamespace = "MySync.Storage.Azure";
    public const string StorageS3Namespace = "MySync.Storage.S3";
    public const string UpdatesNamespace = "MySync.Updates";
    public const string SiteAssetsNamespace = "MySync.SiteAssets";
    public const string CliNamespace = "MySync.Cli";
    public const string TuiNamespace = "MySync.Tui";
    public const string TuiTerminalNamespace = "MySync.Tui.Terminal";
    public const string TuiRuntimeNamespace = "MySync.Tui.Runtime";
    public const string LocalSiteHostNamespace = "MySync.LocalSiteHost";
    public const string LocalSiteAssetsNamespace = "MySync.LocalSiteAssets";
    public const string AspNetCorePackages = "Microsoft.AspNetCore";
    public const string JsonContractNamespace = "MySync.JsonContract";
    public const string McpNamespace = "MySync.Mcp";
    public const string McpPackage = "ModelContextProtocol";

    public const string AzurePackages = "Azure";
    public const string AwsPackages = "Amazon";
    public const string SpectreConsolePackage = "Spectre.Console";
    public const string ConsoleAppFrameworkPackage = "ConsoleAppFramework";
}
