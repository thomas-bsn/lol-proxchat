using LoLProximityChat.Core.Voice;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace LoLProximityChat.Core.Audio;

// Mic and speakers of the room's voice, through WASAPI (shared mode, ~40 ms out: #42 found WaveOut's 80 ms too slow).
// Windows only, not tested on Linux: everything it does with the sound is in VoiceSession.
// Device ids are WASAPI endpoint ids (MMDevice.ID); null = Windows' default device. #46 passes the chosen ones.
public sealed class WindowsAudio : IDisposable
{
    const int Rate = 48000;

    readonly MMDeviceEnumerator _devices = new();
    readonly WasapiCapture? _capture;
    readonly WasapiOut? _output;

    public WindowsAudio(VoiceSession session, string? micId = null, string? speakerId = null)
    {
        // one missing device must not take the other down: no mic still hears, no speakers still talks
        try
        {
            var speaker = speakerId == null ? _devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Console) : _devices.GetDevice(speakerId);
            _output = new WasapiOut(speaker, AudioClientShareMode.Shared, true, 40);
            _output.Init(new Mix(session)); // NAudio converts 48 kHz mono to the device's format
            _output.Play();
        }
        catch (Exception e) { Console.WriteLine($"[Audio] speakers: {e.Message}"); }

        try
        {
            var mic = micId == null ? _devices.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console) : _devices.GetDevice(micId);
            _capture = new WasapiCapture(mic, true, 20);
            var captured = new BufferedWaveProvider(_capture.WaveFormat) { ReadFully = false, DiscardOnBufferOverflow = true };
            ISampleProvider mono = captured.ToSampleProvider();
            if (mono.WaveFormat.Channels > 1) // the first channel is the mic
            {
                var first = new MultiplexingSampleProvider([mono], 1);
                first.ConnectInputToOutput(0, 0);
                mono = first;
            }
            if (mono.WaveFormat.SampleRate != Rate) mono = new WdlResamplingSampleProvider(mono, Rate);
            var buffer = new float[Rate / 10];
            _capture.DataAvailable += (_, e) =>
            {
                captured.AddSamples(e.Buffer, 0, e.BytesRecorded);
                int n;
                while ((n = mono.Read(buffer, 0, buffer.Length)) > 0) session.SendMic(buffer.AsSpan(0, n));
            };
            _capture.StartRecording();
        }
        catch (Exception e) { Console.WriteLine($"[Audio] mic: {e.Message}"); }
    }

    public void Dispose()
    {
        _capture?.StopRecording();
        _capture?.Dispose();
        _output?.Stop();
        _output?.Dispose();
        _devices.Dispose();
    }

    // The speakers pull the room's voice, already mixed at each peer's volume
    sealed class Mix(VoiceSession session) : ISampleProvider
    {
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(Rate, 1);

        public int Read(float[] buffer, int offset, int count)
        {
            session.ReadMix(buffer.AsSpan(offset, count));
            return count;
        }
    }
}
