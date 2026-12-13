// Copyright (c) 2022-2025 Weihan Li. All rights reserved.
// Licensed under the Apache license version 2.0 http://www.apache.org/licenses/LICENSE-2.0

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
#if NET11_0_OR_GREATER
using Microsoft.Extensions.Logging;
#endif
using Microsoft.Extensions.Logging.Abstractions;
using System.Reflection;

namespace ReferenceResolver;

public sealed class ReferenceResolverFactory(IServiceProvider? serviceProvider)
    : IReferenceResolverFactory
{
    private static readonly char[] ReferenceSchemaSeparator = [':'];
    private readonly IServiceProvider _serviceProvider = serviceProvider ?? GetDefaultServiceProvider();

#if NET11_0_OR_GREATER
    private static DefaultServiceProvider GetDefaultServiceProvider()
    {
        return new DefaultServiceProvider();
    }

    private sealed class DefaultServiceProvider : IServiceProvider
    {
        public object? GetService(Type serviceType) => serviceType switch
        {
            _ when serviceType == typeof(IServiceProvider) => this,
            _ when serviceType == typeof(ILoggerFactory) => NullLoggerFactory.Instance,
            _ => null
        };
    }
#else
    private static IServiceProvider GetDefaultServiceProvider()
    {
        return DependencyResolver.Current;
    }
#endif

    public IReferenceResolver GetResolver(ReferenceType referenceType)
    {
        if (_serviceProvider is IKeyedServiceProvider keyedServiceProvider)
        {
            var referenceResolver = keyedServiceProvider.GetKeyedService<IReferenceResolver>(referenceType.ToString());
            if (referenceResolver is not null)
            {
                return referenceResolver;
            }
        }

        return referenceType switch
        {
            ReferenceType.LocalFile => ActivatorUtilities.GetServiceOrCreateInstance<FileReferenceResolver>(_serviceProvider),
            ReferenceType.LocalFolder => ActivatorUtilities.GetServiceOrCreateInstance<FolderReferenceResolver>(_serviceProvider),
            ReferenceType.NuGetPackage => _serviceProvider.GetService<NuGetReferenceResolver>() ?? new NuGetReferenceResolver(new NuGetHelper(NullLoggerFactory.Instance)),
            ReferenceType.FrameworkReference =>
                ActivatorUtilities.GetServiceOrCreateInstance<FrameworkReferenceResolver>(_serviceProvider),
            ReferenceType.ProjectReference => ActivatorUtilities.GetServiceOrCreateInstance<ProjectReferenceResolver>(_serviceProvider),
            _ => throw new ArgumentOutOfRangeException(nameof(referenceType))
        };
    }

    public async Task<IEnumerable<string>> ResolveReferences(string referenceWithSchema, string targetFramework, CancellationToken cancellationToken = default)
    {
        var (referenceWithoutSchema, resolver) = GetReferenceAndResolverInternal(referenceWithSchema);
        return await resolver.Resolve(referenceWithoutSchema, targetFramework, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<IEnumerable<string>> ResolveAnalyzers(string referenceWithSchema, string targetFramework, CancellationToken cancellationToken = default)
    {
        var (referenceWithoutSchema, resolver) = GetReferenceAndResolverInternal(referenceWithSchema);
        return await resolver.ResolveAnalyzers(referenceWithoutSchema, targetFramework, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<IEnumerable<MetadataReference>> ResolveMetadataReferences(string referenceWithSchema, string targetFramework, CancellationToken cancellationToken = default)
    {
        var (referenceWithoutSchema, resolver) = GetReferenceAndResolverInternal(referenceWithSchema);
        return await resolver.ResolveMetadataReferences(referenceWithoutSchema, targetFramework, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<IEnumerable<AnalyzerReference>> ResolveAnalyzerReferences(string referenceWithSchema, string targetFramework,
        IAnalyzerAssemblyLoader? analyzerAssemblyLoader = null, CancellationToken cancellationToken = default)
    {
        var (referenceWithoutSchema, resolver) = GetReferenceAndResolverInternal(referenceWithSchema);
        return await resolver.ResolveAnalyzerReferences(referenceWithoutSchema, targetFramework, analyzerAssemblyLoader, cancellationToken)
            .ConfigureAwait(false);
    }

    public static IReference ParseReference(string referenceWithSchema)
    {
        var (referenceType, reference) = GetReferenceType(referenceWithSchema);
        return referenceType switch
        {
            ReferenceType.LocalFile => new FileReference(reference),
            ReferenceType.LocalFolder => new FolderReference(reference),
            ReferenceType.NuGetPackage => NuGetReference.Parse(reference),
            ReferenceType.FrameworkReference => new FrameworkReference(reference),
            ReferenceType.ProjectReference => new ProjectReference(reference),
            _ => throw new InvalidOperationException($"Not supported reference {referenceWithSchema}")
        };
    }

    private (string reference, IReferenceResolver referenceResolver) GetReferenceAndResolverInternal(string referenceWithSchema)
    {
        ArgumentNullException.ThrowIfNull(referenceWithSchema);
        var (referenceType, reference) = GetReferenceType(referenceWithSchema);
        return (reference, GetResolver(referenceType));
    }

    private static (ReferenceType ReferenceType, string Reference) GetReferenceType(string fullReference)
    {
        var splits = fullReference.Split(ReferenceSchemaSeparator, 2, StringSplitOptions.TrimEntries);
        var schema = "file";
        if (splits.Length == 2 && ReferenceTypeCache.Value.ContainsKey(splits[0]))
        {
            schema = splits[0];
        }
        var referenceWithoutSchema = splits.Length > 1 ? splits[1] : splits[0];

        if (ReferenceTypeCache.Value.TryGetValue(schema, out var referenceType))
            return (referenceType, referenceWithoutSchema);

        if (File.Exists(fullReference))
            return (ReferenceType.LocalFile, fullReference);

        throw new ArgumentException($"Unsupported reference type({fullReference})", nameof(fullReference));
    }

    private static readonly Lazy<Dictionary<string, ReferenceType>> ReferenceTypeCache = new(() =>
    {
        return Enum.GetNames<ReferenceType>()
          .ToDictionary(x => typeof(ReferenceType).GetField(x.ToString())!.GetCustomAttribute<ReferenceSchemaAttribute>()?.Schema ?? x.ToString(), Enum.Parse<ReferenceType>);
    });

    internal static readonly Lazy<Dictionary<ReferenceType, string>> ReferenceTypeSchemaCache = new(() =>
    {
        return Enum.GetNames<ReferenceType>()
            .ToDictionary(Enum.Parse<ReferenceType>, x => typeof(ReferenceType).GetField(x.ToString())!.GetCustomAttribute<ReferenceSchemaAttribute>()?.Schema ?? x.ToString());
    });
}
