namespace Tebex.Tests;

/// <summary>
/// Requirements registry. Every test is tagged [Trait(Requirements.Trait, Requirements.X)] and every requirement here
/// must have at least one test; <see cref="TraceabilityTests"/> enforces both directions.
/// </summary>
public static class Requirements
{
    /// <summary>xunit trait name used to tag tests. Filter with: dotnet test --filter Requirement=RETRY_001</summary>
    public const string Trait = "Requirement";

    public const string RETRY_001 = "RETRY_001";
    public const string RETRY_002 = "RETRY_002";
    public const string RETRY_003 = "RETRY_003";
    public const string RETRY_004 = "RETRY_004";
    public const string RETRY_005 = "RETRY_005";
    public const string RETRY_006 = "RETRY_006";
    public const string RETRY_007 = "RETRY_007";
    public const string RETRY_008 = "RETRY_008";
    public const string RETRY_009 = "RETRY_009";
    public const string RETRY_010 = "RETRY_010";
    public const string RETRY_011 = "RETRY_011";
    public const string ARK_001 = "ARK_001";
    public const string ARK_002 = "ARK_002";
    public const string INPUT_001 = "INPUT_001";
    public const string INPUT_002 = "INPUT_002";
    public const string INPUT_003 = "INPUT_003";
    public const string INPUT_004 = "INPUT_004";
    public const string TRACE_001 = "TRACE_001";

    public static readonly IReadOnlyDictionary<string, string> Registry = new Dictionary<string, string>
    {
        [RETRY_001] = "When RCON auto-retry is enabled, a failed startup RCON connection must not show the re-enter prompt; the adapter retries instead.",
        [RETRY_002] = "When stdin is not interactive or service mode is on, the re-enter prompt must be skipped and the adapter retries, whatever the option says.",
        [RETRY_003] = "With an interactive console, service mode off and auto-retry off (the default), the re-enter prompt is shown as before.",
        [RETRY_004] = "Retry delay starts at the interval, doubles per failure, is capped at max(interval, 60s), is never below 1s and never overflows.",
        [RETRY_005] = "Retry options from CLI/env parse safely: intervals are whole seconds clamped to 1-3600; flags accept on/off words; anything else is ignored (null).",
        [RETRY_006] = "Each retry attempt is logged with its attempt number before it runs; each failure is logged with its error; success is logged with the attempt number.",
        [RETRY_007] = "Retrying is cancellable: cancelling stops the loop promptly, including mid-wait, without making further connection attempts.",
        [RETRY_008] = "Retrying has no attempt limit and stops at the first successful connection.",
        [RETRY_009] = "Option precedence is environment variable > command line > config file; config defaults are RconAutoRetry=false, RconRetryInterval=5, also for old config files.",
        [RETRY_010] = "A connection attempt that throws or returns no result counts as a failed attempt and is retried; it must not crash the adapter.",
        [ARK_001] = "An ARK server restart (RCON connection reset mid-exchange) must not crash the adapter; it reconnects and keeps running.",
        [ARK_002] = "Packages are delivered promptly while the ARK player list is being polled: command delivery and the player list poll don't consume each other's RCON responses.",
        [INPUT_001] = "When console input ends (stdin closed, e.g. Docker without -i), the command loop stops reading at once instead of spinning: it reads exactly once after the last line and returns EndOfInput.",
        [INPUT_002] = "Typing exit stops the command loop with Exit, and nothing after it is read or handled.",
        [INPUT_003] = "Each non-empty line other than exit is handled once, in order, with a prompt before every read; empty lines are skipped.",
        [INPUT_004] = "In service mode the command loop returns ServiceMode without prompting or reading input.",
        [RETRY_011] = "End to end against a game server whose RCON port is closed at startup: the adapter's startup retry keeps trying, survives a connection reset while the server boots, connects once the server is up (not before), and leaves a working connection for player polling and package delivery.",
        [TRACE_001] = "Every test traces to a registered requirement and every registered requirement has at least one test.",
    };
}
