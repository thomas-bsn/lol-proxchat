using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using LoLProximityChat.Core.Models;

namespace LoLProximityChat.WPF.ViewModels
{
    public class PlayerAudioEntry : INotifyPropertyChanged
    {
        public string Name        { get; set; } = "";
        public string DiscordName { get; set; } = ""; // reçu du serveur, readonly

        private float _volume = 1f;
        public float Volume
        {
            get => _volume;
            set { _volume = value; OnPropertyChanged(); OnPropertyChanged(nameof(VolumePercent)); }
        }

        private bool _isMuted;
        public bool IsMuted
        {
            get => _isMuted;
            set { _isMuted = value; OnPropertyChanged(); OnPropertyChanged(nameof(MuteIcon)); }
        }

        private bool _isInFog;
        public bool IsInFog
        {
            get => _isInFog;
            set { _isInFog = value; OnPropertyChanged(); }
        }

        private bool _isSpeaking;
        public bool IsSpeaking
        {
            get => _isSpeaking;
            set { _isSpeaking = value; OnPropertyChanged(); }
        }

        public int    VolumePercent => (int)(_volume * 100);
        public string MuteIcon      => _isMuted ? "🔇" : "🔊";

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string? n = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
    }

    public class AudioViewModel : INotifyPropertyChanged
    {
        public ObservableCollection<PlayerAudioEntry> Players { get; } = [];

        // ── Mon pseudo Discord ────────────────────────────────────────────────
        private string _myDiscordName = "";
        public string MyDiscordName
        {
            get => _myDiscordName;
            set { _myDiscordName = value; OnPropertyChanged(); }
        }

        // ── Volume master ─────────────────────────────────────────────────────
        private float _masterVolume = 1f;
        public float MasterVolume
        {
            get => _masterVolume;
            set { _masterVolume = value; OnPropertyChanged(); OnPropertyChanged(nameof(MasterVolumePercent)); MasterVolumeChanged?.Invoke(value); }
        }
        public int MasterVolumePercent => (int)(_masterVolume * 100);
        public event Action<float>? MasterVolumeChanged;

        // ── Mute micro ────────────────────────────────────────────────────────
        private bool _isMicMuted;
        public bool IsMicMuted
        {
            get => _isMicMuted;
            set { _isMicMuted = value; OnPropertyChanged(); OnPropertyChanged(nameof(MicMuteIcon)); }
        }
        public string MicMuteIcon => _isMicMuted ? "🔇" : "🎙";

        public void ToggleMicMute() => IsMicMuted = !IsMicMuted;

        // ── Serveur ───────────────────────────────────────────────────────────
        private string _serverUrl = AppConfig.Load().ServerUrl;
        public string ServerUrl
        {
            get => _serverUrl;
            set { _serverUrl = value; OnPropertyChanged(); }
        }

        public bool SaveServerUrl()
        {
            var config  = AppConfig.Load();
            var changed = config.ServerUrl != ServerUrl;
            config.ServerUrl = ServerUrl;
            config.Save();
            return changed;
        }

        // ── Sauvegarde uniquement mon pseudo Discord ──────────────────────────
        public void SaveMyDiscord()
        {
            var config = AppConfig.Load();
            config.MyDiscordUsername = MyDiscordName;
            config.Save();
        }

        // ── Charge mon pseudo Discord depuis la config ────────────────────────
        public void LoadMyDiscord()
        {
            var config  = AppConfig.Load();
            MyDiscordName = config.MyDiscordUsername;
        }

        // ── Reçoit le mapping du serveur et met à jour l'affichage ───────────
        public void ApplyDiscordMapping(Dictionary<string, string> mapping)
        {
            foreach (var player in Players)
                if (mapping.TryGetValue(player.Name, out var discord))
                    player.DiscordName = discord;
        }

        // ── Init ──────────────────────────────────────────────────────────────
        public AudioViewModel()
        {
            LoadMyDiscord();
        }

        public void UpdateVolumes(Dictionary<string, float> volumes)
        {
            foreach (var (name, volume) in volumes)
            {
                var entry = Players.FirstOrDefault(p => p.Name == name);
                if (entry is null) continue;
                if (!entry.IsMuted)
                    entry.Volume = volume;
                entry.IsSpeaking = volume > 0.05f;
            }
        }

        public void AddPlayer(string name)
        {
            if (Players.Any(p => p.Name == name)) return;
            Players.Add(new PlayerAudioEntry { Name = name });
        }

        public void RemovePlayer(string name)
        {
            var entry = Players.FirstOrDefault(p => p.Name == name);
            if (entry != null) Players.Remove(entry);
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string? n = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
    }
}