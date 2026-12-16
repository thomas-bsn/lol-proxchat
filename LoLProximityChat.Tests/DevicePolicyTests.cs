using LoLProximityChat.Core.Voice;

namespace LoLProximityChat.Tests;

// Which mic or speakers to use when Windows' devices change (#46). null = Windows' default device.
public class DevicePolicyTests
{
    [Fact]
    public void The_chosen_device_is_used_while_it_is_plugged_otherwise_the_Windows_default()
    {
        Assert.Equal("headset", DevicePolicy.Pick("headset", ["webcam", "headset"]));
        Assert.Null(DevicePolicy.Pick("headset", ["webcam"]));
        Assert.Null(DevicePolicy.Pick(null, ["webcam", "headset"]));
    }

    [Fact]
    public void Unplugging_the_device_in_use_reopens_the_default_and_tells_the_player_if_they_had_chosen_it()
    {
        Assert.Equal((true, true), DevicePolicy.OnChange(DeviceChange.Removed, "headset", chosen: "headset", open: "headset"));
        Assert.Equal((true, false), DevicePolicy.OnChange(DeviceChange.Removed, "webcam", chosen: null, open: "webcam"));
        Assert.Equal((false, false), DevicePolicy.OnChange(DeviceChange.Removed, "webcam", chosen: "headset", open: "headset"));
    }

    [Fact]
    public void Plugging_the_chosen_device_back_switches_back_to_it()
    {
        Assert.Equal((true, false), DevicePolicy.OnChange(DeviceChange.Added, "headset", chosen: "headset", open: "webcam"));
        Assert.Equal((false, false), DevicePolicy.OnChange(DeviceChange.Added, "headset", chosen: "headset", open: "headset"));
        Assert.Equal((false, false), DevicePolicy.OnChange(DeviceChange.Added, "usb", chosen: null, open: "webcam"));
    }

    [Fact]
    public void A_new_Windows_default_is_followed_unless_the_chosen_device_is_in_use()
    {
        Assert.Equal((true, false), DevicePolicy.OnChange(DeviceChange.DefaultChanged, "usb", chosen: null, open: "webcam"));
        Assert.Equal((true, false), DevicePolicy.OnChange(DeviceChange.DefaultChanged, "usb", chosen: "headset", open: "webcam"));
        Assert.Equal((false, false), DevicePolicy.OnChange(DeviceChange.DefaultChanged, "usb", chosen: "headset", open: "headset"));
    }
}
