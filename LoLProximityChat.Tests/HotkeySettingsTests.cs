using System.Text.Json;
using LoLProximityChat.Core.Voice;

namespace LoLProximityChat.Tests;

// How the shortcuts are kept in config.json (#47)
public class HotkeySettingsTests
{
    [Theory]
    [InlineData("V", 0x56)]
    [InlineData("v", 0x56)]
    [InlineData(" T ", 0x54)]
    [InlineData("5", 0x35)]
    public void A_key_name_saved_before_47_becomes_its_key(string name, int key) =>
        Assert.Equal(new Hotkey(key), Hotkey.FromName(name));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("F13")]
    [InlineData("é")]
    public void An_unknown_key_name_gives_nothing_so_the_default_stays(string? name) =>
        Assert.Null(Hotkey.FromName(name));

    [Fact]
    public void A_shortcut_with_modifiers_survives_the_settings_file()
    {
        var key = new Hotkey(0x4D, Ctrl: true, Shift: true);

        var back = JsonSerializer.Deserialize<Hotkey?>(JsonSerializer.Serialize<Hotkey?>(key));

        Assert.Equal(key, back);
    }

    [Fact]
    public void The_mode_is_kept_by_name_as_the_first_launch_screen_wrote_it()
    {
        Assert.Equal("\"VoiceActivity\"", JsonSerializer.Serialize<TalkMode?>(TalkMode.VoiceActivity));
        Assert.Equal(TalkMode.PushToTalk, JsonSerializer.Deserialize<TalkMode?>("\"PushToTalk\""));
    }
}
