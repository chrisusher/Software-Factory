namespace CLI;

internal static class InteractiveSession
{
    public static async Task<int> RunAsync()
    {
        Console.WriteLine("AI Factory terminal. Enter 'help' for commands or 'exit' to close.");

        while (true)
        {
            Console.Write("aifactory> ");
            var line = await Console.In.ReadLineAsync();

            if (line is null || line.Trim().Equals("exit", StringComparison.OrdinalIgnoreCase))
            {
                return 0;
            }

            line = line.Trim();

            if (line.Length == 0)
            {
                continue;
            }

            if (line.StartsWith("aifactory ", StringComparison.OrdinalIgnoreCase))
            {
                line = line["aifactory ".Length..];
            }

            if (line.Equals("help", StringComparison.OrdinalIgnoreCase))
            {
                line = "--help";
            }

            await LoginCommand.InvokeLineAsync(line);
        }
    }
}
