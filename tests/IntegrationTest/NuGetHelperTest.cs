// Copyright (c) 2022-2025 Weihan Li. All rights reserved.
// Licensed under the Apache license version 2.0 http://www.apache.org/licenses/LICENSE-2.0

using Microsoft.Extensions.Logging.Abstractions;
using NuGet.Versioning;
using ReferenceResolver;
using System.Xml.Linq;

namespace IntegrationTest;

public class NuGetHelperTest
{
    private static readonly NuGetHelper NuGetHelper = new(NullLoggerFactory.Instance);

    [Theory]
    [InlineData("Microsoft.NETCore.App.Ref")]
    public async Task GetPackageVersions(string packageId)
    {
        var versions = await NuGetHelper.GetPackageVersions(packageId, cancellationToken: TestContext.Current.CancellationToken).ToArrayAsync(TestContext.Current.CancellationToken);
        Assert.NotNull(versions);
        Assert.DoesNotContain(versions, v => v.Version.OriginalVersion?.Contains("preview") == true);
    }

    [Theory]
    [InlineData("Microsoft.NETCore.App.Ref")]
    public async Task GetPackageVersionsIncludePreview(string packageId)
    {
        var versions = await NuGetHelper.GetPackageVersions(packageId, true, cancellationToken: TestContext.Current.CancellationToken).ToArrayAsync(TestContext.Current.CancellationToken);
        Assert.NotNull(versions);
        Assert.NotEmpty(versions);
        Assert.Contains(versions, v => v.Version.OriginalVersion?.Contains("preview") == true);
        var maxVersion = versions.MaxBy(x => x.Version);
        Assert.NotNull(maxVersion.Source);
    }

    [Theory]
    [InlineData("WeihanLi.Npoi")]
    public async Task ResolvePackageReference(string packageId)
    {
        var references = await NuGetHelper.ResolvePackageReferences(
            ExecOptions.DefaultTargetFramework, packageId, null, true, cancellationToken: TestContext.Current.CancellationToken
            );
        Assert.NotEmpty(references);
        Assert.True(references.Length > 3);
    }

    [Fact]
    public async Task ConcurrentPackageDownloadsWaitForExtraction()
    {
        const string packageId = "Serilog.Sinks.Console";
        var version = new NuGetVersion("4.1.0");
        var testDirectory = Path.Combine(Path.GetTempPath(), "nuget-helper-tests", Guid.NewGuid().ToString("N"));
        var packagesDirectory = Path.Combine(testDirectory, "packages");
        Directory.CreateDirectory(testDirectory);

        var previousConfigPath = Environment.GetEnvironmentVariable(NuGetHelper.NuGetConfigEnvName);
        try
        {
            var configPath = Path.Combine(testDirectory, "nuget.config");
            new XDocument(
                new XElement("configuration",
                    new XElement("config",
                        new XElement("add", new XAttribute("key", "globalPackagesFolder"), new XAttribute("value", packagesDirectory))),
                    new XElement("packageSources",
                        new XElement("clear"),
                        new XElement("add", new XAttribute("key", "nuget.org"), new XAttribute("value", "https://api.nuget.org/v3/index.json")))))
                .Save(configPath);

            Environment.SetEnvironmentVariable(NuGetHelper.NuGetConfigEnvName, configPath);
            using var helper = new NuGetHelper(NullLoggerFactory.Instance);
            var results = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ =>
                helper.DownloadPackage(packageId, version, cancellationToken: TestContext.Current.CancellationToken)));

            var packageDirectory = Assert.IsType<string>(results[0]);
            Assert.All(results, result => Assert.Equal(packageDirectory, result));
            Assert.Contains(Directory.GetFiles(packageDirectory, "*.dll", SearchOption.AllDirectories),
                path => Path.GetFileName(path).Equals("Serilog.Sinks.Console.dll", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Environment.SetEnvironmentVariable(NuGetHelper.NuGetConfigEnvName, previousConfigPath);
            Directory.Delete(testDirectory, true);
        }
    }

    [Fact]
    public async Task GetPackages()
    {
        var prefix = "WeihanLi";
        var packages = await NuGetHelper.GetPackages(prefix, cancellationToken: TestContext.Current.CancellationToken)
            .ToArrayAsync(TestContext.Current.CancellationToken);
        Assert.NotEmpty(packages);
        Assert.Contains("WeihanLi.Common", packages.SelectMany(p => p.Packages));
    }

    [Fact]
    public async Task SearchPackages()
    {
        var prefix = "WeihanLi";
        var result = await NuGetHelper.SearchPackages(prefix, cancellationToken: TestContext.Current.CancellationToken)
           .ToArrayAsync(TestContext.Current.CancellationToken);
        Assert.NotEmpty(result);
        var packages = result.SelectMany(x => x.SearchResult).ToArray();
        Assert.Contains("WeihanLi.Common", packages.Select(x => x.Identity.Id), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetLatestVersion()
    {
        var packageId = "WeihanLi.Common";
        var result = await NuGetHelper.GetLatestPackageVersion(packageId, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(result);
        Assert.True(result >= new NuGetVersion("1.0.72"));
    }

    [Fact]
    public async Task GetVersions()
    {
        var packageId = "WeihanLi.Common";
        var result = await NuGetHelper.GetPackageVersions(packageId, cancellationToken: TestContext.Current.CancellationToken)
            .ToArrayAsync(TestContext.Current.CancellationToken);
        Assert.NotNull(result);
        Assert.NotEmpty(result);
        Assert.Contains(result, v => v.Version is { Major: 1, Minor: 0, Patch: 72 });
    }

    [Fact]
    public void GetSources()
    {
        var sources = NuGetHelper.GetSources();
        Assert.NotNull(sources);
        Assert.NotEmpty(sources);
    }

    [Theory]
    [InlineData("WeihanLi.Common")]
    public void GetSourcesWithPackageId(string packageId)
    {
        var sources = NuGetHelper.GetSources(packageId);
        Assert.NotNull(sources);
        Assert.NotEmpty(sources);
    }

    [Fact]
    public void SpecificNuGetConfig()
    {
        var defaultNuGetConfigPath = "./Assets/nuget.config";
        Environment.SetEnvironmentVariable(NuGetHelper.NuGetConfigEnvName, defaultNuGetConfigPath);
        var helper = new NuGetHelper(NullLoggerFactory.Instance);
        Assert.NotEmpty(helper.GetSources());
    }
}
