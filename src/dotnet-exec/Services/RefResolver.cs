// Copyright (c) 2022-2025 Weihan Li. All rights reserved.
// Licensed under the Apache license version 2.0 http://www.apache.org/licenses/LICENSE-2.0

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using NuGet.Frameworks;
using ReferenceResolver;
using System.Collections.Concurrent;
using System.Reflection;

namespace Exec.Services;

public sealed class RefResolver(INuGetHelper nugetHelper, IReferenceResolverFactory referenceResolverFactory)
    : IRefResolver
{
    // for unit test only
    internal static IRefResolver InstanceForTest =>
        new RefResolver(new NuGetHelper(NullLoggerFactory.Instance), new ReferenceResolverFactory(DependencyResolver.Current));
    // for unit test only — returns an instance with caching disabled (simulates pre-optimisation baseline)
    internal static IRefResolver UncachedInstanceForTest =>
        new RefResolver(new NuGetHelper(NullLoggerFactory.Instance), new ReferenceResolverFactory(DependencyResolver.Current)) { DisableCache = true };
    // for unit test only
    public bool DisableCache { get; set; }

    private readonly FrameworkReferenceResolver _frameworkReferenceResolver = new();
    private readonly ConcurrentDictionary<string, object> _cache = new();

    public Task<string[]> ResolveReferences(ExecOptions options, bool compilation)
    {
        var cacheKey = $"{nameof(ResolveReferences)}_{compilation}";
        return GetOrSetCache(cacheKey, ResolveReferencesInternal, options.DisableCache);

        async Task<string[]> ResolveReferencesInternal()
        {
            var frameworkReferencesTask = ResolveFrameworkReferences(options, compilation);
            var additionalReferencesTask =
                ResolveAdditionalReferences(options.TargetFramework, options.References, options.CancellationToken);
            var references = await Task.WhenAll(frameworkReferencesTask, additionalReferencesTask);
            return references.Flatten().ToArray();
        }
    }

    public Task<MetadataReference[]> ResolveMetadataReferences(ExecOptions options, bool compilation)
    {
        var cacheKey = $"{nameof(ResolveMetadataReferences)}_{compilation}";
        return GetOrSetCache(cacheKey, ResolveMetadataReferencesInternal, options.DisableCache);

        async Task<MetadataReference[]> ResolveMetadataReferencesInternal()
        {
            var references = await ResolveReferences(options, compilation);
            return references.Select(l =>
            {
                try
                {
                    // load managed assembly only
                    _ = AssemblyName.GetAssemblyName(l);
                    return (MetadataReference)MetadataReference.CreateFromFile(l, MetadataReferenceProperties.Assembly);
                }
                catch
                {
                    return null;
                }
            }).WhereNotNull().ToArray();
        }
    }

    public async Task<IEnumerable<string>> ResolveAnalyzers(ExecOptions options)
    {
        var frameworkAnalyzersTask = ResolveFrameworkAnalyzers(options);
        var additionalAnalyzersTask = ResolveAdditionalAnalyzer(options.TargetFramework, options.References, options.CancellationToken);
        var references = await Task.WhenAll(frameworkAnalyzersTask, additionalAnalyzersTask);
        return references.Flatten();
    }

    public async Task<IEnumerable<AnalyzerReference>> ResolveAnalyzerReferences(ExecOptions options)
    {
        var analyzers = await ResolveAnalyzers(options);
        return analyzers.Select(x => new AnalyzerFileReference(x, CustomLoadContext.Current.Value ?? AnalyzerAssemblyLoader.Instance));
    }

    private async Task<string[]> ResolveFrameworkReferences(ExecOptions options, bool compilation)
    {
        var frameworks = Helper.GetDependencyFrameworks(options);
        var referenceFrameworks = options.References
            .Select(r => r.StartsWith("framework:", StringComparison.OrdinalIgnoreCase) ? r["framework:".Length..].Trim() : null)
            .WhereNotNull();
        var frameworkReferences = await frameworks.Union(referenceFrameworks)
            .Select(async framework =>
            {
                if (compilation)
                {
                    var references =
                        await FrameworkReferenceResolver.ResolveForCompile(framework, options.TargetFramework)
                            .ContinueWith(r => r.Result.ToArray());
                    if (references.HasValue()) return references;

                    if (options.UseRefAssembliesForCompile)
                    {
                        var packageId = FrameworkReferenceResolver.GetReferencePackageName(framework);
                        var nugetFramework = NuGetFramework.Parse(options.TargetFramework);
                        var version = await nugetHelper.GetPackageVersions(packageId, true, true, x => x.Major == nugetFramework.Version.Major
                            && x.Minor == nugetFramework.Version.Minor, null, options.CancellationToken)
                            .OrderByDescending(x => x.Version)
                            .FirstOrDefaultAsync(options.CancellationToken);
                        return await nugetHelper.ResolvePackageReferences(options.TargetFramework, packageId, version.Version,
                            true,
                            options.CancellationToken);
                    }
                }

                var runtimeReferences = await _frameworkReferenceResolver.Resolve(framework, options.TargetFramework, options.CancellationToken)
                    .ContinueWith(r => r.Result.ToArray());
                if (runtimeReferences.IsNullOrEmpty())
                {
                    // fallback to nuget package
                    var packageId = FrameworkReferenceResolver.GetRuntimePackageName(framework);
                    var nugetFramework = NuGetFramework.Parse(options.TargetFramework);
                    var version = await nugetHelper.GetPackageVersions(packageId, true, true, x => x.Major == nugetFramework.Version.Major
                        && x.Minor == nugetFramework.Version.Minor, null, options.CancellationToken)
                        .OrderByDescending(x => x.Version)
                        .FirstOrDefaultAsync(options.CancellationToken);
                    return await nugetHelper.ResolvePackageReferences(options.TargetFramework, packageId, version.Version,
                        true,
                        options.CancellationToken);
                }
                return runtimeReferences;
            })
            .WhenAll();
        if (options.IncludeWideReferences)
        {
            return frameworkReferences.Append(
                [
                    typeof(Newtonsoft.Json.JsonConvert).Assembly.Location,
                    typeof(DependencyResolver).Assembly.Location,
                    typeof(WeihanLi.Common.Helpers.DotNetPackageBuildProcess).Assembly.Location,
                ])
                .SelectMany(x => x)
                .Distinct()
                .ToArray();
        }
        return frameworkReferences.Flatten().Distinct().ToArray();
    }

    private async Task<string[]> ResolveAdditionalReferences(string targetFramework, ICollection<string>? references,
        CancellationToken cancellationToken)
    {
        if (references.IsNullOrEmpty())
        {
            return [];
        }
        // non-framework references
        var result = await references
            .Where(x => !x.StartsWith("framework:", StringComparison.OrdinalIgnoreCase))
            .Select(reference => referenceResolverFactory.ResolveReferences(reference, targetFramework, cancellationToken))
            .WhenAll();
        // Independently resolved packages can bring different versions of the same dependency.
        // Give Roslyn and the runtime the same version so extension method receivers match.
        return result.Flatten().Distinct()
            .GroupBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .SelectMany(ResolveConflicts)
            .ToArray();
    }

    private static IEnumerable<string> ResolveConflicts(IGrouping<string?, string> paths)
    {
        if (paths.Count() == 1) return paths;

        var assemblies = new Dictionary<string, (Version? Version, string Path)>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            AssemblyName name;
            try
            {
                name = AssemblyName.GetAssemblyName(path);
            }
            catch (BadImageFormatException)
            {
                // Native libraries are not assembly references.
                return paths;
            }

            var version = name.Version;
            name.Version = null;
            if (!assemblies.TryGetValue(name.FullName, out var current) || version > current.Version)
            {
                assemblies[name.FullName] = (version, path);
            }
        }
        return assemblies.Values.Select(x => x.Path);
    }

    private async Task<IEnumerable<string>> ResolveFrameworkAnalyzers(ExecOptions options)
    {
        var frameworks = Helper.GetDependencyFrameworks(options);
        var referenceFrameworks = options.References
            .Select(r => r.StartsWith("framework:", StringComparison.OrdinalIgnoreCase) ? r["framework:".Length..].Trim() : null)
            .WhereNotNull();
        var frameworkReferences = await frameworks.Union(referenceFrameworks)
            .Select(async framework =>
            {
                var references =
                    await _frameworkReferenceResolver.ResolveAnalyzers(framework, options.TargetFramework, options.CancellationToken)
                        .ContinueWith(r => r.Result.ToArray());
                if (references.HasValue()) return references;

                var packageId = FrameworkReferenceResolver.GetReferencePackageName(framework);
                var nugetFramework = NuGetFramework.Parse(options.TargetFramework);
                var version = await nugetHelper.GetPackageVersions(packageId, true, true, x => x.Major == nugetFramework.Version.Major
                    && x.Minor == nugetFramework.Version.Minor, null, options.CancellationToken)
                    .OrderByDescending(x => x.Version)
                    .FirstOrDefaultAsync(options.CancellationToken);
                return await nugetHelper.ResolvePackageAnalyzerReferences(options.TargetFramework, packageId, version.Version,
                    true,
                    options.CancellationToken);
            })
            .WhenAll();
        return frameworkReferences.Flatten();
    }

    private async Task<IEnumerable<string>> ResolveAdditionalAnalyzer(string targetFramework, ICollection<string>? references,
        CancellationToken cancellationToken)
    {
        if (references.IsNullOrEmpty())
        {
            return [];
        }
        // non-framework references
        var result = await references
            .Where(x => !x.StartsWith("framework:", StringComparison.OrdinalIgnoreCase))
            .Select(reference => referenceResolverFactory.ResolveAnalyzers(reference, targetFramework, cancellationToken))
            .WhenAll();
        return result.Flatten().Distinct();
    }
    private Task<T> GetOrSetCache<T>(string cacheKey, Func<Task<T>> factory, bool disableCache)
    {
        if (disableCache || DisableCache)
        {
            return factory();
        }

        // Use Lazy<Task<T>> with ExecutionAndPublication to ensure the factory is called
        // at most once even under concurrent access; the same Task is shared by all callers
        var lazy = (Lazy<Task<T>>)_cache.GetOrAdd(cacheKey, static (_, f) =>
            new Lazy<Task<T>>(f, LazyThreadSafetyMode.ExecutionAndPublication), factory);
        var task = lazy.Value;
        if (!task.IsFaulted && !task.IsCanceled)
            return task;

        // Remove faulted/cancelled lazy so subsequent callers can retry.
        // TryRemove(KeyValuePair) is safe: it only removes the entry if the exact
        // lazy instance is still stored, preventing removal of a concurrent replacement.
        _cache.TryRemove(new KeyValuePair<string, object>(cacheKey, lazy));
        // Re-add a new lazy for the retry so that concurrent callers share the retry task
        // rather than each creating their own (avoids thundering herd on transient failures)
        var retryLazy = (Lazy<Task<T>>)_cache.GetOrAdd(cacheKey, static (_, f) =>
            new Lazy<Task<T>>(f, LazyThreadSafetyMode.ExecutionAndPublication), factory);
        return retryLazy.Value;
    }
}
