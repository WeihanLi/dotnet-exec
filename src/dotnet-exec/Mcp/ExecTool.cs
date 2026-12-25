// Copyright (c) 2022-2025 Weihan Li. All rights reserved.
// Licensed under the Apache license version 2.0 http://www.apache.org/licenses/LICENSE-2.0

using ModelContextProtocol.Server;
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

namespace Exec.Mcp;

[McpServerToolType]
public class ExecTool
{
    [McpServerTool(Name = "execute_csharp_script", Title = "Execute C# script, either script text or script file path")]
    [Description("Execute a C# script(either raw script text or a script/program file path, eg: Program.cs) and get the exit code and console output")]
    public static async Task<string> Exec(
        [Description("The C# script text or file path to execute")] string script,
        [Description("The package references for the execution, reference format: `WeihanLi.Npoi@2.4.2`")] string[]? references = null,
        [Description("The namespace using for the execution, format: `WeihanLi.Npoi` or `static System.Console`")] string[]? usings = null,
        [Description("The config profile name to use for the execution")] string? profile = null,
        CancellationToken cancellationToken = default
        )
    {
        var args = new List<string> { script };
        foreach (var reference in references ?? [])
        {
            args.Add("-r");
            args.Add("nuget: " + reference);
        }
        foreach (var @using in usings ?? [])
        {
            args.Add("-u");
            args.Add(@using);
        }
        if (!string.IsNullOrEmpty(profile))
        {
            args.Add("--profile");
            args.Add(profile);
        }

        // Run the script execution in an isolated child process so the script's own
        // console input/output can never corrupt this MCP server's stdio transport
        Process process;
        try
        {
            // the dotnet-exec tool itself, assuming it's available on the PATH
            // (eg. installed as a global/local dotnet tool)
            process = StartProcess("dotnet-exec", args);
        }
        catch (Win32Exception)
        {
            // fallback for development/test scenarios where dotnet-exec isn't
            // installed as a tool: run the currently referenced dotnet-exec assembly
            // via the dotnet muxer instead
            args.Insert(0, typeof(ExecTool).Assembly.Location);
            process = StartProcess("dotnet", args);
        }

        using (process)
        {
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

    private static Process StartProcess(string fileName, IEnumerable<string> args)
    {
        var startInfo = new ProcessStartInfo(fileName)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (var arg in args)
        {
            startInfo.ArgumentList.Add(arg);
        }

        return Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Failed to start the {fileName} process");
    }
}
