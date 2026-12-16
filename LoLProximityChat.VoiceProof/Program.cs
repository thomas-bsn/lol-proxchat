// #42 voice proof: two machines talk peer to peer over WebRTC (SIPSorcery), mic and speakers via NAudio, Opus via Concentus.
// No signaling server: the offer and the answer are copy-pasted between the two consoles (see README.md).
using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using Concentus;
using Concentus.Enums;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using SIPSorcery.Net;
using SIPSorceryMedia.Abstractions;

const int Rate = 48000, Frame = 960; // 20 ms of mono 48 kHz, the Opus frame WebRTC expects

var mode = args.FirstOrDefault() ?? "";
if (mode is not ("offer" or "answer" or "load" or "echo"))
{
    Console.WriteLine("VoiceProof offer | answer | echo | load [n=9]");
    return;
}

if (mode == "echo")
{
    // Answer side with no sound card (a Mac, a server): sends back every packet it gets, so the offer side
    // hears itself after one round trip. Returns before any NAudio call, which only works on Windows.
    var echo = new Peer(null, "remote", "stun:stun.l.google.com:19302");
    echo.Pc.OnRtpPacketReceived += (_, media, pkt) =>
    {
        if (media != SDPMediaTypesEnum.audio) return;
        echo.Received++;
        echo.Pc.SendAudio(960, pkt.Payload);
    };
    echo.Pc.setRemoteDescription(Read("Paste the OFFER:", RTCSdpType.offer));
    await echo.Pc.setLocalDescription(echo.Pc.createAnswer());
    await Task.WhenAny(echo.Gathered.Task, Task.Delay(5000));
    Print("ANSWER, paste it in the first console:", echo.Pc.localDescription);
    while (true)
    {
        await Task.Delay(5000);
        Console.WriteLine($"echoed {echo.Received} packets");
    }
}

var mixer = new MixingSampleProvider(WaveFormat.CreateIeeeFloatWaveFormat(Rate, 1)) { ReadFully = true };
var output = new WaveOutEvent { DesiredLatency = 80 };
output.Init(mixer);
output.Play();

var peers = new List<Peer>();
var encoder = OpusCodecFactory.CreateEncoder(Rate, 1, OpusApplication.OPUS_APPLICATION_VOIP);
encoder.Bitrate = 32000;

if (mode == "load")
{
    // 9 incoming streams on one machine: n local pairs, each sender carries the mic, each receiver decodes and mixes
    var n = args.Length > 1 ? int.Parse(args[1]) : 9;
    for (var i = 0; i < n; i++)
    {
        var sender = new Peer(null, $"tx{i}");
        var receiver = new Peer(mixer, $"rx{i}");
        receiver.Gain = 1f / n;
        await sender.Pc.setLocalDescription(sender.Pc.createOffer());
        receiver.Pc.setRemoteDescription(Init(sender.Pc.localDescription));
        await receiver.Pc.setLocalDescription(receiver.Pc.createAnswer());
        sender.Pc.setRemoteDescription(Init(receiver.Pc.localDescription));
        peers.Add(sender);
        peers.Add(receiver);
    }
    Console.WriteLine($"{n} local streams. Speak: you hear yourself {n} times, mixed. Ctrl+C to stop.");
}
else
{
    var peer = new Peer(mixer, "remote", "stun:stun.l.google.com:19302");
    peers.Add(peer);
    if (mode == "offer")
    {
        await peer.Pc.setLocalDescription(peer.Pc.createOffer());
        await Task.WhenAny(peer.Gathered.Task, Task.Delay(5000)); // STUN can be slow: send what we have
        Print("OFFER, paste it in the other console (VoiceProof answer):", peer.Pc.localDescription);
        peer.Pc.setRemoteDescription(Read("Paste the ANSWER:", RTCSdpType.answer));
    }
    else
    {
        peer.Pc.setRemoteDescription(Read("Paste the OFFER:", RTCSdpType.offer));
        await peer.Pc.setLocalDescription(peer.Pc.createAnswer());
        await Task.WhenAny(peer.Gathered.Task, Task.Delay(5000)); // STUN can be slow: send what we have
        Print("ANSWER, paste it in the first console:", peer.Pc.localDescription);
    }
    Console.WriteLine("Keys: 0..9 = volume 0..90 %, f = 100 %, q = quit.");
}

// Mic → 20 ms frames → Opus → every sending peer
var mic = new WaveInEvent { WaveFormat = new WaveFormat(Rate, 16, 1), BufferMilliseconds = 20 };
var pending = new List<short>(Frame * 2);
var encoded = new byte[1275];
mic.DataAvailable += (_, e) =>
{
    for (var i = 0; i + 1 < e.BytesRecorded; i += 2) pending.Add(BitConverter.ToInt16(e.Buffer, i));
    while (pending.Count >= Frame)
    {
        var len = encoder.Encode(pending.GetRange(0, Frame).ToArray(), Frame, encoded, encoded.Length);
        pending.RemoveRange(0, Frame);
        var packet = encoded[..len];
        foreach (var p in peers)
            if (p.Mixer == null || mode != "load") p.Send(packet);
    }
};
mic.StartRecording();

var cpu = Process.GetCurrentProcess();
var lastCpu = cpu.TotalProcessorTime;
var clock = Stopwatch.StartNew();
using var stats = new Timer(_ =>
{
    cpu.Refresh();
    var used = (cpu.TotalProcessorTime - lastCpu).TotalMilliseconds / clock.Elapsed.TotalMilliseconds / Environment.ProcessorCount * 100;
    lastCpu = cpu.TotalProcessorTime;
    clock.Restart();
    var rx = peers.Where(p => p.Mixer != null).ToList();
    Console.WriteLine($"CPU {used:0.0} %  RAM {cpu.WorkingSet64 / 1048576} MB  " +
        $"received {rx.Sum(p => p.Received)}  lost {rx.Sum(p => p.Lost)}  buffered {rx.Average(p => p.BufferedMs):0} ms");
}, null, 5000, 5000);

while (true)
{
    var key = Console.ReadKey(true).KeyChar;
    if (key == 'q') break;
    float? gain = key == 'f' ? 1f : char.IsDigit(key) ? (key - '0') / 10f : null;
    if (gain is not { } g) continue;
    foreach (var p in peers.Where(p => p.Mixer != null)) p.Gain = g;
    Console.WriteLine($"volume {g:P0}");
}

mic.StopRecording();
output.Stop();
foreach (var p in peers) p.Pc.close();

static RTCSessionDescriptionInit Init(RTCSessionDescription d) => new() { type = d.type, sdp = d.sdp.ToString() };

static void Print(string title, RTCSessionDescription desc)
{
    Console.WriteLine(title);
    // gzip: the SDP shrinks to a few hundred characters, easy to paste in a chat
    using var mem = new MemoryStream();
    using (var gz = new GZipStream(mem, CompressionLevel.SmallestSize)) gz.Write(Encoding.UTF8.GetBytes(desc.sdp.ToString()));
    Console.WriteLine(Convert.ToBase64String(mem.ToArray()));
}

static RTCSessionDescriptionInit Read(string title, RTCSdpType type)
{
    Console.WriteLine(title);
    // Console.ReadLine can cut long lines on Windows: read stdin through a big buffer
    var line = new StreamReader(Console.OpenStandardInput(), bufferSize: 65536).ReadLine()!.Trim();
    using var gz = new GZipStream(new MemoryStream(Convert.FromBase64String(line)), CompressionMode.Decompress);
    var sdp = new StreamReader(gz).ReadToEnd();
    return new RTCSessionDescriptionInit { type = type, sdp = sdp };
}

/// <summary>One WebRTC connection: sends Opus, and if it has a mixer, plays what it receives at its own gain.</summary>
class Peer
{
    public readonly RTCPeerConnection Pc;
    public readonly MixingSampleProvider? Mixer;
    public readonly TaskCompletionSource Gathered = new();
    public int Received, Lost;
    public float Gain { get => _gain.Target; set => _gain.Target = value; }
    public double BufferedMs => _buffer?.BufferedDuration.TotalMilliseconds ?? 0;

    readonly BufferedWaveProvider? _buffer;
    readonly SmoothGain _gain = null!;
    readonly IOpusDecoder? _decoder;
    readonly short[] _pcm = new short[960 * 6];
    ushort? _lastSeq;
    bool _connected;

    public Peer(MixingSampleProvider? mixer, string name, string? stun = null)
    {
        Mixer = mixer;
        var config = new RTCConfiguration();
        if (stun != null) config.iceServers = [new RTCIceServer { urls = stun }];
        Pc = new RTCPeerConnection(config);
        Pc.addTrack(new MediaStreamTrack(
            new List<AudioFormat> { new(AudioCodecsEnum.OPUS, 111, 48000, 2, "minptime=10;useinbandfec=1") },
            MediaStreamStatusEnum.SendRecv));
        Pc.onicegatheringstatechange += s => { if (s == RTCIceGatheringState.complete) Gathered.TrySetResult(); };
        Pc.onconnectionstatechange += s =>
        {
            _connected = s == RTCPeerConnectionState.connected;
            if (stun != null) Console.WriteLine($"[{name}] {s}");
        };
        Pc.oniceconnectionstatechange += s => { if (stun != null) Console.WriteLine($"[{name}] ICE {s}"); };

        if (mixer == null) return;
        _decoder = OpusCodecFactory.CreateDecoder(48000, 1);
        _buffer = new BufferedWaveProvider(new WaveFormat(48000, 16, 1))
        {
            // Once a burst filled it, the buffer never drained: 0.5 s of lag for good. Capped, a burst drops a few ms instead.
            BufferDuration = TimeSpan.FromMilliseconds(150),
            DiscardOnBufferOverflow = true,
        };
        _gain = new SmoothGain(_buffer.ToSampleProvider());
        mixer.AddMixerInput(_gain);
        Pc.OnRtpPacketReceived += (_, media, pkt) =>
        {
            if (media != SDPMediaTypesEnum.audio) return;
            var seq = pkt.Header.SequenceNumber;
            if (_lastSeq is { } last && (ushort)(seq - last) is > 1 and < 1000) Lost += (ushort)(seq - last) - 1;
            _lastSeq = seq;
            Received++;
            var samples = _decoder.Decode(pkt.Payload, _pcm, _pcm.Length, false);
            var bytes = new byte[samples * 2];
            Buffer.BlockCopy(_pcm, 0, bytes, 0, bytes.Length);
            _buffer.AddSamples(bytes, 0, bytes.Length);
        };
    }

    public void Send(byte[] opus)
    {
        if (_connected) Pc.SendAudio(960, opus);
    }
}

/// <summary>Volume that slides to its target over one buffer instead of jumping: a jump makes a click.</summary>
class SmoothGain(ISampleProvider source) : ISampleProvider
{
    public volatile float Target = 1f;
    float _current = 1f;
    public WaveFormat WaveFormat => source.WaveFormat;

    public int Read(float[] buffer, int offset, int count)
    {
        var n = source.Read(buffer, offset, count);
        var target = Target;
        var step = n > 0 ? (target - _current) / n : 0;
        for (var i = 0; i < n; i++)
        {
            _current += step;
            buffer[offset + i] *= _current;
        }
        _current = target;
        return n;
    }
}
