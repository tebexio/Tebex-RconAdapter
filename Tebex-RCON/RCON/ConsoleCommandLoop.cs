namespace Tebex.RCON;

/// <summary>
/// Reads console commands for the adapter until the user types "exit" or the input ends.
/// </summary>
public static class ConsoleCommandLoop
{
    /// <summary>Why <see cref="Run"/> stopped reading.</summary>
    public enum StopReason
    {
        /// <summary>The user typed "exit".</summary>
        Exit,

        /// <summary>The input stream ended (stdin closed or redirected from an empty source, e.g. Docker without -i).</summary>
        EndOfInput,

        /// <summary>Service mode is on, so the console is never read.</summary>
        ServiceMode,
    }

    /// <summary>
    /// Prompts for and handles commands until "exit" or end of input. Empty lines are ignored.
    /// Once <paramref name="input"/> reports end of input (ReadLine returns null) it is never read again: a closed
    /// stdin returns null immediately on every read, so reading on would spin a CPU core at 100%.
    /// </summary>
    /// <param name="input">Where commands are read from, normally Console.In.</param>
    /// <param name="serviceMode">When true, returns <see cref="StopReason.ServiceMode"/> without reading or prompting.</param>
    /// <param name="prompt">Writes the prompt before each read.</param>
    /// <param name="handleCommand">Runs one non-empty command other than "exit".</param>
    public static StopReason Run(TextReader input, bool serviceMode, Action prompt, Action<string> handleCommand)
    {
        if (serviceMode)
        {
            return StopReason.ServiceMode;
        }

        while (true)
        {
            prompt();
            var line = input.ReadLine();

            if (line == null) return StopReason.EndOfInput;
            if (line.Length == 0) continue;
            if (line == "exit") return StopReason.Exit;

            handleCommand(line);
        }
    }
}
