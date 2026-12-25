// Copyright (c) 2022-2025 Weihan Li. All rights reserved.
// Licensed under the Apache license version 2.0 http://www.apache.org/licenses/LICENSE-2.0

using Exec.Mcp;
using System.Text.Json;

namespace IntegrationTest;

public class McpExecToolTest
{
    [Fact]
    public async Task ScriptTextExecution()
    {
        var result = await ExecTool.Exec("Console.WriteLine(\"Hello MCP\");", cancellationToken: TestContext.Current.CancellationToken);
        var json = JsonElement.Parse(result);
        Assert.Equal(0, json.GetProperty("exitCode").GetInt32());
        Assert.Equal("Hello MCP" + Environment.NewLine, json.GetProperty("output").GetString());
        Assert.Empty(json.GetProperty("error").GetString()!);
    }

    [Fact]
    public async Task ScriptFileExecution()
    {
        var filePath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.cs");
        await File.WriteAllTextAsync(filePath, "Console.WriteLine(\"Hello from file\");", TestContext.Current.CancellationToken);
        try
        {
            var result = await ExecTool.Exec(filePath, cancellationToken: TestContext.Current.CancellationToken);
            var json = JsonElement.Parse(result);
            Assert.Equal(0, json.GetProperty("exitCode").GetInt32());
            Assert.Equal("Hello from file" + Environment.NewLine, json.GetProperty("output").GetString());
        }
        finally
        {
            File.Delete(filePath);
        }
    }

    [Fact]
    public async Task ScriptExecutionWithUsings()
    {
        var result = await ExecTool.Exec("WriteLine(1 + 2);", usings: ["static System.Console"], cancellationToken: TestContext.Current.CancellationToken);
        var json = JsonElement.Parse(result);
        Assert.Equal(0, json.GetProperty("exitCode").GetInt32());
        Assert.Equal("3" + Environment.NewLine, json.GetProperty("output").GetString());
    }

    [Fact]
    public async Task ScriptExecutionErrorDoesNotThrow()
    {
        var result = await ExecTool.Exec("throw new Exception(\"boom\");", cancellationToken: TestContext.Current.CancellationToken);
        var json = JsonElement.Parse(result);
        Assert.NotEqual(0, json.GetProperty("exitCode").GetInt32());
    }
}
