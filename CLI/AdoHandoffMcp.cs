using System.Text.Json;
using Shared.WorkItems;

namespace CLI;

internal static class AdoHandoffMcp
{
    internal static async Task<int> RunAsync(string[] args, TextReader input, TextWriter output, CancellationToken cancellationToken)
    {
        if (args.Length != 5 || !int.TryParse(args[2], out var itemId) || itemId <= 0)
        {
            return 1;
        }

        string[]? allowed;

        try
        {
            allowed = JsonSerializer.Deserialize<string[]>(args[3]);
        }
        catch (JsonException)
        {
            return 1;
        }

        if (allowed is null || allowed.Length == 0 || allowed.Any(string.IsNullOrWhiteSpace))
        {
            return 1;
        }

        string pat;

        try
        {
            pat = await File.ReadAllTextAsync("/tmp/aifactory-ado-pat", cancellationToken);
        }
        catch (IOException)
        {
            return 1;
        }

        AgentHandoffContext? context;

        try
        {
            context = JsonSerializer.Deserialize<AgentHandoffContext>(await File.ReadAllTextAsync(args[4], cancellationToken));
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return 1;
        }

        if (context?.Original is null || context.Visited is null || context.Visited.Length == 0)
        {
            return 1;
        }

        using var provider = new AzureDevOpsWorkItemProvider(args[0], args[1], pat);
        await ServeAsync(itemId, allowed, context, provider.WriteHandoffAsync, input, output, cancellationToken);

        return 0;
    }

    internal static async Task ServeAsync(int itemId, string[] allowed, AgentHandoffContext context,
        Func<int, AgentHandoff, CancellationToken, Task> writeHandoff, TextReader input, TextWriter output, CancellationToken cancellationToken)
    {
        var transferred = false;

        while (await input.ReadLineAsync(cancellationToken) is { } line)
        {
            JsonElement? id = null;
            object response;

            try
            {
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;

                if (!root.TryGetProperty("id", out var requestId))
                {
                    continue;
                }
                id = requestId.Clone();
                var method = root.GetProperty("method").GetString();
                object result = method switch
                {
                    "initialize" => new
                    {
                        protocolVersion = "2024-11-05",
                        capabilities = new
                        {
                            tools = new
                            {
                            }
                        },
                        serverInfo = new
                        {
                            name = "ado-handoff",
                            version = "1.0"
                        }
                    },
                    "tools/list" => new
                    {
                        tools = new[]
                        {
                            new
                            {
                                name = "handoff_work_item",
                                description = "Write the handoff instructions and scope to the work item, then set its current-agent tag to start a new pipeline.",
                                inputSchema = new
                                {
                                    type = "object",
                                    properties = new
                                    {
                                        target = new
                                        {
                                            type = "string",
                                            @enum = allowed
                                        },
                                        instructions = new
                                        {
                                            type = "string"
                                        },
                                        outOfScope = new
                                        {
                                            type = "string"
                                        }
                                    },
                                    required = new[] { "target", "instructions", "outOfScope" },
                                    additionalProperties = false
                                }
                            }
                        }
                    },
                    "tools/call" => await CallToolAsync(root, itemId, allowed, context, async (id, handoff, token) =>
                    {
                        if (transferred)
                        {
                            throw new InvalidOperationException("This agent has already handed off the work item.");
                        }
                        await writeHandoff(id, handoff, token);
                        transferred = true;
                    }, cancellationToken),
                    _ => throw new InvalidOperationException("Unknown method.")
                };
                response = new
                {
                    jsonrpc = "2.0",
                    id,
                    result
                };
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException)
            {
                response = new
                {
                    jsonrpc = "2.0",
                    id,
                    error = new
                    {
                        code = -32603,
                        message = "Handoff tool error"
                    }
                };
            }

            await output.WriteLineAsync(JsonSerializer.Serialize(response).AsMemory(), cancellationToken);
            await output.FlushAsync(cancellationToken);
        }
    }

    private static async Task<object> CallToolAsync(JsonElement root, int itemId, string[] allowed, AgentHandoffContext context,
        Func<int, AgentHandoff, CancellationToken, Task> writeHandoff, CancellationToken cancellationToken)
    {
        try
        {
            var parameters = root.GetProperty("params");
            var arguments = parameters.GetProperty("arguments");

            if (parameters.GetProperty("name").GetString() != "handoff_work_item" ||
                arguments.ValueKind != JsonValueKind.Object || arguments.EnumerateObject().Count() != 3 ||
                !arguments.TryGetProperty("target", out var targetValue) || targetValue.ValueKind != JsonValueKind.String ||
                targetValue.GetString() is not { } target || !allowed.Contains(target, StringComparer.Ordinal) || context.Visited.Contains(target, StringComparer.Ordinal) ||
                !arguments.TryGetProperty("instructions", out var instructionsValue) || instructionsValue.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(instructionsValue.GetString()) ||
                !arguments.TryGetProperty("outOfScope", out var scopeValue) || scopeValue.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(scopeValue.GetString()))
            {
                throw new InvalidOperationException("Target is not allowed for this agent.");
            }

            var handoff = new AgentHandoff(target, instructionsValue.GetString()!, scopeValue.GetString()!, context.Original, [.. context.Visited, target]);
            await writeHandoff(itemId, handoff, cancellationToken);

            return new
            {
                content = new[]
                {
                    new
                    {
                        type = "text",
                        text = $"Handoff to {target} committed. Return a handoff response immediately."
                    }
                }
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return new
            {
                content = new[]
                {
                    new
                    {
                        type = "text",
                        text = ex.Message
                    }
                },
                isError = true
            };
        }
    }
}
