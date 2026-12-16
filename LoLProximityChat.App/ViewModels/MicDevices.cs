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
            try
            {
                using var devices = new MMDeviceEnumerator();
                foreach (var d in devices.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
                    using (d) choices.Add(new(d.ID, d.FriendlyName));
            }
            catch (Exception ex) { Console.WriteLine($"[Mic] list: {ex.Message}"); } // no audio service: the default only
            return choices;
        }

        // The chosen mic's name, null when it is unplugged or disabled (or no default mic at all)
        public static string? NameOf(string? id)
        {
            try
            {
                using var devices = new MMDeviceEnumerator();
                if (id == null)
                {
                    if (!devices.HasDefaultAudioEndpoint(DataFlow.Capture, Role.Console)) return null;
                    using var mic = devices.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console);
                    return mic.FriendlyName;
                }
                using var chosen = devices.GetDevice(id);
                return chosen.State == DeviceState.Active ? chosen.FriendlyName : null;
            }
            catch (Exception ex) { Console.WriteLine($"[Mic] {ex.Message}"); return null; } // unknown id: removed from Windows
        }
    }
}
