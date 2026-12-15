# rift-voice

> Proximity voice chat for League of Legends custom games.  
> The closer you are to another player, the louder they sound.

Built with C# Avalonia + ASP.NET Core SignalR.

## How it works

Each player runs the app alongside League of Legends. Your position is detected from your minimap and sent to a shared server. The server calculates distances between all players in real time and adjusts audio volumes accordingly — invisible champions (Shaco, Evelynn) can still be heard if they're nearby.

## Features

- Proximity-based voice — volume scales with in-game distance
- Fog of war aware — invisible champions can still be heard nearby
- Calibration overlay — adjust minimap region directly over the game
- Self-hostable server — run on your machine or homelab
- TOS-safe — no memory reading, uses Riot's official Live Client API

## Getting started
```bash
# Server
cd LoLProximityChat.Server
dotnet run

# Client
cd LoLProximityChat.App
dotnet run
```

On first launch open the settings (gear), click **Recalibrate** next to Minimap and adjust the rectangle over your minimap.

## Discord setup

Volumes are applied through Discord's local RPC, which needs a Discord application.

1. Create an application in the [Discord Developer Portal](https://discord.com/developers/applications). Note its **client ID** and **client secret** (OAuth2 page).
2. Under **OAuth2 → Redirects**, add the redirect URI the server will use (default `http://localhost`).
3. Under **App Testers**, add every player. The `rpc` and `rpc.voice.read` scopes are restricted, so only testers can authorize the app.
4. Set the client ID on each player's machine: the client reads `DiscordClientId` from its config file (see below). It must match the server's `DISCORD_CLIENT_ID`.
5. In the app, open **🎙 Audio** and enter your Discord **username** (e.g. `gslastplayer`), not your display name, then click **Sauvegarder**.

Discord must be running when the client connects; it shows an authorization prompt on first use.

### Server environment variables

| Variable | Default | Purpose |
|---|---|---|
| `PORT` | `5128` | HTTP port, bound on `0.0.0.0` |
| `DISCORD_CLIENT_ID` | — | Discord application client ID |
| `DISCORD_CLIENT_SECRET` | — | Discord application client secret |
| `DISCORD_REDIRECT_URI` | `http://localhost` | Must match a redirect declared in the portal |

The Discord values can also come from configuration keys `Discord:ClientId`, `Discord:ClientSecret` and `Discord:RedirectUri`; environment variables take precedence. The server refuses to start if the client ID or secret is missing.

Run the server locally (`dotnet run` in `LoLProximityChat.Server`) or deploy it to any host that sets `PORT`, such as Railway.

### Client server URL

The client connects to `AppConfig.ServerUrl`, default `https://lol-proxchat-production.up.railway.app`. To use your own server, open **🎙 Audio**, change **Serveur → URL** (e.g. `http://localhost:5128`), click **Sauvegarder** and restart the app.

Settings are stored in `%APPDATA%\LoLProximityChat\config.json` (`ServerUrl`, `MyDiscordUsername`, `DiscordClientId`, minimap calibration). The file is created on the first save; edit `DiscordClientId` there by hand.

## Testing without League

**Test mode.** When no game is running, click **🧪 Mode test** in the main window. The client joins room `TEST` and sends a fixed position at the map center (7400, 7400) every second. Your player name is your saved Discord username, or your Windows user name if none is set. Click **■ Stop test** to leave the room and reset Discord volumes to 100 %.

**FakePlayer.** A console client that joins a room and moves around:

```bash
cd LoLProximityChat.FakePlayer
dotnet run -- --discord <their Discord username>
```

| Option | Default |
|---|---|
| `--server <url>` | `https://lol-proxchat-production.up.railway.app` |
| `--room <id>` | `TEST` |
| `--name <LoL name>` | `FakePlayer#TEST` |
| `--discord <Discord username>` | empty |

It starts at (7227, 7400), next to the test-mode position. Keys: `R` / `E` move 500 units closer to / farther from the test-mode position, `M` back to the center, `F` far away (out of range), `Q` quit. Volumes received from the server are printed.

To hear a volume change, `--discord` must be the username of someone in your current Discord voice channel, and both sides must use the same `--server` and room. Volume falls linearly to 0 at 3500 units.

## Screenshots

<!-- TODO -->

## Credits

Champion classifier model by [danthi123](https://github.com/danthi123/LoLProxyChat) — used for minimap champion identification.

## License

MIT
