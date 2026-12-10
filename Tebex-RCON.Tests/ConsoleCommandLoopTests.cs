using Tebex.RCON;
using Xunit;
using static Tebex.RCON.ConsoleCommandLoop;

namespace Tebex.Tests;

public class ConsoleCommandLoopTests
{
    /// <summary>
    /// A reader that serves the given lines, then reports end of input (null) on every later read, like a closed
    /// stdin. Counts every read so a loop that keeps reading after end of input is caught. Fails the test, instead of
    /// hanging, if it is read far more often than any correct loop would.
    /// </summary>
    private sealed class ScriptedReader : TextReader
    {
        private readonly Queue<string> _lines;
        public int Reads { get; private set; }

        public ScriptedReader(params string[] lines)
        {
            _lines = new Queue<string>(lines);
        }

        public override string? ReadLine()
        {
            Reads++;
            if (Reads > 10_000)
            {
                throw new InvalidOperationException("ReadLine called 10000 times: the loop is spinning on end of input");
            }

            return _lines.Count > 0 ? _lines.Dequeue() : null;
        }
    }

    private sealed record Outcome(StopReason Reason, List<string> Handled, int Prompts, int Reads);

    private static Outcome RunLoop(bool serviceMode, params string[] lines)
    {
        var reader = new ScriptedReader(lines);
        var handled = new List<string>();
        var prompts = 0;
        var reason = Run(reader, serviceMode, () => prompts++, handled.Add);
        return new Outcome(reason, handled, prompts, reader.Reads);
    }

    // ---- INPUT_001: end of input stops the loop instead of spinning ----

    [Fact]
    [Trait(Requirements.Trait, Requirements.INPUT_001)]
    public void ClosedInput_ReturnsEndOfInput_AfterOneRead()
    {
        var outcome = RunLoop(false);

        Assert.Equal(StopReason.EndOfInput, outcome.Reason);
        Assert.Equal(1, outcome.Reads);
        Assert.Empty(outcome.Handled);
    }

    [Fact]
    [Trait(Requirements.Trait, Requirements.INPUT_001)]
    public void InputThatEndsAfterCommands_HandlesThem_ThenStopsWithOneExtraRead()
    {
        var outcome = RunLoop(false, "tebex.info", "say hi");

        Assert.Equal(StopReason.EndOfInput, outcome.Reason);
        Assert.Equal(new[] { "tebex.info", "say hi" }, outcome.Handled);
        Assert.Equal(3, outcome.Reads);
    }

    [Fact]
    [Trait(Requirements.Trait, Requirements.INPUT_001)]
    public void InputEndingAfterBlankLines_StillStops()
    {
        var outcome = RunLoop(false, "", "", "");

        Assert.Equal(StopReason.EndOfInput, outcome.Reason);
        Assert.Empty(outcome.Handled);
        Assert.Equal(4, outcome.Reads);
    }

    [Fact]
    [Trait(Requirements.Trait, Requirements.INPUT_001)]
    public async Task RealEmptyStdinStream_ReturnsPromptly()
    {
        // The case that spun before: a reader over an empty stream, as Console.In is when stdin is /dev/null.
        using var reader = new StreamReader(new MemoryStream());
        var loop = Task.Run(() => Run(reader, false, () => { }, _ => { }));

        var finished = await Task.WhenAny(loop, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.True(finished == loop, "loop did not return on end of input");
        Assert.Equal(StopReason.EndOfInput, await loop);
    }

    // ---- INPUT_002: exit ----

    [Fact]
    [Trait(Requirements.Trait, Requirements.INPUT_002)]
    public void Exit_StopsWithExit_AndReadsNothingAfter()
    {
        var outcome = RunLoop(false, "say hi", "exit", "say never");

        Assert.Equal(StopReason.Exit, outcome.Reason);
        Assert.Equal(new[] { "say hi" }, outcome.Handled);
        Assert.Equal(2, outcome.Reads);
    }

    [Fact]
    [Trait(Requirements.Trait, Requirements.INPUT_002)]
    public void ExitAsFirstLine_HandlesNothing()
    {
        var outcome = RunLoop(false, "exit");

        Assert.Equal(StopReason.Exit, outcome.Reason);
        Assert.Empty(outcome.Handled);
    }

    [Theory]
    [Trait(Requirements.Trait, Requirements.INPUT_002)]
    [InlineData("EXIT")]
    [InlineData(" exit")]
    [InlineData("exit ")]
    [InlineData("exits")]
    public void OnlyExactExit_Stops(string almostExit)
    {
        var outcome = RunLoop(false, almostExit);

        Assert.Equal(StopReason.EndOfInput, outcome.Reason);
        Assert.Equal(new[] { almostExit }, outcome.Handled);
    }

    // ---- INPUT_003: commands, prompts and empty lines ----

    [Fact]
    [Trait(Requirements.Trait, Requirements.INPUT_003)]
    public void Commands_AreHandledOnceInOrder_WithAPromptBeforeEachRead()
    {
        var outcome = RunLoop(false, "a", "", "b", "a");

        Assert.Equal(new[] { "a", "b", "a" }, outcome.Handled);
        Assert.Equal(outcome.Reads, outcome.Prompts);
    }

    [Fact]
    [Trait(Requirements.Trait, Requirements.INPUT_003)]
    public void WhitespaceAndOddInput_IsPassedThroughUnchanged()
    {
        var odd = new[] { " ", "\t", "'; DROP TABLE x;--", "<script>", new string('x', 100_000) };
        var outcome = RunLoop(false, odd);

        Assert.Equal(odd, outcome.Handled);
    }

    [Fact]
    [Trait(Requirements.Trait, Requirements.INPUT_003)]
    public void HandlerException_PropagatesAndStopsReading()
    {
        // Unchanged from before the loop was extracted: a failing command is not swallowed here.
        var reader = new ScriptedReader("boom", "after");
        Assert.Throws<InvalidOperationException>(() =>
            Run(reader, false, () => { }, _ => throw new InvalidOperationException("boom")));
        Assert.Equal(1, reader.Reads);
    }

    // ---- INPUT_004: service mode ----

    [Fact]
    [Trait(Requirements.Trait, Requirements.INPUT_004)]
    public void ServiceMode_NeverPromptsOrReads()
    {
        var outcome = RunLoop(true, "say hi", "exit");

        Assert.Equal(StopReason.ServiceMode, outcome.Reason);
        Assert.Equal(0, outcome.Reads);
        Assert.Equal(0, outcome.Prompts);
        Assert.Empty(outcome.Handled);
    }

    [Fact]
    [Trait(Requirements.Trait, Requirements.INPUT_004)]
    public void ServiceModeOff_SameInput_IsRead()
    {
        // Flipping only serviceMode changes the outcome.
        var outcome = RunLoop(false, "say hi", "exit");

        Assert.Equal(StopReason.Exit, outcome.Reason);
        Assert.Equal(new[] { "say hi" }, outcome.Handled);
    }
}
