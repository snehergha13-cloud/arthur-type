using System.Windows.Forms;

namespace ArthurType;

/// <summary>
/// Lives entirely in the system tray. Default hotkey: Ctrl+Alt+Space.
/// Press it while focused in any text field, anywhere - Arthur reads
/// what's on screen, writes a short reply, and types it in for you.
/// </summary>
internal sealed class TrayApp : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly HotkeyWindow _hotkeyWindow;
    private readonly ArthurEngine _engine;
    private bool _busy;

    public TrayApp()
    {
        _icon = new NotifyIcon
        {
            Icon = System.Drawing.SystemIcons.Application,
            Visible = true,
            Text = "Arthur Type - loading...",
        };

        var menu = new ContextMenuStrip();
        menu.Items.Add("Type here now (Ctrl+Alt+Space)", null, (_, _) => _ = TriggerAsync());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quit", null, (_, _) => Application.Exit());
        _icon.ContextMenuStrip = menu;

        var modelPath = Path.Combine(AppContext.BaseDirectory, "model", "Arthur-Gemma-3-270M-genai");
        _engine = new ArthurEngine(modelPath);

        _hotkeyWindow = new HotkeyWindow();
        _hotkeyWindow.HotkeyPressed += () => _ = TriggerAsync();

        // Ctrl+Alt+Space. VK_SPACE = 0x20.
        var registered = _hotkeyWindow.Register(Native.MOD_CONTROL | Native.MOD_ALT, 0x20);
        if (!registered)
        {
            _icon.Text = "Arthur Type - hotkey unavailable (already in use?)";
            _icon.ShowBalloonTip(4000, "Arthur Type",
                "Ctrl+Alt+Space is already bound by another app. Use the tray menu instead, or change the hotkey in Program.cs.",
                ToolTipIcon.Warning);
        }

        _ = LoadModelAsync();
    }

    private async Task LoadModelAsync()
    {
        try
        {
            _icon.Text = "Arthur Type - loading model...";
            await _engine.LoadAsync();
            _icon.Text = "Arthur Type - ready (Ctrl+Alt+Space)";
        }
        catch (Exception ex)
        {
            _icon.Text = "Arthur Type - model failed to load";
            _icon.ShowBalloonTip(6000, "Arthur Type",
                $"Couldn't load the model from ./model/. {ex.Message}",
                ToolTipIcon.Error);
        }
    }

    private async Task TriggerAsync()
    {
        if (_busy) return;
        if (!_engine.IsLoaded)
        {
            _icon.ShowBalloonTip(2000, "Arthur Type", "Still loading the model - try again in a moment.", ToolTipIcon.Info);
            return;
        }

        _busy = true;
        _icon.Text = "Arthur Type - reading screen...";
        try
        {
            var context = await ScreenContextReader.CaptureAsync();
            if (string.IsNullOrWhiteSpace(context.Text))
            {
                _icon.ShowBalloonTip(2500, "Arthur Type",
                    "Couldn't find any readable text on screen.", ToolTipIcon.Warning);
                return;
            }

            _icon.Text = $"Arthur Type - writing (via {context.Source})...";
            var reply = await _engine.GenerateAsync(context.Text);

            if (string.IsNullOrWhiteSpace(reply))
            {
                _icon.ShowBalloonTip(2000, "Arthur Type", "Arthur didn't produce a reply.", ToolTipIcon.Warning);
                return;
            }

            // Small delay so the OS's own key-up events from the hotkey
            // combo (Ctrl+Alt+Space) are fully released before we start
            // synthesizing new keystrokes - avoids them getting interpreted
            // as still-held modifiers by the target app.
            await Task.Delay(120);
            Native.TypeUnicodeText(reply);
        }
        catch (Exception ex)
        {
            _icon.ShowBalloonTip(4000, "Arthur Type", $"Something went wrong: {ex.Message}", ToolTipIcon.Error);
        }
        finally
        {
            _icon.Text = "Arthur Type - ready (Ctrl+Alt+Space)";
            _busy = false;
        }
    }

    public void Dispose()
    {
        _hotkeyWindow.Dispose();
        _engine.Dispose();
        _icon.Visible = false;
        _icon.Dispose();
    }
}
