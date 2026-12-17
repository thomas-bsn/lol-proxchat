# VoiceProof (#42)

Throwaway console app: proves that SIPSorcery (WebRTC) + NAudio (mic, speakers) + Concentus (Opus) carry voice between two Windows PCs. Not shipped.

## Build (on each Windows PC)

```
dotnet publish LoLProximityChat.VoiceProof -c Release -r win-x64 --self-contained -o voiceproof
```

Then run `voiceproof\VoiceProof.exe` from a terminal. Use headphones, or you hear the echo of the other side.

## Test 1: two networks

1. PC A (home connection): `VoiceProof offer`. It prints a long line: send it to B (Discord, mail…).
2. PC B (phone 4G share): `VoiceProof answer`, paste A's line. It prints an answer: send it back to A.
3. A pastes the answer. Both consoles show `connected`, you hear each other.
4. Press `0`..`9` (0 to 90 %) and `f` (100 %) while the other talks: the volume must change with no click.
5. Every 5 s: CPU, RAM, packets received and lost, buffer (latency added by playback).

Latency by ear: one says "top" while clapping, on a call with a phone in parallel… or simpler: note if the conversation feels laggy.

If it stays on `checking` then `failed`: the networks block peer to peer, which is what TURN (#44) fixes. Note it.

## Test 1 alone: Windows PC + a Mac (or any machine) as echo

The other side can be a Mac or a Linux box with no sound: it sends your voice back, so you hear yourself one round trip later (that delay = the latency).

1. On the Mac, install the .NET 8 SDK (https://dotnet.microsoft.com/download/dotnet/8.0), clone the repo (branch `dev`), put it on the phone's 5G share.
2. PC (home connection): `VoiceProof offer`, send the line to the Mac.
3. Mac: `dotnet run --project LoLProximityChat.VoiceProof -- echo`, paste the offer, send the answer back to the PC.
4. Speak on the PC: you hear yourself with a delay. Under ~300 ms round trip is fine for voice. The PC prints losses and CPU, the Mac prints how many packets it echoed.

## Test 2: 9 incoming streams

`VoiceProof load 9` on one PC: 9 local WebRTC connections, each carrying your mic, decoded and mixed. You hear yourself (9 times, mixed). Note the CPU and RAM lines.

## Results (to copy into #42)

| | value |
|---|---|
| Networks (A / B) | |
| Connected? | |
| Quality (1-5), lag felt | |
| Losses after 2 min | |
| Volume change: click? | |
| `load 9`: CPU / RAM | |
