// Copyright (c) 2022-2025 Weihan Li. All rights reserved.
// Licensed under the Apache license version 2.0 http://www.apache.org/licenses/LICENSE-2.0

using ReferenceResolver;

namespace Exec.Services;

public sealed class RunFileTransformer : IScriptTransformer
{
    public HashSet<string> SupportedExtensions { get; } = ["*"];
    public Task InvokeAsync(ExecOptions context, string[] scriptLines)
    {
        foreach (var line in scriptLines)
        {
            if (string.IsNullOrEmpty(line))
                continue;

            if (line.StartsWith("#!", StringComparison.Ordinal))
                continue;

            if (line.StartsWith("#:", StringComparison.Ordinal))
            {
                ProcessDirective(context, line[2..].Trim());
            }
            else
            {
                break;
            }
        }

        return Task.CompletedTask;
    }

    private static void ProcessDirective(ExecOptions context, string directive)
    {
        var spaceIndex = directive.IndexOf(' ');
        if (spaceIndex <= 0)
            return;

        var directiveName = directive[..spaceIndex];
        var argument = directive[(spaceIndex + 1)..];

        switch (directiveName.ToLowerInvariant())
        {
            case "package":
                AddPackageReferences(context, argument.Trim('"', ' ', '='));
                break;
            case "project":
                context.References.Add(new ProjectReference(argument.Trim('"', ' ', '=')).ReferenceWithSchema());
                break;
            case "sdk":
                AddSdkReference(context, argument.Trim('"', ' '));
                break;
            case "include" or "ref":
            {
                var includeFile = argument.Trim('"', ' ', '=');
                var fullPath = ResolveAdditionalScriptPath(context.Script, includeFile);
                context.AdditionalScripts = [.. context.AdditionalScripts ?? [], fullPath];
                break;
            }
            case "exclude":
            {
                var excludeFile = argument.Trim('"', ' ', '=');
                var fullPath = ResolveAdditionalScriptPath(context.Script, excludeFile);
                context.AdditionalScripts = [.. (context.AdditionalScripts ?? []).Where(f => f != fullPath && f != excludeFile)];
                break;
            }
        }
    }

    private static void AddPackageReferences(ExecOptions context, string packageReference)
    {
        var packageSplits = packageReference.Split('@', ' ');
        if (packageSplits.Length == 1)
        {
            var reference = new NuGetReference(packageSplits[0]);
            context.References.Add(reference.ReferenceWithSchema());
        }
        else if (packageSplits.Length == 2)
        {
            var reference = new NuGetReference(packageSplits[0], packageSplits[1]);
            context.References.Add(reference.ReferenceWithSchema());
        }
    }

    private static void AddSdkReference(ExecOptions context, string sdkName)
    {
        var frameworkReference = sdkName switch
        {
            "Microsoft.NET.Sdk" => null,
            "Microsoft.NET.Sdk.Windows" => FrameworkReferenceResolver.FrameworkNames.WindowsDesktop,
            _ => FrameworkReferenceResolver.FrameworkNames.Web
        };
        if (!string.IsNullOrEmpty(frameworkReference))
        {
            context.References.Add(new FrameworkReference(frameworkReference).ReferenceWithSchema());
        }
    }

    private static string ResolveAdditionalScriptPath(string script, string additionalScript)
    {
        var dir = File.Exists(script) ? Path.GetDirectoryName(script) : Environment.CurrentDirectory;
        return string.IsNullOrEmpty(dir) ? additionalScript : Path.Combine(dir, additionalScript);
    }
}
