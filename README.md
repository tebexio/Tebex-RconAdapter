# RCON Adapter by Tebex

## Overview
The RCON Adapter is a C# console application designed to serve as an intermediary between the Tebex API and game servers lacking adequate plugin support. 

This utility performs various operations to facilitate Tebex interactions with such game servers, enabling Tebex support on games that would otherwise be difficult or impossible.

## Requirements

- Windows OS or a system with Mono support
- .NET runtime

## Key Features

- Connect your Tebex webstore to your game server without the use of plugins.
- Process Tebex transactions and apply commands to your players using the RCON protocol.
- Deploy and manage at scale using included Dockerfile or build and run an executable.

## Installation - Linux

To run in **Linux**, download the latest Linux version from our [Releases](https://github.com/tebexio/Tebex-RconAdapter/releases) page. 

1. Unzip the app.
2. Navigate to the `linux` folder in your unzipped archive.
3. Make the RCON adapter executable with `chmod +x ./Tebex-RCON`
4. Launch with `./Tebex-RCON`.

Example startup command:
```
./TebexRCON --ip=127.0.0.1 --port=12345 --pass=password
```

The app must remain running in the background as it checks periodically with Tebex to execute needed game server commands.

You may also the provided **Dockerfile** to build and deploy the app from source. If using Docker, you must configure launch
arguments via command line or environment variables.

## Installation - Windows

To run on Windows, follow these steps:
1. Download the latest Windows version from our [Releases](https://github.com/tebexio/Tebex-RconAdapter/releases) page ex. `Tebex-RconAdapter-Win-1.1.0.zip`
2. Unzip the archive, open the folder it was unzipped to, and open the `windows` folder.
3. Open a Powershell window here and type `./Tebex-RCON.exe`, then press enter.
4. You will be prompted for your secret key on first startup. You may set your RCON information through any of the configuration options listed below.
5. After setting and verifying your key, the app will attempt to connect to a default RCON server on localhost. If you require a different IP/port combination follow step #6.
6. Open `tebex-config.json` to set your RCON connection's IP, port, and password. Save the file and relaunch `./Tebex-RCON.exe`.
- Note: if you prefer to use command line arguments or environment variables to store your config, see the Configuration section below.

## Configuration

### Command Line Args

You can configure the RCON adapter directly from the command line with these arguments:

```
--key={storeKey}         Your webstore's secret key.

--ip={serverIp}          The game server's IP address

--port={serverPort}      Port for RCON connections on the game server

--pass={password}        Password for your game server's RCON console

--debug                  Show debug logging while running

--rcon-auto-retry        If the game server is offline at startup, keep retrying
                         instead of asking to re-enter your RCON details.
                         Also accepts --rcon-auto-retry=true / --rcon-auto-retry=false

--rcon-retry-interval={seconds}
                         Seconds before the first RCON connection retry (1-3600, default 5)
```

### Environment Variables

You can also configure the RCON adapter to use environment variables at launch. **Any environment variables that are
set below take precedence** over any value previously set in the config file or via command line.

Available environment variables:
- RCON_ADAPTER_KEY
- RCON_ADAPTER_HOST        
- RCON_ADAPTER_PORT         
- RCON_ADAPTER_PASSWORD
- RCON_ADAPTER_AUTORETRY      (`true`/`false`, see [Waiting for the game server](#waiting-for-the-game-server))
- RCON_ADAPTER_RETRYINTERVAL  (seconds, 1-3600)

### Config File
A configuration file `tebex-config.json` will be created on first startup. Below is a sample configuration. The app will begin a guided wizard to generate the appropriate config for you.

```json
{
  "SecretKey": "YOUR_TEBEX_SECRET_KEY",
  "RconIp": "127.0.0.1",
  "RconPort": 25565,
  "RconPassword": "YOUR_RCON_PASSWORD",
  "RconAutoRetry": false,
  "RconRetryInterval": 5
}
```

Config files created by older versions don't contain `RconAutoRetry` or `RconRetryInterval`. Add them by hand if you
want to change them; when missing, the defaults shown above are used.

### Waiting for the game server

If the adapter can't reach your RCON server when it starts (for example the game server is still booting), it normally
asks: `Would you like to re-enter your RCON server information? [Y/N]`.

To keep retrying instead, enable automatic retry with any one of:
- `"RconAutoRetry": true` in `tebex-config.json`
- the `--rcon-auto-retry` command line flag
- the `RCON_ADAPTER_AUTORETRY=true` environment variable

The prompt is also skipped automatically, and the adapter retries, whenever nobody could answer it: when console input
isn't interactive (systemd services, Docker without `-it`, piped input) or when `RCON_ADAPTER_SERVICEMODE=true` is set.

While retrying, the adapter waits `RconRetryInterval` seconds (default 5) before the first retry and doubles the wait
after each failure, up to 60 seconds (or your interval, if it's longer than 60). Every attempt and its error is logged.
It retries until it connects; press `Ctrl+C` to stop (press it again to quit immediately if an attempt is stuck
waiting on the network). Wrong RCON credentials are retried too, so check the logged error if it never connects.

For these retry options, environment variables take precedence over command line arguments, which take precedence
over the config file. Command line and environment values are not written back to `tebex-config.json`.


### Running without a console

When console input is closed (for example Docker without `-i`, or stdin redirected from `/dev/null`), the adapter logs
`Console input closed, so console commands are unavailable` and keeps running without using any CPU while idle. Stop
the process to exit.

## Running Tests

Tests live in `Tebex-RCON.Tests` (part of `Tebex-RCON.sln`, targets .NET 10) and are tagged with the requirement they
cover (see `Requirements.cs`). A traceability test fails if any test has no requirement or any requirement has no test.

```
dotnet test Tebex-RCON.sln
dotnet test Tebex-RCON.sln --filter Requirement=RETRY_001
```

The ARK and startup retry tests run the adapter against a fake ARK RCON server in a child process and take about a
minute and a half.

## Contributions
We welcome contributions from the community. Please refer to the `CONTRIBUTING.md` file for more details. By submitting code to us, you agree to the terms set out in the `CONTRIBUTING.md` file

## Support
This repository is only used for developers to submit bug reports and pull requests. If you have found a bug, please open an issue here.

If you are a user requiring support for Tebex, please contact us at https://www.tebex.io/contact
