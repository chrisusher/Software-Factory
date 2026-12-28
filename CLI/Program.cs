using CLI;

if (args.Length > 0 && args[0] == "ado-handoff-mcp")
{
    return await AdoHandoffMcp.RunAsync(args[1..], Console.In, Console.Out, CancellationToken.None);
}

if (args.Length > 0)
{
    return await LoginCommand.InvokeAsync(args);
}

return await InteractiveSession.RunAsync();
