using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LoLProximityChat.App.Localization;
using LoLProximityChat.Core.Audio;
using LoLProximityChat.Core.Models;
using LoLProximityChat.Core.Voice;
using NAudio.CoreAudioApi;

namespace LoLProximityChat.App.ViewModels
{
    // The mic, the speakers and the shortcuts, for the app's lifetime (#46, #47): the settings' Audio section and the
    // top bar's mic pill. Rooms plug their voice in Audio.Session. Every change is saved in config.json at once.
    public partial class AudioViewModel : ObservableObject, IDisposable
    {
        public const double LevelBarWidth = 300; // the settings' level bar, to place the threshold line on it

        public WindowsAudio Audio { get; }
        private TalkGate Talk => Audio.Settings.Talk;
        private readonly Hotkeys _keys = new();
        private readonly GlobalInput _input;

        public AudioViewModel()
        {
            var config = AppConfig.Load();
            // off the UI thread (see WindowsAudio); waited for: everything below needs it, and it opens in a fraction of a second
            Audio = Task.Run(() => new WindowsAudio(null, config.MicDeviceId, config.SpeakerDeviceId)).GetAwaiter().GetResult();
            if (!config.VoiceProcessing) Audio.VoiceProcessing = false;
            Audio.Settings.InputGain = config.InputGain;
            Audio.Settings.OutputVolume = config.OutputVolume;
            Audio.Settings.Monitor = config.Monitor;
            Talk.Mode = config.VoiceMode ?? TalkMode.PushToTalk;
            Talk.Threshold = config.VoiceThreshold;
            Talk.HoldTime = TimeSpan.FromMilliseconds(config.VoiceHoldMs);
            _keys.PushToTalk = config.PushToTalk ?? _keys.PushToTalk;
            _keys.Mute = config.MuteKey ?? _keys.Mute;
            _keys.Deafen = config.DeafenKey ?? _keys.Deafen;
            Talk.Follow(_keys);
            _input = new GlobalInput(_keys);

            _inputGain = config.InputGain;
            _outputVolume = config.OutputVolume;
            _monitor = config.Monitor;
            _voiceProcessing = config.VoiceProcessing;
            _isVoiceActivity = Talk.Mode == TalkMode.VoiceActivity;
            _threshold = config.VoiceThreshold;
            _holdMs = config.VoiceHoldMs;
            _micState = Talk.State;

            Talk.StateChanged += state => Dispatcher.UIThread.Post(() => MicState = Talk.State); // the latest, not the posted one
            Talk.DeafenedChanged += _ => Dispatcher.UIThread.Post(() => IsDeafened = Talk.Deafened);
            Audio.Settings.LevelChanged += level => Dispatcher.UIThread.Post(() => Level = level);
            Audio.DeviceLost += (flow, _) => Dispatcher.UIThread.Post(() =>
                DeviceMessage = Loc.T(flow == DataFlow.Capture ? "MicLost" : "SpeakerLost"));
            Loc.Changed += () => OnPropertyChanged(string.Empty);
        }

        // ── Top bar: mic pill and deafen ──────────────────────────────────────
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(MicPillText), nameof(IsMuted), nameof(IsTalking))]
        private MicState _micState;

        public bool IsMuted => MicState == MicState.Muted;
        public bool IsTalking => MicState == MicState.Talking;
        public string MicPillText => MicState switch
        {
            MicState.Muted   => Loc.T("MicMuted"),
            MicState.Talking => Loc.T("YouTalk"),
            _ => IsVoiceActivity ? Loc.T("MicReady") : $"{Loc.T("MicReady")} · {GlobalInput.KeyName(_keys.PushToTalk)}",
        };

        [ObservableProperty] private bool _isDeafened;

        [RelayCommand] private void ToggleMute() => Talk.Muted = !Talk.Muted;
        [RelayCommand] private void ToggleDeafen() => Talk.Deafened = !Talk.Deafened;

        public string DeafenHint => Loc.T(IsDeafened ? "Undeafen" : "Deafen");
        partial void OnIsDeafenedChanged(bool value) => OnPropertyChanged(nameof(DeafenHint));

        // ── Settings: devices ─────────────────────────────────────────────────
        [ObservableProperty] private IReadOnlyList<MicChoice> _mics = [];
        [ObservableProperty] private MicChoice? _selectedMic;
        [ObservableProperty] private IReadOnlyList<MicChoice> _speakers = [];
        [ObservableProperty] private MicChoice? _selectedSpeaker;
        [ObservableProperty] private string _deviceMessage = ""; // the chosen device was unplugged

        private bool _refreshing;

        // When the settings open: devices may have come and gone since
        public void RefreshDevices()
        {
            var config = AppConfig.Load();
            _refreshing = true; // the lists change under the combo boxes: that is no choice of the player
            Mics = MicDevices.List(Loc.T("DefaultMic"));
            SelectedMic = Mics.FirstOrDefault(m => m.Id == config.MicDeviceId) ?? Mics[0];
            Speakers = MicDevices.List(Loc.T("DefaultMic"), speakers: true);
            SelectedSpeaker = Speakers.FirstOrDefault(s => s.Id == config.SpeakerDeviceId) ?? Speakers[0];
            _refreshing = false;
            DeviceMessage = "";
        }

        partial void OnSelectedMicChanged(MicChoice? value)
        {
            if (_refreshing || value == null) return;
            Save(c => c.MicDeviceId = value.Id);
            Audio.Microphone = value.Id;
        }

        partial void OnSelectedSpeakerChanged(MicChoice? value)
        {
            if (_refreshing || value == null) return;
            Save(c => c.SpeakerDeviceId = value.Id);
            Audio.Speaker = value.Id;
        }

        // ── Settings: sound ───────────────────────────────────────────────────
        [ObservableProperty] private double _inputGain;
        partial void OnInputGainChanged(double value) { Audio.Settings.InputGain = (float)value; Save(c => c.InputGain = (float)value); }

        [ObservableProperty] private double _outputVolume;
        partial void OnOutputVolumeChanged(double value) { Audio.Settings.OutputVolume = (float)value; Save(c => c.OutputVolume = (float)value); }

        [ObservableProperty] private bool _monitor;
        partial void OnMonitorChanged(bool value) { Audio.Settings.Monitor = value; Save(c => c.Monitor = value); }

        [ObservableProperty] private bool _voiceProcessing;
        partial void OnVoiceProcessingChanged(bool value) { Audio.VoiceProcessing = value; Save(c => c.VoiceProcessing = value); }

        // 0..1, what the others hear (after the input gain)
        [ObservableProperty] private double _level;

        // ── Settings: mode and shortcuts ──────────────────────────────────────
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(MicPillText))]
        private bool _isVoiceActivity;
        partial void OnIsVoiceActivityChanged(bool value)
        {
            Talk.Mode = value ? TalkMode.VoiceActivity : TalkMode.PushToTalk;
            Save(c => c.VoiceMode = Talk.Mode);
        }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ThresholdLine))]
        private double _threshold;
        partial void OnThresholdChanged(double value) { Talk.Threshold = (float)value; Save(c => c.VoiceThreshold = (float)value); }

        [ObservableProperty] private double _holdMs;
        partial void OnHoldMsChanged(double value)
        {
            Talk.HoldTime = TimeSpan.FromMilliseconds(value);
            Save(c => c.VoiceHoldMs = (int)value);
        }

        [RelayCommand] private void PickPushToTalk() => IsVoiceActivity = false;
        [RelayCommand] private void PickVoiceActivity() => IsVoiceActivity = true;

        public Avalonia.Thickness ThresholdLine => new(Threshold * LevelBarWidth, 0, 0, 0);

        private string? _capturing; // the shortcut waiting for its new key

        public string PushToTalkKeyName => KeyText("PushToTalk", _keys.PushToTalk);
        public string MuteKeyName => KeyText("Mute", _keys.Mute);
        public string DeafenKeyName => KeyText("Deafen", _keys.Deafen);
        private string KeyText(string which, Hotkey key) => _capturing == which ? Loc.T("PressAKey") : GlobalInput.KeyName(key);

        // "Change": the next key or mouse side button pressed. Escape cancels.
        [RelayCommand]
        private void ChangeKey(string which)
        {
            _capturing = which;
            OnPropertyChanged(string.Empty);
            _keys.CaptureNext(key => Dispatcher.UIThread.Post(() => Captured(which, key)));
        }

        private void Captured(string which, Hotkey key)
        {
            if (_capturing != which) return;
            _capturing = null;
            if (key.Key != 0x1B) // VK_ESCAPE
            {
                switch (which)
                {
                    case "PushToTalk": _keys.PushToTalk = key; Save(c => c.PushToTalk = key); break;
                    case "Mute":       _keys.Mute = key;       Save(c => c.MuteKey = key); break;
                    case "Deafen":     _keys.Deafen = key;     Save(c => c.DeafenKey = key); break;
                }
            }
            OnPropertyChanged(string.Empty);
        }

        // Closing the settings mid-capture: the next key must not be taken
        public void CancelCapture()
        {
            if (_capturing == null) return;
            _capturing = null;
            _keys.CancelCapture();
            OnPropertyChanged(string.Empty);
        }

        private static void Save(Action<AppConfig> change)
        {
            var config = AppConfig.Load();
            change(config);
            config.Save();
        }

        public void Dispose()
        {
            _input.Dispose();
            Audio.Dispose();
        }
    }
}
