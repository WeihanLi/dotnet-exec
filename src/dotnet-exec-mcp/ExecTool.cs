// Copyright (c) 2022-2025 Weihan Li. All rights reserved.
// Licensed under the Apache license version 2.0 http://www.apache.org/licenses/LICENSE-2.0

using Exec;
using ModelContextProtocol.Server;
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

namespace ExecMcp;

[McpServerToolType]
public class ExecTool
{
    // the dotnet-exec assembly location, resolved from the referenced dotnet-exec project
    private static readonly string DotnetExecAssemblyPath = typeof(ExecOptions).Assembly.Location;

    [McpServerTool(Name = "execute_csharp_script", Title = "Execute C# script, either script text or script file path")]
    [Description("Execute a C# script(either raw script text or a script/program file path, eg: Program.cs) and get the exit code and console output")]
    public static async Task<string> Exec(
        [Description("The C# script text or file path to execute")] string script,
        [Description("The package references for the execution, reference format: `WeihanLi.Npoi@2.4.2`")] string[]? references = null,
        [Description("The namespace using for the execution, format: `WeihanLi.Npoi` or `static System.Console`")] string[]? usings = null,
        CancellationToken cancellationToken = default
        )
    {
        var startInfo = new ProcessStartInfo("dotnet")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        startInfo.ArgumentList.Add(DotnetExecAssemblyPath);
        startInfo.ArgumentList.Add(script);
        foreach (var reference in references ?? [])
        {
            startInfo.ArgumentList.Add("-r");
            startInfo.ArgumentList.Add("nuget: " + reference);
        }
        foreach (var @using in usings ?? [])
        {
            startInfo.ArgumentList.Add("-u");
            startInfo.ArgumentList.Add(@using);
        }

        // Run the script execution in an isolated child process so the script's own
        // console input/output can never corrupt this MCP server's stdio transport
        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Failed to start the dotnet-exec process");
        // close stdin immediately so the executed script never blocks waiting for input
        process.StandardInput.Close();

        var stdOutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stdErrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        var output = await stdOutTask;
        var error = await stdErrTask;

        return JsonSerializer.Serialize(new
        {
            exitCode = process.ExitCode,
            output,
            error
        });
    }
}
