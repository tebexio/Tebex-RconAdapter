using Tebex.Adapters;
using Tebex.API;
using Tebex.RCON;
using Tebex.RCON.Protocol;
using Tebex.Util;

// Init startup variables
TebexRconAdapter adapter = new TebexRconAdapter();
var startupKey = "";
var startupHost = "";
var startupPort = "";
var startupPass = "";
var startupDebug = "false";
bool? startupAutoRetry = null;
int? startupRetryInterval = null;

// Set up handler for exit so plugin events are emptied on any exit
AppDomain.CurrentDomain.ProcessExit += TebexRconAdapter.OnProcessExit;

// Convert command line arguments to a list
List<string> arguments = args.ToList();

// Determine if any command line args have been set
foreach (var arg in arguments)
{
    if (arg.Contains("--key="))
    {
        startupKey = arg.Split("--key=")[1].Trim();
    }
    
    else if (arg.Contains("--host="))
    {
        startupHost = arg.Split("--host=")[1].Trim();
    }
    
    else if (arg.Contains("--port="))
    {
        startupPort = arg.Split("--port=")[1].Trim();
    }
    
    else if (arg.Contains("--pass="))
    {
        startupPass = arg.Split("--pass=")[1].Trim();
    }

    else if (arg == "--rcon-auto-retry")
    {
        startupAutoRetry = true;
    }

    else if (arg.StartsWith("--rcon-auto-retry="))
    {
        startupAutoRetry = RconConnectRetry.ParseFlag(arg.Split("--rcon-auto-retry=")[1]);
        if (startupAutoRetry == null)
        {
            Console.WriteLine($"Invalid value for --rcon-auto-retry: '{arg}'. Expected true or false.");
        }
    }

    else if (arg.StartsWith("--rcon-retry-interval="))
    {
        startupRetryInterval = RconConnectRetry.ParseInterval(arg.Split("--rcon-retry-interval=")[1]);
        if (startupRetryInterval == null)
        {
            Console.WriteLine($"Invalid value for --rcon-retry-interval: '{arg}'. Expected a number of seconds.");
        }
    }

    else if (arg.Contains("help")) // Stop on help, it will be printed later after we get env vars
    {
        break;
    }
    
    else
    {
        Console.WriteLine($"Unrecognized argument: '{arg}'");
    }
}

// Determine if any environment variables have been set
var envKey = Environment.GetEnvironmentVariable("RCON_ADAPTER_KEY");
var envHost = Environment.GetEnvironmentVariable("RCON_ADAPTER_HOST");
var envPort = Environment.GetEnvironmentVariable("RCON_ADAPTER_PORT");
var envPass = Environment.GetEnvironmentVariable("RCON_ADAPTER_PASSWORD");
var envDebug = Environment.GetEnvironmentVariable("RCON_ADAPTER_DEBUGMODE");
var envIsService = Environment.GetEnvironmentVariable("RCON_ADAPTER_SERVICEMODE");
var envAutoRetry = Environment.GetEnvironmentVariable("RCON_ADAPTER_AUTORETRY");
var envRetryInterval = Environment.GetEnvironmentVariable("RCON_ADAPTER_RETRYINTERVAL");

// Unset or unparseable env values fall back to the command line / config file
var parsedEnvAutoRetry = RconConnectRetry.ParseFlag(envAutoRetry);
var parsedEnvRetryInterval = RconConnectRetry.ParseInterval(envRetryInterval);
if (!string.IsNullOrWhiteSpace(envAutoRetry) && parsedEnvAutoRetry == null)
{
    Console.WriteLine($"Ignoring invalid RCON_ADAPTER_AUTORETRY value '{envAutoRetry}'. Expected true or false.");
}
if (!string.IsNullOrWhiteSpace(envRetryInterval) && parsedEnvRetryInterval == null)
{
    Console.WriteLine($"Ignoring invalid RCON_ADAPTER_RETRYINTERVAL value '{envRetryInterval}'. Expected a number of seconds.");
}

// Prefer environment variables over program arguments
if (envKey != null)
{
    startupKey = envKey;
}

if (envHost != null)
{
    startupHost = envHost;
}

if (envPort != null)
{
    startupPort = envPort;
}

if (envPass != null)
{
    startupPass = envPass;
}

if (envDebug != null)
{
    startupDebug = envDebug;
}

// Check if user is asking for help
if (arguments.Contains("help"))
{
    Console.WriteLine(Ansi.Blue("Tebex RCON Adapter " + TebexRconAdapter.Version + " | https://tebex.io/"));
    Console.WriteLine();
    Console.WriteLine("Example startup command: ");
    Console.WriteLine(Ansi.Blue("  ./TebexRCON --ip=127.0.0.1 --port=12345 --pass=password"));
    Console.WriteLine();
    Console.WriteLine("Arguments may also be provided with environment variables or set in the app's config file.");
    Console.WriteLine();
    Console.WriteLine(Ansi.Purple("Command-line arguments: "));
    Console.WriteLine(" --key={storeKey}         Your webstore's secret key.");
    Console.WriteLine(" --ip={serverIp}          The game server's IP address");
    Console.WriteLine(" --port={serverPort}      Port for RCON connections on the game server");
    Console.WriteLine(" --pass={password}        Password for your game server's RCON console");
    Console.WriteLine(" --rcon-retry-interval={seconds}");
    Console.WriteLine("                          Seconds before the first RCON connection retry (1-3600, default 5)");
    Console.WriteLine("");
    Console.WriteLine(Ansi.Purple("Startup flags: "));
    Console.WriteLine(" --debug                  Show debug logging while running");
    Console.WriteLine(" --rcon-auto-retry        If the game server is offline at startup, keep retrying instead of");
    Console.WriteLine("                          asking to re-enter RCON details");
    Console.WriteLine("");
    Console.WriteLine(Ansi.Purple("Environment Variables:"));
    Console.WriteLine(Ansi.Underline("These override any program arugments or configuration values."));
    Console.WriteLine($" - RCON_ADAPTER_KEY          {envKey ?? "unset"} ");
    Console.WriteLine($" - RCON_ADAPTER_HOST         {envHost ?? "unset"} ");
    Console.WriteLine($" - RCON_ADAPTER_PORT         {envPort ?? "unset"} ");
    Console.WriteLine($" - RCON_ADAPTER_PASSWORD     {envPass ?? "unset"} ");
    Console.WriteLine($" - RCON_ADAPTER_AUTORETRY    {envAutoRetry ?? "unset"} ");
    Console.WriteLine($" - RCON_ADAPTER_RETRYINTERVAL {envRetryInterval ?? "unset"} ");
    Console.WriteLine("");
    return;
}

if (arguments.Contains("--debug"))
{
    startupDebug = "true";
}

// Initialize the adapter's protocol and plugin type, then the API will initialize and boot the adapter.
adapter.SetStartupArguments(startupKey, startupHost, startupPort, startupPass, startupDebug);
adapter.SetConnectRetryOptions(startupAutoRetry, parsedEnvAutoRetry, startupRetryInterval, parsedEnvRetryInterval,
    envIsService == "true");
TebexApi.Instance.InitAdapter(adapter);

// Transition to command line input. The adapter's timers run on their own threads; this thread only reads commands.
var stopReason = ConsoleCommandLoop.Run(Console.In, envIsService == "true",
    () => Console.Write(Ansi.Blue("Tebex>> ")),
    input =>
    {
        if (input == "clear" || input == "cls")
        {
            Console.Clear();
            return;
        }

        if (input.StartsWith("tebex."))
        {
            adapter.HandleTebexCommand(input);
            return;
        }

        // Pass through any input to the underlying RCON connection
        RconConnection rcon = adapter.GetRcon();
        if (rcon.Polls()) // polling connections will continually output received data to log, so we won't try to receive next and get stuck.
        {
            var command = rcon.Send(input);
            adapter.LogInfo(command.ToString());
        }
        else //non-polling connections we can sequentially send and receive packets
        {
            RconPacket command, response;
            lock (rcon.SyncRoot)
            {
                command = rcon.Send(input);
                response = rcon.ReceiveNext();
            }

            adapter.LogInfo(command.ToString());
            adapter.LogInfo(response.ToString());
        }
    });

if (stopReason == ConsoleCommandLoop.StopReason.Exit)
{
    return;
}

if (stopReason == ConsoleCommandLoop.StopReason.EndOfInput)
{
    adapter.LogInfo("Console input closed, so console commands are unavailable. The adapter keeps running; stop the process or press Ctrl+C to exit.");
}

// Service mode or no console: keep the process alive for the adapter's threads without using any CPU.
Thread.Sleep(Timeout.Infinite);
