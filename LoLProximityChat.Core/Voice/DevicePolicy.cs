namespace LoLProximityChat.Core.Voice;

public enum DeviceChange { Removed, Added, DefaultChanged }

// Which mic or speakers to use when Windows' devices change (#46). Ids are WASAPI endpoint ids, null = Windows' default.
// No Windows dependency: tested on Linux.
public static class DevicePolicy
{
    // The device to open: the player's choice while it is plugged, otherwise the default
    public static string? Pick(string? chosen, IEnumerable<string> present) => chosen != null && present.Contains(chosen) ? chosen : null;

    // chosen: the player's choice; open: the device actually in use (null if none).
    // Reopen: open Pick(...) again. Lost: the player's device went away, the default replaces it.
    public static (bool Reopen, bool Lost) OnChange(DeviceChange change, string changedId, string? chosen, string? open) => change switch
    {
        DeviceChange.Removed => (changedId == open, changedId == open && changedId == chosen),
        DeviceChange.Added => (changedId == chosen && open != chosen, false),
        _ => (chosen == null || open != chosen, false), // on the default (by choice or as fallback): follow it
    };
}

// A mic or speakers as Windows lists them: Id is the WASAPI endpoint id to save in the config
public sealed record AudioDevice(string Id, string Name);
