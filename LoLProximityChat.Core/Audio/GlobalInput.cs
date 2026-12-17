using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using LoLProximityChat.Core.Voice;

namespace LoLProximityChat.Core.Audio;

// Global keyboard and mouse hook for push-to-talk and the mute / deafen shortcuts (#47), working while League has focus.
// Ported from LoLProxChat's src-tauri/src/global_keys.rs (v0.5.26, docs/compliance.md "What it does"): RegisterHotKey
// does not fire in game, a WH_KEYBOARD_LL hook does. Same rules: the hook lives on its own thread with its own message
// pump, its callback only queues the event (Windows drops a hook that takes too long), and every key and click is passed
// on, never swallowed. Injected input is ignored. Added here: WH_MOUSE_LL for the middle and side buttons.
// Windows only, not tested on Linux: what the keys mean is in Hotkeys.
public sealed class GlobalInput : IDisposable
{
    const int WH_KEYBOARD_LL = 13, WH_MOUSE_LL = 14, WM_QUIT = 0x12;
    const int WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105;
    const int WM_MBUTTONDOWN = 0x207, WM_MBUTTONUP = 0x208, WM_XBUTTONDOWN = 0x20B, WM_XBUTTONUP = 0x20C;
    const uint LLKHF_INJECTED = 0x10, LLMHF_INJECTED = 0x01;

    readonly Hotkeys _keys;
    readonly BlockingCollection<(int key, bool down, (bool, bool, bool) held)> _queue = new();
    readonly HookProc _keyboardProc, _mouseProc; // kept alive: Windows holds only a pointer
    readonly Thread _hookThread, _worker;
    uint _hookThreadId;
    IntPtr _keyboardHook, _mouseHook;

    public GlobalInput(Hotkeys keys)
    {
        _keys = keys;
        _keyboardProc = Keyboard;
        _mouseProc = Mouse;
        var started = new ManualResetEventSlim();
        _hookThread = new Thread(() => Pump(started)) { IsBackground = true, Name = "GlobalInput hook" };
        _worker = new Thread(Work) { IsBackground = true, Name = "GlobalInput keys" };
        _worker.Start();
        _hookThread.Start();
        started.Wait();
    }

    // For the settings: "V", "Ctrl+M", "Mouse 4"
    public static string KeyName(Hotkey key)
    {
        var name = key.Key switch
        {
            0x04 => "Mouse 3",
            0x05 => "Mouse 4",
            0x06 => "Mouse 5",
            _ => LayoutName(key.Key),
        };
        return (key.Ctrl ? "Ctrl+" : "") + (key.Alt ? "Alt+" : "") + (key.Shift ? "Shift+" : "") + name;
    }

    // The name the keyboard layout prints ("²" on a French keyboard, where the US one says "`")
    static string LayoutName(int vk)
    {
        var scan = MapVirtualKey((uint)vk, 0); // MAPVK_VK_TO_VSC
        var text = new StringBuilder(64);
        return scan != 0 && GetKeyNameText((int)(scan << 16), text, text.Capacity) > 0 ? text.ToString() : $"0x{vk:X2}";
    }

    void Pump(ManualResetEventSlim started)
    {
        _hookThreadId = GetCurrentThreadId();
        var module = GetModuleHandle(null);
        _keyboardHook = SetWindowsHookEx(WH_KEYBOARD_LL, _keyboardProc, module, 0);
        _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, module, 0);
        if (_keyboardHook == IntPtr.Zero || _mouseHook == IntPtr.Zero)
            Console.WriteLine($"[Keys] hook failed ({Marshal.GetLastWin32Error()}): push-to-talk and the shortcuts won't work");
        started.Set();
        while (GetMessage(out _, IntPtr.Zero, 0, 0) > 0) { } // the hooks fire while this thread waits for messages
        if (_keyboardHook != IntPtr.Zero) UnhookWindowsHookEx(_keyboardHook);
        if (_mouseHook != IntPtr.Zero) UnhookWindowsHookEx(_mouseHook);
    }

    void Work()
    {
        foreach (var (key, down, held) in _queue.GetConsumingEnumerable())
        {
            try { _keys.Input(key, down, held); }
            catch (Exception e) { Console.WriteLine($"[Keys] {e.Message}"); }
        }
    }

    IntPtr Keyboard(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0)
        {
            var key = Marshal.PtrToStructure<KeyboardInput>(data);
            var down = (int)message is WM_KEYDOWN or WM_SYSKEYDOWN;
            if ((key.Flags & LLKHF_INJECTED) == 0 && (down || (int)message is WM_KEYUP or WM_SYSKEYUP))
                _queue.TryAdd(((int)key.VkCode, down, Held()));
        }
        return CallNextHookEx(IntPtr.Zero, code, message, data);
    }

    // Middle and side buttons only: left and right clicks play the game, and "change key" is itself clicked
    IntPtr Mouse(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0)
        {
            var mouse = Marshal.PtrToStructure<MouseInput>(data);
            int? key = (int)message switch
            {
                WM_MBUTTONDOWN or WM_MBUTTONUP => 0x04,
                WM_XBUTTONDOWN or WM_XBUTTONUP => (mouse.MouseData >> 16) == 1 ? 0x05 : 0x06, // XBUTTON1 / XBUTTON2
                _ => null,
            };
            if (key != null && (mouse.Flags & LLMHF_INJECTED) == 0)
                _queue.TryAdd((key.Value, (int)message is WM_MBUTTONDOWN or WM_XBUTTONDOWN, Held()));
        }
        return CallNextHookEx(IntPtr.Zero, code, message, data);
    }

    // The real modifier state, read in the hook (before this event is applied): a lost key-up can't leave Ctrl stuck
    static (bool, bool, bool) Held() =>
        (GetAsyncKeyState(0x11) < 0, GetAsyncKeyState(0x12) < 0, GetAsyncKeyState(0x10) < 0); // Ctrl, Alt, Shift

    public void Dispose()
    {
        PostThreadMessage(_hookThreadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _hookThread.Join(1000);
        _queue.CompleteAdding();
        _worker.Join(1000);
    }

    delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);

    [StructLayout(LayoutKind.Sequential)]
    struct KeyboardInput { public uint VkCode, ScanCode, Flags, Time; public IntPtr ExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    struct MouseInput { public int X, Y; public uint MouseData, Flags, Time; public IntPtr ExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    struct Msg { public IntPtr Hwnd; public uint Message; public IntPtr WParam, LParam; public uint Time; public int X, Y; }

    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr SetWindowsHookEx(int idHook, HookProc proc, IntPtr module, uint threadId);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern int GetMessage(out Msg msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint threadId, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint mapType);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetKeyNameText(int lParam, StringBuilder text, int size);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string? name);
}
