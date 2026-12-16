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
| `ADMIN_USERNAME`, `ADMIN_PASSWORD` | — | Sign-in of the dashboard at `/admin`; without both, `/admin` answers 404 |
| `DATA_DIR` | `/data` in the image | Game history (`riftvoice.db`, SQLite, kept 30 days) and admin session keys |
| `APP_VERSION` | set by CI | Shown on the dashboard (`sha-<commit>`) |
| `TURN_SECRET` | — | Secret shared with coturn (`static-auth-secret`); without it the voice gets STUN only |
| `TURN_URLS` | — | Comma-separated TURN addresses given to players, e.g. `turn:host:3478?transport=udp,turn:host:3478?transport=tcp` |

The Discord values can also come from configuration keys `Discord:ClientId`, `Discord:ClientSecret` and `Discord:RedirectUri`; environment variables take precedence. The server refuses to start if the client ID or secret is missing.

Run the server locally (`dotnet run` in `LoLProximityChat.Server`), or with the image `ghcr.io/thomas-bsn/riftvoice-server:latest` that CI publishes on every push to `main` (`docker-compose.yml`, port 8080, a volume on `/data`).

### TURN relay (strict NATs)

Players talk peer to peer; when a strict NAT (often 4G/5G) blocks that, their audio goes through a coturn relay on the box. The server gives each player in a room temporary TURN credentials, valid one day (coturn `use-auth-secret`, the scheme of LoLProxChat's `server/src/turn.ts`).

On Forgeyard, `docker-compose.yml` already has a `coturn` service next to the server:

1. Set the project variables `TURN_SECRET` (e.g. `openssl rand -hex 32`) and `TURN_HOST` (the box's public name or IP, not behind Cloudflare's proxy: TURN is not HTTP).
2. On the router, forward to the box: **3478 UDP and TCP**, and **49160-49200 UDP** (relayed audio).
3. Redeploy. coturn runs on the host network and announces the box's public IP by itself.

The dashboard does not show relayed traffic: it goes through coturn, not the server.

### Admin dashboard

`https://<server>/admin`, after signing in with `ADMIN_USERNAME` / `ADMIN_PASSWORD`:

- **Live**: server health (connections, messages per second, protocol, version, uptime), CPU and memory of the server and the machine (amber at 70 %, red at 90 %), the rooms newest first with their players by team, and a search by Riot ID, Discord name or champion.
- **A room** opens in its own window: both teams (champion, Discord, alive or dead) and its live log, with joins, deaths and every volume computed. The log shows distances, so it never leaves `/admin`.
- **History**: the games of the last 30 days, with a search.

Lists show 5, 10, 25 or 50 per page. Player coordinates are never shown.

### Client server URL

The Release build always connects to `https://riftvoice.thomas-forge.dev`. The Debug build defaults to `http://localhost:5128` and lets you change the server in its settings.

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
| `--server <url>` | `http://localhost:5128` |
| `--room <id>` | `TEST` |
| `--name <LoL name>` | `FakePlayer#TEST` |
| `--discord <Discord username>` | empty |
| `--champion <Data Dragon key>` | `Garen` |
| `--team ORDER\|CHAOS` | `CHAOS` |

It starts at (7227, 7400), next to the test-mode position. Keys: `R` / `E` move 500 units closer to / farther from the test-mode position, `M` back to the center, `F` far away (out of range), `D` dead / alive, `Q` quit. Volumes received from the server are printed.

To hear a volume change, `--discord` must be the username of someone in your current Discord voice channel, and both sides must use the same `--server` and room. Volume stays at 100 % up to 900 units, then fades to 0 at 1350 units (a champion's sight range).

## Screenshots

<!-- TODO -->

## Credits

Rift Voice is built on the work of [LoLProxChat](https://github.com/danthi123/LoLProxChat) by [danthi123](https://github.com/danthi123), licensed under AGPL-3.0:

- **The idea**: proximity voice chat for League of Legends custom games, driven by the minimap.
- **The champion classifier**: `champion_classifier.onnx` and `champion_labels.json` (in `LoLProximityChat.App/Core/Models/`) come from its [`models/`](https://github.com/danthi123/LoLProxChat/tree/main/models) folder.
- **Methods**: where Rift Voice ports one of its solutions, the source file says so (file and version).

## License

[AGPL-3.0](LICENSE), the license of LoLProxChat, whose model Rift Voice ships. You may use, copy and modify Rift Voice; if you distribute it or run a modified server for others, you must publish your source under the same license.
