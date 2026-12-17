using System.Reflection;
using System.Runtime.InteropServices;
using LoLProximityChat.Core.Services;
using LoLProximityChat.Core.Voice;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace LoLProximityChat.Core.Audio;

// Mic and speakers, through WASAPI (shared mode, ~40 ms out: #42 found WaveOut's 80 ms too slow).
// Windows only, not tested on Linux: what happens to the sound is in LocalAudio (settings) and VoiceSession (room).
// Device ids are WASAPI endpoint ids (MMDevice.ID); null = Windows' default device.
// The devices are open only while in a room (Session set) or while the settings are open (level bar, mic test: #46),
// so Windows' mic indicator is off the rest of the time.
// Create it off the UI thread: WASAPI objects made on an STA thread can't be used by NAudio's audio threads.
public sealed class WindowsAudio : IDisposable, IMMNotificationClient
{
    const int Rate = 48000;

    readonly MMDeviceEnumerator _devices = new();
    readonly object _lock = new(); // devices are opened by the caller, the setters and Windows' notifications
    WasapiCapture? _capture;
    WasapiOut? _output;
    string? _micChoice, _speakerChoice; // the player's, null = default
    string? _micOpen, _speakerOpen;     // in use, null = none
    bool _voiceProcessing = true;
    volatile VoiceSession? _session;
    bool _settingsOpen, _active, _disposed; // _active: the devices are meant to be open

    public WindowsAudio(VoiceSession? session = null, string? micId = null, string? speakerId = null)
    {
        _session = session;
        _micChoice = micId;
        _speakerChoice = speakerId;
        lock (_lock)
        {
            _active = Wanted;
            // one missing device must not take the other down: no mic still hears, no speakers still talks
            OpenSpeakers();
            OpenMic();
        }
        _devices.RegisterEndpointNotificationCallback(this);
    }

    // Input gain, output volume, monitoring and the level bar (LocalAudio.LevelChanged, capture thread)
    public LocalAudio Settings { get; } = new();

    // The room the mic talks to and the speakers play; null outside a room
    public VoiceSession? Session
    {
        get => _session;
        set { _session = value; InBackground(Follow); }
    }

    // The settings panel is open: the devices open for the level bar and monitoring
    public bool SettingsOpen
    {
        set => InBackground(() => { _settingsOpen = value; Follow(); });
    }

    bool Wanted => _session != null || _settingsOpen;

    // Open or close the devices when the need for them changes
    void Follow()
    {
        if (Wanted == _active) return;
        _active = Wanted;
        OpenSpeakers();
        OpenMic();
    }

    // The chosen device was unplugged: Windows' default replaces it until it comes back. Background thread.
    public event Action<DataFlow, string>? DeviceLost;

    // Hot switch, any thread: the device opens in the background
    public string? Microphone
    {
        get => _micChoice;
        set => InBackground(() => { _micChoice = value; OpenMic(); });
    }

    public string? Speaker
    {
        get => _speakerChoice;
        set => InBackground(() => { _speakerChoice = value; OpenSpeakers(); });
    }

    // Windows' voice processing on the mic (noise suppression, echo cancellation): see EnableVoiceProcessing
    public bool VoiceProcessing
    {
        get => _voiceProcessing;
        set => InBackground(() => { _voiceProcessing = value; OpenMic(); });
    }

    public static IReadOnlyList<AudioDevice> Microphones() => List(DataFlow.Capture);
    public static IReadOnlyList<AudioDevice> Speakers() => List(DataFlow.Render);

    static IReadOnlyList<AudioDevice> List(DataFlow flow)
    {
        using var devices = new MMDeviceEnumerator();
        return devices.EnumerateAudioEndPoints(flow, DeviceState.Active).Select(d => new AudioDevice(d.ID, d.FriendlyName)).ToList();
    }

    MMDevice Pick(DataFlow flow, string? chosen) =>
        DevicePolicy.Pick(chosen, _devices.EnumerateAudioEndPoints(flow, DeviceState.Active).Select(d => d.ID)) is { } id
            ? _devices.GetDevice(id)
            : _devices.GetDefaultAudioEndpoint(flow, Role.Console);

    void OpenSpeakers()
    {
        _output?.Dispose();
        (_output, _speakerOpen) = (null, null);
        if (_disposed || !_active) return;
        WasapiOut? output = null;
        try
        {
            var speaker = Pick(DataFlow.Render, _speakerChoice);
            NoDucking(speaker);
            output = new WasapiOut(speaker, AudioClientShareMode.Shared, true, 40);
            output.Init(new Mix(this)); // NAudio converts 48 kHz mono to the device's format
            output.PlaybackStopped += (sender, e) => Stopped(sender, e.Exception, "speakers", OpenSpeakers);
            output.Play();
            (_output, _speakerOpen) = (output, speaker.ID);
        }
        catch (Exception e)
        {
            output?.Dispose();
            Console.WriteLine($"[Audio] speakers: {e.Message}");
        }
    }

    void OpenMic()
    {
        _capture?.Dispose();
        (_capture, _micOpen) = (null, null);
        if (_disposed || !_active) return;
        WasapiCapture? capture = null;
        try
        {
            var mic = Pick(DataFlow.Capture, _micChoice);
            NoDucking(mic);
            capture = new WasapiCapture(mic, true, 20);
            if (_voiceProcessing) EnableVoiceProcessing(capture);
            var captured = new BufferedWaveProvider(capture.WaveFormat) { ReadFully = false, DiscardOnBufferOverflow = true };
            ISampleProvider mono = captured.ToSampleProvider();
            if (mono.WaveFormat.Channels > 1) // the first channel is the mic
            {
                var first = new MultiplexingSampleProvider([mono], 1);
                first.ConnectInputToOutput(0, 0);
                mono = first;
            }
            if (mono.WaveFormat.SampleRate != Rate) mono = new WdlResamplingSampleProvider(mono, Rate);
            var buffer = new float[Rate / 10];
            capture.DataAvailable += (_, e) =>
            {
                try
                {
                    captured.AddSamples(e.Buffer, 0, e.BytesRecorded);
                    int n;
                    while ((n = mono.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        Settings.ProcessMic(buffer.AsSpan(0, n));
                        _session?.SendMic(buffer.AsSpan(0, n));
                    }
                }
                catch (Exception ex) { Console.WriteLine($"[Audio] mic buffer: {ex.Message}"); } // NAudio would stop the capture
            };
            capture.RecordingStopped += (sender, e) => Stopped(sender, e.Exception, "mic", OpenMic);
            capture.StartRecording();
            (_capture, _micOpen) = (capture, mic.ID);
        }
        catch (Exception e)
        {
            capture?.Dispose();
            Console.WriteLine($"[Audio] mic: {e.Message}");
        }
    }

    // A device that dies on its own (driver error, exclusive mode taken...) is opened again, or the default replaces it.
    // Closed by us (a switch, Dispose): no exception, nothing to do.
    void Stopped(object? device, Exception? error, string what, Action reopen)
    {
        if (error == null) return;
        Console.WriteLine($"[Audio] {what} stopped: {error.Message}");
        InBackground(() =>
        {
            if (device == (object?)_capture || device == (object?)_output) reopen(); // not already replaced
        });
    }

    // Noise suppression and echo cancellation by Windows, as LoLProxChat leaves them to Chromium (src/services/audio.ts:766-770):
    // the Communications stream category asks for the device's communications processing mode (Windows 11's Voice Clarity, or the driver's).
    // shortcut: what it removes depends on the PC (driver, Windows version), and nothing tells whether it is active; ship RNNoise if players hear noise.
    static void EnableVoiceProcessing(WasapiCapture capture)
    {
        try
        {
            // NAudio 2.2.1 keeps the client private and declares IAudioClient2 without IAudioClient's methods (wrong vtable)
            var client = typeof(WasapiCapture).GetField("audioClient", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(capture)!;
            var com = (IAudioClient2Full)typeof(AudioClient).GetField("audioClientInterface", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(client)!;
            var properties = new AudioClientProperties
            {
                cbSize = (uint)Marshal.SizeOf<AudioClientProperties>(),
                eCategory = AudioStreamCategory.Communications,
            };
            Marshal.ThrowExceptionForHR(com.SetClientProperties(ref properties)); // before Initialize, which StartRecording calls
        }
        catch (Exception e) { Console.WriteLine($"[Audio] voice processing: {e.Message}"); }
    }

    // A communications stream makes Windows turn the other apps down (80 % by default): League must stay as loud.
    // Opting out is per session and device, before the stream starts.
    static void NoDucking(MMDevice device)
    {
        try
        {
            // NAudio 2.2.1 keeps IAudioSessionControl2 private on our process' session
            var session = device.AudioSessionManager.AudioSessionControl;
            var control = (IAudioSessionControl2)typeof(AudioSessionControl).GetField("audioSessionControlInterface2", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(session)!;
            Marshal.ThrowExceptionForHR(control.SetDuckingPreference(true));
        }
        catch (Exception e) { Console.WriteLine($"[Audio] ducking opt-out: {e.Message}"); }
    }

    [ComImport, Guid("726778CD-F60A-4eda-82DE-E47610CD78AA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient2Full
    {
        // IAudioClient's 12 methods, never called here: only their vtable slots matter
        void Initialize(); void GetBufferSize(); void GetStreamLatency(); void GetCurrentPadding(); void IsFormatSupported(); void GetMixFormat();
        void GetDevicePeriod(); void Start(); void Stop(); void Reset(); void SetEventHandle(); void GetService();
        void IsOffloadCapable();
        [PreserveSig] int SetClientProperties(ref AudioClientProperties properties);
    }

    void InBackground(Action open) => Task.Run(() =>
    {
        lock (_lock) open();
    }).LogErrors("Audio");

    // Windows' notifications: they must return at once and not call the enumerator, so the work goes to the background
    void Changed(DeviceChange change, string id, DataFlow? flow) => InBackground(() =>
    {
        if (flow != DataFlow.Render) React(DataFlow.Capture, change, id, _micChoice, _micOpen, OpenMic);
        if (flow != DataFlow.Capture) React(DataFlow.Render, change, id, _speakerChoice, _speakerOpen, OpenSpeakers);
    });

    void React(DataFlow flow, DeviceChange change, string id, string? chosen, string? open, Action reopen)
    {
        var (again, lost) = DevicePolicy.OnChange(change, id, chosen, open);
        if (again) reopen();
        if (lost) DeviceLost?.Invoke(flow, id);
    }

    void IMMNotificationClient.OnDeviceStateChanged(string deviceId, DeviceState newState) =>
        Changed(newState == DeviceState.Active ? DeviceChange.Added : DeviceChange.Removed, deviceId, null);
    void IMMNotificationClient.OnDeviceAdded(string pwstrDeviceId) => Changed(DeviceChange.Added, pwstrDeviceId, null);
    void IMMNotificationClient.OnDeviceRemoved(string deviceId) => Changed(DeviceChange.Removed, deviceId, null);
    void IMMNotificationClient.OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
    {
        if (role == Role.Console) Changed(DeviceChange.DefaultChanged, defaultDeviceId ?? "", flow);
    }
    void IMMNotificationClient.OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }

    public void Dispose()
    {
        _devices.UnregisterEndpointNotificationCallback(this);
        lock (_lock)
        {
            _disposed = true;
            OpenMic(); // closes, opens nothing
            OpenSpeakers();
        }
        _devices.Dispose();
    }

    // The speakers pull the room's voice, already mixed at each peer's volume, then the settings' volume and monitor
    sealed class Mix(WindowsAudio audio) : ISampleProvider
    {
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(Rate, 1);

        public int Read(float[] buffer, int offset, int count)
        {
            var mix = buffer.AsSpan(offset, count);
            try
            {
                if (audio._session is { } session) session.ReadMix(mix);
                else mix.Clear();
                audio.Settings.ProcessSpeakers(mix);
            }
            catch (Exception e)
            {
                mix.Clear(); // 10 ms of silence rather than NAudio stopping the speakers
                Console.WriteLine($"[Audio] speakers buffer: {e.Message}");
            }
            return count;
        }
    }
}
