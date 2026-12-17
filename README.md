# rift-voice

> Proximity voice chat for League of Legends custom games.  
> The closer you are to another player, the louder they sound.

Built with C# Avalonia + ASP.NET Core SignalR.

## How it works

Each player runs the app alongside League of Legends. Your position is detected from your minimap and sent to a shared server. The server calculates distances between all players in real time; the players' voices go peer to peer (WebRTC), each one at the volume the server computed — invisible champions (Shaco, Evelynn) can still be heard if they're nearby.

## Features

- Proximity-based voice — volume scales with in-game distance
- Distance only: a champion hidden by fog of war or a brush can still be heard nearby (see [docs/compliance.md](docs/compliance.md))
- Calibration overlay — adjust minimap region directly over the game
- Self-hostable server — run on your machine or homelab
- No memory reading, no injection, no automation: Riot's local APIs and a capture of the minimap only (see [docs/compliance.md](docs/compliance.md))

## Getting started
```bash
# Server
cd LoLProximityChat.Server
dotnet run

# Client
cd LoLProximityChat.App
dotnet run
```

On first launch the app asks for your mic (Windows' default is preselected) and the mode: push-to-talk (V) or voice detection. If the minimap is not found, open the settings (gear), click **Recalibrate** next to Minimap and adjust the rectangle over your minimap.

No account is needed: players are known by their Riot ID. While you wait in a custom lobby, the app lists its players and shows who has Rift Voice open.

## Server

### Server environment variables

| Variable | Default | Purpose |
|---|---|---|
| `PORT` | `5128` | HTTP port, bound on `0.0.0.0` |
| `ADMIN_USERNAME`, `ADMIN_PASSWORD` | — | Sign-in of the dashboard at `/admin`; without both, `/admin` answers 404 |
| `DATA_DIR` | `/data` in the image | Game history (`riftvoice.db`, SQLite, kept 30 days) and admin session keys |
| `APP_VERSION` | set by CI | Shown on the dashboard (`sha-<commit>`) |
| `TURN_SECRET` | — | Secret shared with coturn (`static-auth-secret`); without it coturn does not start and the voice gets STUN only |
| `TURN_HOST` | the box's public IP | Public name or IP of the relay; empty: the server finds the box's public IPv4 itself (asked to Cloudflare, `1.1.1.1/cdn-cgi/trace`, every hour) |
| `TURN_URLS` | — | Overrides `TURN_HOST`: comma-separated TURN addresses given to players, e.g. `turn:host:3478?transport=udp,turn:host:3478?transport=tcp` |
| `TURN_METRICS_URL` | — | coturn's Prometheus metrics, for the relay card of `/admin` (set by docker-compose) |

Run the server locally (`dotnet run` in `LoLProximityChat.Server`), or with the image `ghcr.io/thomas-bsn/riftvoice-server:latest` that CI publishes on every push to `main` (`docker-compose.yml`, port 8080, a volume on `/data`).

### TURN relay (strict NATs)

Players talk peer to peer; when a strict NAT (often 4G/5G) blocks that, their audio goes through a coturn relay on the box. The server gives each player in a room temporary TURN credentials, valid one day (coturn `use-auth-secret`, the scheme of LoLProxChat's `server/src/turn.ts`).

On Forgeyard, `docker-compose.yml` already has a `coturn` service next to the server:

1. Set the project variable `TURN_SECRET` (e.g. `openssl rand -hex 32`). `TURN_HOST` is optional: without it the server finds the box's public IP itself (if set, a name behind Cloudflare's proxy won't work: TURN is not HTTP).
2. On the router, forward to the box: **3478 UDP and TCP**, and **49160-49200 UDP** (relayed audio).
3. Redeploy. coturn runs on the host network and announces the box's public IP by itself.

Without `TURN_SECRET`, coturn prints `TURN_SECRET unset: no relay, STUN only` and stays stopped (it would otherwise be an open relay); the server still runs, with STUN only. The relay refuses to reach private and link-local addresses (LAN, carrier-grade NAT, IPv6 `fc00::/7` and `fe80::/10`). TURN credentials go only to a player whose room has someone else in it; room codes are not secret, so anyone with the app can use the relay.

The dashboard does not show relayed traffic: it goes through coturn, not the server.

### Admin dashboard

`https://<server>/admin`, after signing in with `ADMIN_USERNAME` / `ADMIN_PASSWORD`:

- **Live**: server health (connections, messages per second, protocol, version, uptime), CPU and memory of the server and the machine (amber at 70 %, red at 90 %), the rooms newest first with their players by team, and a search by Riot ID or champion.
- **A room** opens in its own window: both teams (champion, alive or dead) and its live log, with joins, deaths and every volume computed. The log shows distances, so it never leaves `/admin`.
- **History**: the games of the last 30 days, with a search.

Lists show 5, 10, 25 or 50 per page. Player coordinates are never shown.

### Client server URL

The Release build always connects to `https://riftvoice.thomas-forge.dev`. The Debug build defaults to `http://localhost:5128` and lets you change the server in its settings.

Settings are stored in `%APPDATA%\LoLProximityChat\config.json` (`ServerUrl`, `MicDeviceId`, `VoiceMode`, `PushToTalkKey`, minimap calibration). The first launch screen creates it.

## Testing without League

**Test mode.** When no game is running, click **🧪 Mode test** in the main window. The client joins room `TEST` and sends a fixed position at the map center (7400, 7400) every second. Your player name is your Riot ID if the League client is open, else your Windows user name. Click **■ Stop test** to leave the room.

**FakePlayer.** A console client that joins a room and moves around:

```bash
cd LoLProximityChat.FakePlayer
dotnet run -- --name "Bot#TEST"
```

| Option | Default |
|---|---|
| `--server <url>` | `http://localhost:5128` |
| `--room <id>` | `TEST` |
| `--name <LoL name>` | `FakePlayer#TEST` |
| `--champion <Data Dragon key>` | `Garen` |
| `--team ORDER\|CHAOS` | `CHAOS` |

It starts at (7227, 7400), next to the test-mode position. Keys: `R` / `E` move 500 units closer to / farther from the test-mode position, `M` back to the center, `F` far away (out of range), `D` dead / alive, `Q` quit. Volumes received from the server are printed.

It has no voice: it shows the volumes the server computes. Both sides must use the same `--server` and room. Volume stays at 100 % up to 900 units, then fades to 0 at 1350 units (a champion's sight range).

## Screenshots

<!-- TODO -->

## Credits

Rift Voice is built on the work of [LoLProxChat](https://github.com/danthi123/LoLProxChat) by [danthi123](https://github.com/danthi123), licensed under AGPL-3.0:

- **The idea**: proximity voice chat for League of Legends custom games, driven by the minimap.
- **The champion classifier**: `champion_classifier.onnx` and `champion_labels.json` (in `LoLProximityChat.App/Core/Models/`) come from its [`models/`](https://github.com/danthi123/LoLProxChat/tree/main/models) folder.
- **Methods**: where Rift Voice ports one of its solutions, the source file says so (file and version).

## Riot Games

Rift Voice isn't endorsed by Riot Games and doesn't reflect the views or opinions of Riot Games or anyone officially involved in producing or managing Riot Games properties. Riot Games, and all associated properties are trademarks or registered trademarks of Riot Games, Inc.

What the app does and doesn't do, against Riot's third-party rules: [docs/compliance.md](docs/compliance.md).

## License

[AGPL-3.0](LICENSE), the license of LoLProxChat, whose model Rift Voice ships. You may use, copy and modify Rift Voice; if you distribute it or run a modified server for others, you must publish your source under the same license.
