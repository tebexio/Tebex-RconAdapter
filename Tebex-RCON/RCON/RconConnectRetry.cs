using System.Globalization;
using Tebex.Util;

namespace Tebex.RCON;

/// <summary>
/// Decides whether the adapter should prompt the user to re-enter RCON details after a failed startup connection, or
/// keep retrying the connection on its own. Also implements the retry loop and its backoff schedule.
/// </summary>
public static class RconConnectRetry
{
    /// <summary>Default seconds to wait before the first retry.</summary>
    public const int DefaultIntervalSeconds = 5;

    /// <summary>Smallest allowed retry interval. Prevents a hot retry loop.</summary>
    public const int MinIntervalSeconds = 1;

    /// <summary>Largest allowed retry interval (1 hour).</summary>
    public const int MaxIntervalSeconds = 3600;

    /// <summary>Backoff stops growing at this many seconds, unless the configured interval is already larger.</summary>
    public const int BackoffCapSeconds = 60;

    /// <summary>
    /// Returns why the re-enter prompt should be skipped in favour of retrying, or null if the prompt should be shown.
    /// </summary>
    /// <param name="autoRetryEnabled">The resolved RconAutoRetry option.</param>
    /// <param name="inputRedirected">True if stdin is not an interactive console.</param>
    /// <param name="serviceMode">True if RCON_ADAPTER_SERVICEMODE is set.</param>
    public static string? GetSkipPromptReason(bool autoRetryEnabled, bool inputRedirected, bool serviceMode)
    {
        if (autoRetryEnabled)
        {
            return "automatic RCON retry is enabled";
        }

        if (serviceMode)
        {
            return "running in service mode";
        }

        if (inputRedirected)
        {
            return "console input is not interactive";
        }

        return null;
    }

    /// <summary>
    /// True if the adapter should retry automatically instead of blocking on the re-enter prompt.
    /// </summary>
    public static bool ShouldSkipPrompt(bool autoRetryEnabled, bool inputRedirected, bool serviceMode)
    {
        return GetSkipPromptReason(autoRetryEnabled, inputRedirected, serviceMode) != null;
    }

    /// <summary>
    /// Clamps a retry interval into [<see cref="MinIntervalSeconds"/>, <see cref="MaxIntervalSeconds"/>].
    /// </summary>
    public static int NormalizeInterval(int seconds)
    {
        return Math.Clamp(seconds, MinIntervalSeconds, MaxIntervalSeconds);
    }

    /// <summary>
    /// Parses a retry interval from a command line argument or environment variable.
    /// </summary>
    /// <returns>The clamped interval in seconds, or null if the value is empty or not a whole number.</returns>
    public static int? ParseInterval(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (!int.TryParse(value.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var seconds))
        {
            return null;
        }

        return NormalizeInterval(seconds);
    }

    /// <summary>
    /// Parses an on/off flag from a command line argument or environment variable.
    /// </summary>
    /// <returns>True or false for recognised values (see <see cref="Intent"/>), null if empty or unrecognised.</returns>
    public static bool? ParseFlag(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (Intent.IsTruthy(value))
        {
            return true;
        }

        if (Intent.IsFalsy(value))
        {
            return false;
        }

        return null;
    }

    /// <summary>
    /// Resolves the auto-retry flag. Environment variable beats command line, which beats the config file.
    /// </summary>
    public static bool ResolveFlag(bool configValue, bool? cliValue, bool? envValue)
    {
        return envValue ?? cliValue ?? configValue;
    }

    /// <summary>
    /// Resolves the retry interval. Environment variable beats command line, which beats the config file. The result is
    /// always clamped to the allowed range.
    /// </summary>
    public static int ResolveInterval(int configValue, int? cliValue, int? envValue)
    {
        return NormalizeInterval(envValue ?? cliValue ?? configValue);
    }

    /// <summary>
    /// Gets how long to wait after a number of failed connection attempts. The first wait is the interval, then it
    /// doubles after each failure until it reaches max(interval, <see cref="BackoffCapSeconds"/>).
    /// </summary>
    /// <param name="failedAttempts">How many attempts have failed so far (1 or more).</param>
    /// <param name="intervalSeconds">The configured retry interval; clamped before use.</param>
    public static TimeSpan GetRetryDelay(int failedAttempts, int intervalSeconds)
    {
        int interval = NormalizeInterval(intervalSeconds);
        int cap = Math.Max(interval, BackoffCapSeconds);

        // interval <= 3600 fits in 12 bits, so shifting by at most 30 cannot overflow a long
        // (long) so failedAttempts - 1 can't wrap around at int.MinValue
        int exponent = (int)Math.Clamp((long)failedAttempts - 1, 0, 30);
        long delay = (long)interval << exponent;

        return TimeSpan.FromSeconds(Math.Min(delay, cap));
    }

    /// <summary>
    /// Retries a connection until it succeeds or <paramref name="cancellationToken"/> is cancelled. Call this after the
    /// first attempt has already failed; the first retry is therefore attempt #2. Each retry waits first, so the loop
    /// can never spin hot. There is no attempt limit.
    /// </summary>
    /// <param name="attemptConnect">Makes one connection attempt. Returns (true, "") on success or (false, error).
    /// Exceptions count as a failed attempt.</param>
    /// <param name="intervalSeconds">The configured retry interval, see <see cref="GetRetryDelay"/>.</param>
    /// <param name="logInfo">Receives the success and cancellation messages.</param>
    /// <param name="logWarn">Receives a message before each attempt and after each failure.</param>
    /// <param name="cancellationToken">Stops the loop, including during a wait.</param>
    /// <param name="wait">Waits for the delay; returns true if cancelled. Defaults to waiting on the token.</param>
    /// <returns>True once connected, false if cancelled.</returns>
    public static bool RetryUntilConnected(Func<Tuple<bool, string>?> attemptConnect, int intervalSeconds,
        Action<string> logInfo, Action<string> logWarn, CancellationToken cancellationToken,
        Func<TimeSpan, CancellationToken, bool>? wait = null)
    {
        ArgumentNullException.ThrowIfNull(attemptConnect);
        ArgumentNullException.ThrowIfNull(logInfo);
        ArgumentNullException.ThrowIfNull(logWarn);
        wait ??= new Func<TimeSpan, CancellationToken, bool>(WaitForDelay);

        int failedAttempts = 1; // the initial attempt made by the caller
        while (!cancellationToken.IsCancellationRequested)
        {
            int attempt = failedAttempts + 1;
            TimeSpan delay = GetRetryDelay(failedAttempts, intervalSeconds);
            logWarn($"Retrying RCON connection in {delay.TotalSeconds:0}s (attempt #{attempt}). Press Ctrl+C to stop.");

            if (wait(delay, cancellationToken) || cancellationToken.IsCancellationRequested)
            {
                break;
            }

            Tuple<bool, string>? result;
            try
            {
                result = attemptConnect();
            }
            catch (Exception e)
            {
                result = new Tuple<bool, string>(false, e.Message);
            }

            if (result != null && result.Item1)
            {
                logInfo($"RCON connection established on attempt #{attempt}.");
                return true;
            }

            string error = result == null || string.IsNullOrWhiteSpace(result.Item2) ? "unknown error" : result.Item2;
            logWarn($"RCON connection attempt #{attempt} failed: {error}");
            failedAttempts++;
        }

        logInfo("RCON connection retries cancelled.");
        return false;
    }

    /// <summary>
    /// Blocks for the given delay, waking early if the token is cancelled.
    /// </summary>
    /// <returns>True if cancelled.</returns>
    private static bool WaitForDelay(TimeSpan delay, CancellationToken cancellationToken)
    {
        return cancellationToken.WaitHandle.WaitOne(delay);
    }
}
