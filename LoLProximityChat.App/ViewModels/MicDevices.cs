using LoLProximityChat.Core.Audio;
using LoLProximityChat.Core.Voice;
using NAudio.CoreAudioApi;

namespace LoLProximityChat.App.ViewModels
{
    // Id: WASAPI endpoint id (MMDevice.ID), null = Windows' default mic, whichever it is when the voice starts
    public record MicChoice(string? Id, string Name)
    {
        public override string ToString() => Name; // what the combo box shows
    }

    // Windows' capture devices, for the first launch screen and the top bar's Mic dot
    public static class MicDevices
    {
        // Windows' default first, then every active mic
        public static List<MicChoice> List(string defaultLabel)
        {
            var choices = new List<MicChoice> { new(null, defaultLabel) };
            try { choices.AddRange(WindowsAudio.Microphones().Select(d => new MicChoice(d.Id, d.Name))); }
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
