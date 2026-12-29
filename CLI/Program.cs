using CLI;

if (args.Length > 0)
{
    return await LoginCommand.InvokeAsync(args);
}

return await InteractiveSession.RunAsync();
