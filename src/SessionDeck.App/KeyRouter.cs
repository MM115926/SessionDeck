using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using SessionDeck.App.Controls;

namespace SessionDeck.App;

/// <summary>
/// Splits the keyboard between the application and the active terminal. Without this, WPF keeps Tab, the arrows and Alt
/// before they reach Claude.
/// </summary>
internal sealed class KeyRouter : IDisposable
{
    private const int KeyDown = 0x100, KeyUp = 0x101, SysKeyDown = 0x104, SysKeyUp = 0x105, LeftDown = 0x201, RightDown = 0x204, Wheel = 0x20A;
    private const uint Char = 0x102, DeadChar = 0x103, Remove = 1;

    private readonly Window _window;
    private readonly IEnumerable<TerminalTile> _tiles;
    private readonly Func<Key, ModifierKeys, TerminalTile?, bool> _shortcut;
    private readonly Action<TerminalTile> _clicked;

    public KeyRouter(Window window, IEnumerable<TerminalTile> tiles, Func<Key, ModifierKeys, TerminalTile?, bool> shortcut, Action<TerminalTile> clicked)
    {
        (_window, _tiles, _shortcut, _clicked) = (window, tiles, shortcut, clicked);
        ComponentDispatcher.ThreadFilterMessage += Filter;
    }

    public void Dispose() => ComponentDispatcher.ThreadFilterMessage -= Filter;

    private void Filter(ref MSG message, ref bool handled)
    {
        if (handled || message.message is not (KeyDown or KeyUp or SysKeyDown or SysKeyUp or LeftDown or RightDown or Wheel)) return;
        var target = message.hwnd;
        var tile = _tiles.FirstOrDefault(t => t.TerminalHandle == target && target != IntPtr.Zero);
        if (message.message is LeftDown or RightDown)
        {
            if (tile is not null) _clicked(tile);
            return;
        }
        if (message.message == Wheel)
        {
            if (tile is null || Modifiers() != ModifierKeys.Control) return;
            tile.Zoom(Math.Sign((short)((long)message.wParam >> 16)));
            handled = true;
            return;
        }
        if (tile is null && target != new WindowInteropHelper(_window).Handle) return;

        if (message.message is KeyDown or SysKeyDown
            && _shortcut(KeyInterop.KeyFromVirtualKey((int)message.wParam), Modifiers(), tile))
        {
            handled = true;
            return;
        }
        if (tile is null) return;
        handled = true;
        TranslateMessage(ref message);
        if (message.message is KeyDown or SysKeyDown && Down(0x11) && Down(0x12) && PeekMessage(out var typed, target, Char, DeadChar, Remove))
        {
            // The terminal control reports AltGr+key as Alt+key, so the character Windows produced is sent as is.
            if (typed.message == Char) tile.Type((char)typed.wParam);
            return;
        }
        DispatchMessage(ref message);
    }

    // AltGr arrives as Ctrl+Alt: requiring the exact combination keeps characters such as @ and # typeable.
    private static ModifierKeys Modifiers() =>
        (Down(0x11) ? ModifierKeys.Control : 0) | (Down(0x10) ? ModifierKeys.Shift : 0) | (Down(0x12) ? ModifierKeys.Alt : 0)
        | (Down(0x5B) || Down(0x5C) ? ModifierKeys.Windows : 0);

    private static bool Down(int key) => GetKeyState(key) < 0;

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int key);
    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG message);
    [DllImport("user32.dll", EntryPoint = "PeekMessageW")]
    private static extern bool PeekMessage(out MSG message, IntPtr window, uint first, uint last, uint remove);
    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref MSG message);
}
