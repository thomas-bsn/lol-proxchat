using LoLProximityChat.Core.Audio;
using LoLProximityChat.Core.Voice;
using NAudio.CoreAudioApi;

namespace LoLProximityChat.App.ViewModels
{
    // Id: WASAPI endpoint id (MMDevice.ID), null = Windows' default device, whichever it is when it opens (mic or speakers)
    public record MicChoice(string? Id, string Name)
    {
        public override string ToString() => Name; // what the combo box shows
    }

    // Windows' audio devices, for the first launch screen, the settings and the top bar's Mic dot
    public static class MicDevices
    {
        // Windows' default first, then every active mic (or output)
        public static List<MicChoice> List(string defaultLabel, bool speakers = false)
        {
            var choices = new List<MicChoice> { new(null, defaultLabel) };
            try { choices.AddRange((speakers ? WindowsAudio.Speakers() : WindowsAudio.Microphones()).Select(d => new MicChoice(d.Id, d.Name))); }
            catch (Exception ex) { Console.WriteLine($"[Mic] list: {ex.Message}"); } // no audio service: the default only
            return choices;
        }

        // Name of the mic the voice will open (WindowsAudio: the chosen one if plugged, else the default), null if none
        public static string? NameOf(string? id)
        {
            try
            {
                var mics = WindowsAudio.Microphones();
                if (DevicePolicy.Pick(id, mics.Select(m => m.Id)) is { } chosen) return mics.First(m => m.Id == chosen).Name;
                using var devices = new MMDeviceEnumerator();
                if (!devices.HasDefaultAudioEndpoint(DataFlow.Capture, Role.Console)) return null;
                using var mic = devices.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console);
                return mic.FriendlyName;
            }
            catch (Exception ex) { Console.WriteLine($"[Mic] {ex.Message}"); return null; }
        }
    }
}
