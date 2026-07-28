namespace ArthurType;

/// <summary>
/// A hidden window whose only job is to receive WM_HOTKEY. RegisterHotKey
/// needs a window handle to deliver the message to - it doesn't work with a
/// console app or a plain background thread.
/// </summary>
internal sealed class HotkeyWindow : NativeWindow, IDisposable
{
    private const int HotkeyId = 0xA283; // arbitrary, just needs to be unique per-process
    public event Action? HotkeyPressed;

    public HotkeyWindow()
    {
        CreateHandle(new CreateParams());
    }

    public bool Register(uint modifiers, uint virtualKey)
    {
        return Native.RegisterHotKey(Handle, HotkeyId, modifiers, virtualKey);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_HOTKEY && m.WParam.ToInt32() == HotkeyId)
        {
            HotkeyPressed?.Invoke();
        }
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        Native.UnregisterHotKey(Handle, HotkeyId);
        DestroyHandle();
    }
}
