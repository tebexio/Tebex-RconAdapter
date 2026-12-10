using System.Diagnostics;
using Newtonsoft.Json;
using Tebex.Adapters;
using Tebex.RCON;
using Xunit;

namespace Tebex.Tests;

public class RconConnectRetryTests
{
    private static readonly Tuple<bool, string> Ok = new(true, "");

    private static Tuple<bool, string> Fail(string error) => new(false, error);

    /// <summary>
    /// Records connection attempts, log lines and waits in the order they happen, and replays scripted attempt results.
    /// </summary>
    private sealed class Harness
    {
        private readonly Queue<Func<Tuple<bool, string>?>> _script = new();

        public readonly List<string> Events = new();
        public readonly List<string> Info = new();
        public readonly List<string> Warn = new();
        public readonly List<TimeSpan> Waits = new();
        public int Attempts;

        public Harness Then(Func<Tuple<bool, string>?> result)
        {
            _script.Enqueue(result);
            return this;
        }

        public Harness ThenFail(string error, int times = 1)
        {
            for (int i = 0; i < times; i++)
            {
                Then(() => Fail(error));
            }

            return this;
        }

        public Harness ThenSucceed() => Then(() => Ok);

        public Tuple<bool, string>? Connect()
        {
            Attempts++;
            Events.Add("connect");
            return _script.Count > 0 ? _script.Dequeue()() : Fail("script exhausted");
        }

        public void LogInfo(string message)
        {
            Info.Add(message);
            Events.Add("info:" + message);
        }

        public void LogWarn(string message)
        {
            Warn.Add(message);
            Events.Add("warn:" + message);
        }

        /// <summary>Wait that returns immediately (not cancelled) but records the requested delay.</summary>
        public bool NoWait(TimeSpan delay, CancellationToken token)
        {
            Waits.Add(delay);
            return false;
        }

        public bool Run(int interval, CancellationToken token, Func<TimeSpan, CancellationToken, bool>? wait = null)
        {
            return RconConnectRetry.RetryUntilConnected(Connect, interval, LogInfo, LogWarn, token,
                wait ?? new Func<TimeSpan, CancellationToken, bool>(NoWait));
        }
    }

    #region RETRY_001 / RETRY_002 / RETRY_003 - prompt vs retry decision (MC/DC over autoRetry || redirected || service)

    [Fact]
    [Trait(Requirements.Trait, Requirements.RETRY_001)]
    public void AutoRetryOption_AloneSkipsPrompt()
    {
        Assert.True(RconConnectRetry.ShouldSkipPrompt(autoRetryEnabled: true, inputRedirected: false, serviceMode: false));
        Assert.Contains("automatic RCON retry", RconConnectRetry.GetSkipPromptReason(true, false, false));
    }

    [Fact]
    [Trait(Requirements.Trait, Requirements.RETRY_002)]
    public void RedirectedInput_AloneSkipsPrompt()
    {
        Assert.True(RconConnectRetry.ShouldSkipPrompt(autoRetryEnabled: false, inputRedirected: true, serviceMode: false));
        Assert.Contains("not interactive", RconConnectRetry.GetSkipPromptReason(false, true, false));
    }

    [Fact]
    [Trait(Requirements.Trait, Requirements.RETRY_002)]
    public void ServiceMode_AloneSkipsPrompt()
    {
        Assert.True(RconConnectRetry.ShouldSkipPrompt(autoRetryEnabled: false, inputRedirected: false, serviceMode: true));
        Assert.Contains("service mode", RconConnectRetry.GetSkipPromptReason(false, false, true));
    }

    [Fact]
    [Trait(Requirements.Trait, Requirements.RETRY_003)]
    public void InteractiveWithDefaults_ShowsPrompt()
    {
        Assert.False(RconConnectRetry.ShouldSkipPrompt(autoRetryEnabled: false, inputRedirected: false, serviceMode: false));
        Assert.Null(RconConnectRetry.GetSkipPromptReason(false, false, false));
    }

    [Theory]
    [Trait(Requirements.Trait, Requirements.RETRY_001)]
    [Trait(Requirements.Trait, Requirements.RETRY_002)]
    [Trait(Requirements.Trait, Requirements.RETRY_003)]
    [InlineData(false, false, false, false)]
    [InlineData(true, false, false, true)]
    [InlineData(false, true, false, true)]
    [InlineData(false, false, true, true)]
    [InlineData(true, true, false, true)]
    [InlineData(true, false, true, true)]
    [InlineData(false, true, true, true)]
    [InlineData(true, true, true, true)]
    public void SkipDecision_TruthTable(bool autoRetry, bool redirected, bool service, bool expectedSkip)
    {
        Assert.Equal(expectedSkip, RconConnectRetry.ShouldSkipPrompt(autoRetry, redirected, service));
        Assert.Equal(expectedSkip, RconConnectRetry.GetSkipPromptReason(autoRetry, redirected, service) != null);
    }

    #endregion

    #region RETRY_004 - backoff schedule

    [Theory]
    [Trait(Requirements.Trait, Requirements.RETRY_004)]
    // happy path: interval, then doubling, then capped at 60s
    [InlineData(1, 5, 5)]
    [InlineData(2, 5, 10)]
    [InlineData(3, 5, 20)]
    [InlineData(4, 5, 40)]
    [InlineData(5, 5, 60)]
    [InlineData(6, 5, 60)]
    [InlineData(100, 5, 60)]
    // overflow: huge attempt counts stay at the cap
    [InlineData(int.MaxValue, 5, 60)]
    [InlineData(int.MaxValue, 3600, 3600)]
    // invalid attempt counts behave like the first failure
    [InlineData(0, 5, 5)]
    [InlineData(-1, 5, 5)]
    [InlineData(int.MinValue, 5, 5)]
    // lower interval boundary and below it: never under 1s
    [InlineData(1, 1, 1)]
    [InlineData(2, 1, 2)]
    [InlineData(7, 1, 60)]
    [InlineData(1, 0, 1)]
    [InlineData(1, -10, 1)]
    [InlineData(1, int.MinValue, 1)]
    // backoff cap reached by doubling
    [InlineData(2, 30, 60)]
    [InlineData(3, 30, 60)]
    // interval at/above the cap: constant interval
    [InlineData(1, 60, 60)]
    [InlineData(2, 60, 60)]
    [InlineData(1, 120, 120)]
    [InlineData(5, 120, 120)]
    // upper interval boundary and above it
    [InlineData(1, 3600, 3600)]
    [InlineData(1, 3601, 3600)]
    [InlineData(1, int.MaxValue, 3600)]
    public void RetryDelay_FollowsBackoffSchedule(int failedAttempts, int interval, int expectedSeconds)
    {
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), RconConnectRetry.GetRetryDelay(failedAttempts, interval));
    }

    [Theory]
    [Trait(Requirements.Trait, Requirements.RETRY_004)]
    [InlineData(-5)]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(7)]
    [InlineData(59)]
    [InlineData(60)]
    [InlineData(61)]
    [InlineData(3600)]
    public void RetryDelay_NeverDecreasesNeverBelowOneSecondNeverAboveCap(int interval)
    {
        int normalized = Math.Clamp(interval, 1, 3600);
        TimeSpan cap = TimeSpan.FromSeconds(Math.Max(normalized, 60));
        TimeSpan previous = TimeSpan.Zero;

        for (int attempt = 1; attempt <= 200; attempt++)
        {
            TimeSpan delay = RconConnectRetry.GetRetryDelay(attempt, interval);
            Assert.True(delay >= TimeSpan.FromSeconds(1), $"attempt {attempt}: {delay} is below 1s");
            Assert.True(delay <= cap, $"attempt {attempt}: {delay} exceeds cap {cap}");
            Assert.True(delay >= previous, $"attempt {attempt}: {delay} is shorter than previous {previous}");
            previous = delay;
        }
    }

    [Fact]
    [Trait(Requirements.Trait, Requirements.RETRY_004)]
    public void RetryLoop_WaitsUsingBackoffSchedule()
    {
        var h = new Harness().ThenFail("refused", 6).ThenSucceed();

        Assert.True(h.Run(5, CancellationToken.None));

        Assert.Equal(new[] { 5, 10, 20, 40, 60, 60, 60 }, h.Waits.Select(w => (int)w.TotalSeconds));
    }

    #endregion

    #region RETRY_005 - parsing CLI / env values

    [Theory]
    [Trait(Requirements.Trait, Requirements.RETRY_005)]
    [InlineData("10", 10)]
    [InlineData(" 15 ", 15)]
    [InlineData("+20", 20)]
    [InlineData("1", 1)]
    [InlineData("3600", 3600)]
    [InlineData("0", 1)]
    [InlineData("-5", 1)]
    [InlineData("-2147483648", 1)]
    [InlineData("3601", 3600)]
    [InlineData("2147483647", 3600)]
    public void ParseInterval_AcceptsWholeSecondsAndClamps(string input, int expected)
    {
        Assert.Equal(expected, RconConnectRetry.ParseInterval(input));
    }

    [Theory]
    [Trait(Requirements.Trait, Requirements.RETRY_005)]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("abc")]
    [InlineData("5s")]
    [InlineData("1.5")]
    [InlineData("1e3")]
    [InlineData("0x10")]
    [InlineData("1,000")]
    [InlineData("99999999999999999999")]
    [InlineData("'; DROP TABLE servers;--")]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("٣")] // Arabic-Indic digit three
    public void ParseInterval_RejectsInvalidInput(string? input)
    {
        Assert.Null(RconConnectRetry.ParseInterval(input));
    }

    [Fact]
    [Trait(Requirements.Trait, Requirements.RETRY_005)]
    public void ParseInterval_RejectsOversizedInput()
    {
        Assert.Null(RconConnectRetry.ParseInterval(new string('9', 100_000)));
    }

    [Theory]
    [Trait(Requirements.Trait, Requirements.RETRY_005)]
    [InlineData("true", true)]
    [InlineData("TRUE", true)]
    [InlineData(" yes ", true)]
    [InlineData("on", true)]
    [InlineData("1", true)]
    [InlineData("enabled", true)]
    [InlineData("false", false)]
    [InlineData("no", false)]
    [InlineData("off", false)]
    [InlineData("0", false)]
    [InlineData("disabled", false)]
    public void ParseFlag_AcceptsOnOffWords(string input, bool expected)
    {
        Assert.Equal(expected, RconConnectRetry.ParseFlag(input));
    }

    [Theory]
    [Trait(Requirements.Trait, Requirements.RETRY_005)]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("maybe")]
    [InlineData("2")]
    [InlineData("truee")]
    [InlineData("'; DROP TABLE servers;--")]
    public void ParseFlag_IgnoresUnrecognisedInput(string? input)
    {
        Assert.Null(RconConnectRetry.ParseFlag(input));
    }

    #endregion

    #region RETRY_006 - logging

    [Fact]
    [Trait(Requirements.Trait, Requirements.RETRY_006)]
    public void RetryLoop_LogsEachAttemptFailureAndSuccess()
    {
        var h = new Harness().ThenFail("Connection refused", 2).ThenSucceed();

        Assert.True(h.Run(5, CancellationToken.None));

        // the caller made attempt #1, so retries are #2, #3, #4
        Assert.Collection(h.Warn,
            m => Assert.Contains("in 5s (attempt #2)", m),
            m => Assert.Equal("RCON connection attempt #2 failed: Connection refused", m),
            m => Assert.Contains("in 10s (attempt #3)", m),
            m => Assert.Equal("RCON connection attempt #3 failed: Connection refused", m),
            m => Assert.Contains("in 20s (attempt #4)", m));
        Assert.Equal(new[] { "RCON connection established on attempt #4." }, h.Info);
    }

    [Fact]
    [Trait(Requirements.Trait, Requirements.RETRY_006)]
    public void RetryLoop_LogsAttemptBeforeEachConnect()
    {
        var h = new Harness().ThenFail("refused", 3).ThenSucceed();

        h.Run(5, CancellationToken.None);

        for (int i = 0; i < h.Events.Count; i++)
        {
            if (h.Events[i] != "connect")
            {
                continue;
            }

            Assert.True(i > 0 && h.Events[i - 1].StartsWith("warn:Retrying RCON connection"),
                $"connect at event {i} was not preceded by an attempt log");
        }

        Assert.Contains(h.Warn, m => m.Contains("Ctrl+C"));
    }

    [Theory]
    [Trait(Requirements.Trait, Requirements.RETRY_006)]
    [InlineData("")]
    [InlineData("   ")]
    public void RetryLoop_LogsPlaceholderForEmptyError(string error)
    {
        var h = new Harness().ThenFail(error).ThenSucceed();

        h.Run(5, CancellationToken.None);

        Assert.Contains("RCON connection attempt #2 failed: unknown error", h.Warn);
    }

    [Fact]
    [Trait(Requirements.Trait, Requirements.RETRY_006)]
    public void RetryLoop_LogsCancellation()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var h = new Harness();

        h.Run(5, cts.Token);

        Assert.Contains("RCON connection retries cancelled.", h.Info);
    }

    #endregion

    #region RETRY_007 - cancellation

    [Fact]
    [Trait(Requirements.Trait, Requirements.RETRY_007)]
    public void Cancelled_BeforeStart_MakesNoAttempts()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var h = new Harness().ThenSucceed();

        Assert.False(h.Run(5, cts.Token));
        Assert.Equal(0, h.Attempts);
    }

    [Fact]
    [Trait(Requirements.Trait, Requirements.RETRY_007)]
    public void Cancelled_DuringWait_MakesNoFurtherAttempts()
    {
        using var cts = new CancellationTokenSource();
        var h = new Harness().ThenFail("refused", 10);
        int waits = 0;

        bool result = h.Run(5, cts.Token, (delay, token) =>
        {
            if (++waits == 3)
            {
                cts.Cancel();
                return true;
            }

            return false;
        });

        Assert.False(result);
        Assert.Equal(2, h.Attempts);
    }

    [Fact]
    [Trait(Requirements.Trait, Requirements.RETRY_007)]
    public void Cancelled_WhenWaitReportsNotCancelled_StillStops()
    {
        // state machine violation: a wait that ignores the token must not let another attempt run
        using var cts = new CancellationTokenSource();
        var h = new Harness().ThenSucceed();

        bool result = h.Run(5, cts.Token, (delay, token) =>
        {
            cts.Cancel();
            return false;
        });

        Assert.False(result);
        Assert.Equal(0, h.Attempts);
    }

    [Fact]
    [Trait(Requirements.Trait, Requirements.RETRY_007)]
    public void Cancelled_DuringConnectAttempt_StopsAfterThatAttempt()
    {
        using var cts = new CancellationTokenSource();
        var h = new Harness()
            .Then(() =>
            {
                cts.Cancel(); // e.g. Ctrl+C from another thread while connecting
                return Fail("refused");
            })
            .ThenSucceed();

        Assert.False(h.Run(5, cts.Token));
        Assert.Equal(1, h.Attempts);
    }

    [Fact]
    [Trait(Requirements.Trait, Requirements.RETRY_007)]
    public void DefaultWait_WakesPromptlyWhenCancelledFromAnotherThread()
    {
        using var cts = new CancellationTokenSource();
        var h = new Harness();
        cts.CancelAfter(TimeSpan.FromMilliseconds(200));

        var stopwatch = Stopwatch.StartNew();
        bool result = RconConnectRetry.RetryUntilConnected(h.Connect, 3600, h.LogInfo, h.LogWarn, cts.Token);
        stopwatch.Stop();

        Assert.False(result);
        Assert.Equal(0, h.Attempts);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"cancellation took {stopwatch.Elapsed}");
    }

    [Fact]
    [Trait(Requirements.Trait, Requirements.RETRY_007)]
    public void DefaultWait_ActuallyWaitsWhenNotCancelled()
    {
        // guards against a hot loop: with the real wait and a 1s interval, two retries take at least ~3s (1s + 2s)
        var h = new Harness().ThenFail("refused").ThenSucceed();

        var stopwatch = Stopwatch.StartNew();
        bool result = RconConnectRetry.RetryUntilConnected(h.Connect, 1, h.LogInfo, h.LogWarn, CancellationToken.None);
        stopwatch.Stop();

        Assert.True(result);
        Assert.Equal(2, h.Attempts);
        Assert.True(stopwatch.Elapsed >= TimeSpan.FromSeconds(2.5), $"retries finished too quickly: {stopwatch.Elapsed}");
    }

    #endregion

    #region RETRY_008 - unlimited retries, stop on success

    [Fact]
    [Trait(Requirements.Trait, Requirements.RETRY_008)]
    public void RetriesUntilSuccess_WithNoAttemptLimit()
    {
        var h = new Harness().ThenFail("refused", 500).ThenSucceed();

        Assert.True(h.Run(5, CancellationToken.None));
        Assert.Equal(501, h.Attempts);
    }

    [Fact]
    [Trait(Requirements.Trait, Requirements.RETRY_008)]
    public void StopsAtFirstSuccess()
    {
        var h = new Harness().ThenSucceed().ThenFail("should never run");

        Assert.True(h.Run(5, CancellationToken.None));
        Assert.Equal(1, h.Attempts);
        Assert.Single(h.Waits);
    }

    #endregion

    #region RETRY_009 - precedence and config defaults

    [Theory]
    [Trait(Requirements.Trait, Requirements.RETRY_009)]
    [InlineData(false, null, null, false)]
    [InlineData(true, null, null, true)]
    [InlineData(false, true, null, true)]
    [InlineData(true, false, null, false)]
    [InlineData(false, null, true, true)]
    [InlineData(true, null, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(true, false, true, true)]
    public void ResolveFlag_EnvOverCliOverConfig(bool config, bool? cli, bool? env, bool expected)
    {
        Assert.Equal(expected, RconConnectRetry.ResolveFlag(config, cli, env));
    }

    [Theory]
    [Trait(Requirements.Trait, Requirements.RETRY_009)]
    [InlineData(5, null, null, 5)]
    [InlineData(5, 30, null, 30)]
    [InlineData(5, null, 10, 10)]
    [InlineData(5, 30, 10, 10)]
    [InlineData(0, null, null, 1)]
    [InlineData(-1, null, null, 1)]
    [InlineData(99999, null, null, 3600)]
    [InlineData(5, null, 0, 1)]
    [InlineData(5, 99999, null, 3600)]
    public void ResolveInterval_EnvOverCliOverConfig_AndClamped(int config, int? cli, int? env, int expected)
    {
        Assert.Equal(expected, RconConnectRetry.ResolveInterval(config, cli, env));
    }

    [Fact]
    [Trait(Requirements.Trait, Requirements.RETRY_009)]
    public void ConfigDefaults_KeepPromptBehaviour()
    {
        var config = new BaseTebexAdapter.TebexConfig();

        Assert.False(config.RconAutoRetry);
        Assert.Equal(RconConnectRetry.DefaultIntervalSeconds, config.RconRetryInterval);
    }

    [Fact]
    [Trait(Requirements.Trait, Requirements.RETRY_009)]
    public void OldConfigFile_WithoutRetryFields_GetsDefaults()
    {
        const string legacyJson =
            "{\"SecretKey\":\"key\",\"RconIp\":\"127.0.0.1\",\"RconPort\":25575,\"RconPassword\":\"pw\"}";

        var config = JsonConvert.DeserializeObject<BaseTebexAdapter.TebexConfig>(legacyJson)!;

        Assert.False(config.RconAutoRetry);
        Assert.Equal(5, config.RconRetryInterval);
    }

    [Fact]
    [Trait(Requirements.Trait, Requirements.RETRY_009)]
    public void ConfigFile_RetryFieldsRoundTrip()
    {
        var config = new BaseTebexAdapter.TebexConfig { RconAutoRetry = true, RconRetryInterval = 30 };

        string json = JsonConvert.SerializeObject(config);
        var loaded = JsonConvert.DeserializeObject<BaseTebexAdapter.TebexConfig>(json)!;

        Assert.Contains("\"RconAutoRetry\":true", json);
        Assert.Contains("\"RconRetryInterval\":30", json);
        Assert.True(loaded.RconAutoRetry);
        Assert.Equal(30, loaded.RconRetryInterval);
    }

    #endregion

    #region RETRY_010 - faulty connection attempts

    [Fact]
    [Trait(Requirements.Trait, Requirements.RETRY_010)]
    public void ThrowingAttempt_CountsAsFailureAndIsRetried()
    {
        var h = new Harness()
            .Then(() => throw new InvalidOperationException("boom"))
            .ThenSucceed();

        Assert.True(h.Run(5, CancellationToken.None));
        Assert.Equal(2, h.Attempts);
        Assert.Contains("RCON connection attempt #2 failed: boom", h.Warn);
    }

    [Fact]
    [Trait(Requirements.Trait, Requirements.RETRY_010)]
    public void NullResult_CountsAsFailureAndIsRetried()
    {
        var h = new Harness().Then(() => null).ThenSucceed();

        Assert.True(h.Run(5, CancellationToken.None));
        Assert.Equal(2, h.Attempts);
        Assert.Contains("RCON connection attempt #2 failed: unknown error", h.Warn);
    }

    [Fact]
    [Trait(Requirements.Trait, Requirements.RETRY_010)]
    public void AlwaysThrowingAttempt_NeverEscapes()
    {
        using var cts = new CancellationTokenSource();
        var h = new Harness();
        for (int i = 0; i < 3; i++)
        {
            h.Then(() => throw new System.Net.Sockets.SocketException(10061));
        }

        int waits = 0;
        bool result = h.Run(5, cts.Token, (delay, token) =>
        {
            if (++waits > 3)
            {
                cts.Cancel();
                return true;
            }

            return false;
        });

        Assert.False(result);
        Assert.Equal(3, h.Attempts);
    }

    [Fact]
    [Trait(Requirements.Trait, Requirements.RETRY_010)]
    public void NullArguments_AreRejected()
    {
        Action<string> log = _ => { };
        Func<Tuple<bool, string>?> connect = () => Ok;

        Assert.Throws<ArgumentNullException>(() =>
            RconConnectRetry.RetryUntilConnected(null!, 5, log, log, CancellationToken.None));
        Assert.Throws<ArgumentNullException>(() =>
            RconConnectRetry.RetryUntilConnected(connect, 5, null!, log, CancellationToken.None));
        Assert.Throws<ArgumentNullException>(() =>
            RconConnectRetry.RetryUntilConnected(connect, 5, log, null!, CancellationToken.None));
    }

    #endregion
}
