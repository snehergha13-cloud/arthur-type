using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Automation;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace ArthurType;

internal sealed record ScreenContext(string Text, string Source);

/// <summary>
/// Reads "what's on screen" two ways:
///   1. UI Automation - instant and accurate, but only sees text that the
///      target app actually exposes through accessibility APIs. Most native
///      Windows apps and a lot of Electron/browser UI work fine; anything
///      rendered to a canvas (some web chat UIs) shows up as nothing.
///   2. OCR fallback (Windows' built-in Windows.Media.Ocr, no extra
///      download) - screenshots the foreground window and reads pixels.
///      Slower and less precise, but works on literally anything visible.
/// UIA is tried first since it's both cheaper and more accurate; OCR only
/// kicks in when UIA comes back essentially empty.
/// </summary>
internal static class ScreenContextReader
{
    private const int MinUsefulUiaChars = 15;
    private const int MaxElementsToWalk = 400;

    public static async Task<ScreenContext> CaptureAsync()
    {
        var uiaText = TryReadViaUiAutomation();
        if (uiaText.Length >= MinUsefulUiaChars)
            return new ScreenContext(uiaText, "accessibility tree");

        var ocrText = await TryReadViaOcrAsync();
        if (!string.IsNullOrWhiteSpace(ocrText))
            return new ScreenContext(ocrText, "OCR");

        // Neither source found much - still return whichever had anything,
        // so the caller can decide whether to proceed or bail out.
        return new ScreenContext(uiaText.Length > 0 ? uiaText : ocrText, "partial");
    }

    // --- UI Automation ---------------------------------------------------

    private static string TryReadViaUiAutomation()
    {
        try
        {
            var focused = AutomationElement.FocusedElement;
            if (focused == null) return "";

            var window = WalkToWindow(focused) ?? focused;

            var lines = new List<string>();
            var seen = new HashSet<string>();
            var walker = TreeWalker.RawViewWalker;
            var stopwatch = Stopwatch.StartNew();

            void Walk(AutomationElement element, int depth)
            {
                if (lines.Count >= MaxElementsToWalk || stopwatch.ElapsedMilliseconds > 800)
                    return;

                string? text = null;
                try
                {
                    if (element.TryGetCurrentPattern(ValuePattern.Pattern, out var vp))
                        text = ((ValuePattern)vp).Current.Value;
                    else if (element.TryGetCurrentPattern(TextPattern.Pattern, out var tp))
                        text = ((TextPattern)tp).DocumentRange.GetText(2000);
                    else
                        text = element.Current.Name;
                }
                catch
                {
                    // Some elements throw on property access if the app is
                    // mid-repaint; just skip them rather than fail the whole read.
                }

                if (!string.IsNullOrWhiteSpace(text) && text.Length > 1 && seen.Add(text))
                    lines.Add(text.Trim());

                var child = walker.GetFirstChild(element);
                while (child != null && lines.Count < MaxElementsToWalk)
                {
                    Walk(child, depth + 1);
                    child = walker.GetNextSibling(child);
                }
            }

            Walk(window, 0);
            return string.Join("\n", lines);
        }
        catch
        {
            return "";
        }
    }

    private static AutomationElement? WalkToWindow(AutomationElement element)
    {
        try
        {
            var walker = TreeWalker.ControlViewWalker;
            var current = element;
            for (int i = 0; i < 25 && current != null; i++)
            {
                if (current.Current.ControlType == ControlType.Window)
                    return current;
                current = walker.GetParent(current);
            }
        }
        catch { /* fall through */ }
        return null;
    }

    // --- OCR fallback ------------------------------------------------------

    private static async Task<string> TryReadViaOcrAsync()
    {
        try
        {
            using var bitmap = CaptureForegroundWindow();
            if (bitmap == null) return "";

            var engine = OcrEngine.TryCreateFromUserProfileLanguages();
            if (engine == null) return ""; // no OCR language pack installed

            using var stream = new InMemoryRandomAccessStream();
            bitmap.Save(stream.AsStream(), ImageFormat.Bmp);
            stream.Seek(0);

            var decoder = await BitmapDecoder.CreateAsync(stream);
            var softwareBitmap = await decoder.GetSoftwareBitmapAsync();

            var result = await engine.RecognizeAsync(softwareBitmap);
            return result.Text;
        }
        catch
        {
            return "";
        }
    }

    private static Bitmap? CaptureForegroundWindow()
    {
        var hwnd = Native.GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return null;
        if (!Native.GetWindowRect(hwnd, out var rect)) return null;
        if (rect.Width <= 0 || rect.Height <= 0) return null;

        var bitmap = new Bitmap(rect.Width, rect.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bitmap);
        g.CopyFromScreen(rect.Left, rect.Top, 0, 0, bitmap.Size, CopyPixelOperation.SourceCopy);
        return bitmap;
    }
}
