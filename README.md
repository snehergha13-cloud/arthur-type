# Arthur Type

A global-hotkey typing assistant. Press **Ctrl+Alt+Space** while focused in any text field, anywhere on your desktop, and Arthur reads what's on screen and types a short reply for you — replying to a text, writing an IG comment, filling a search box, whatever's in front of you.

## How it actually works

1. **Read the screen** (`ScreenContextReader.cs`) — tries UI Automation first (instant, accurate, reads the real text most native/Electron apps expose), and only falls back to OCR (Windows' own built-in `Windows.Media.Ocr` — nothing extra to download) if UIA comes back essentially empty, which happens on canvas/image-rendered UI.
2. **Generate a short reply** (`ArthurEngine.cs`) — native `onnxruntime-genai` inference (no browser/WASM anywhere in this app), capped at 48 new tokens and greedy decoding, with a system prompt explicitly asking for the shortest natural reply rather than an essay.
3. **Type it in** (`Native.cs`) — `SendInput` synthesizes real keyboard events into whatever control currently has focus. This is deliberately not UI Automation's `ValuePattern.SetValue` — a lot of apps (most chat/web UIs) don't implement that, but every app accepts synthesized keystrokes, since to the OS it looks identical to you typing.

## 1. Drop in your model

Same model, different export than the browser build — this needs the **Model Builder** ONNX Runtime GenAI format, not the Transformers.js/Xenova export:

```bash
pip install onnxruntime-genai
python -m onnxruntime_genai.models.builder \
  -i "path/to/Arthur-Gemma-3-270M-IT" \
  -o "path/to/Arthur-Gemma-3-270M-genai" \
  -p int4 -e cpu
```

Then drop the output folder here:

```
ArthurType/
  model/
    Arthur-Gemma-3-270M-genai/
      genai_config.json
      model.onnx
      ...
```

(If you already went through this conversion for the earlier native-host scoping work, reuse that same output folder.)

## 2. Build the .exe

Requires the .NET 8 SDK on the machine you build on (not the machine you run it on).

**Framework-dependent (lighter — a few MB, needs .NET 8 Desktop Runtime installed on the target machine, which is free/common):**
```bash
cd ArthurType
dotnet publish -c Release
```

**Self-contained (heavier — ~70-100MB, but runs on a machine with nothing pre-installed):**
```bash
dotnet publish -c Release --self-contained true -p:PublishSingleFile=true
```

Either way you get a single `ArthurType.exe` under `bin\Release\net8.0-windows10.0.19041.0\win-x64\publish\` — copy that whole `publish` folder (it still needs the `model/` folder and the ONNX Runtime native DLLs sitting next to it) wherever you want to run it from.

## 3. Run it

Double-click `ArthurType.exe`. It sits in the system tray — no window, nothing in your taskbar. Tray tooltip shows load/ready status. Click any text field anywhere, hit **Ctrl+Alt+Space**, wait a beat, and the reply gets typed in.

## Honest limitations (v1)

- **I couldn't compile or run this** — no Windows/.NET toolchain in the sandbox I built it in. Written carefully against documented WinForms, UI Automation, `Windows.Media.Ocr`, and `onnxruntime-genai` APIs, but treat it as a correct starting point to build and debug on your actual machine, not tested code.
- **No way to tell it *what* to reply beyond "continue this"** yet — it just reads the screen and continues/replies to whatever's there. If you want to type an instruction first (like "say I'm running late") and have Arthur follow that instead of just replying blindly, that's what the unused `instruction` parameter on `ArthurEngine.GenerateAsync` is scaffolded for — wiring up a way to capture that (e.g. type your instruction into a specific field first, or a second hotkey that prompts for one) is a natural next step.
- **OCR needs a language pack.** `OcrEngine.TryCreateFromUserProfileLanguages()` returns `null` if Windows has no OCR language installed — Settings → Time & Language → Language & Region → your language → Options → install "Optical character recognition." Most Windows installs already have this for the display language, but worth checking.
- **No stop button / undo** if it types something wrong — closing focus or Ctrl+Z in the target app is your escape hatch for now.
- **Hotkey conflict handling is minimal** — if Ctrl+Alt+Space is already bound elsewhere, you'll get a tray balloon saying so; change the binding in `TrayApp.cs` (`_hotkeyWindow.Register(...)`, uses standard `VK_*` codes) if that happens.
- **No code signing / installer** — this is a plain `.exe`, so Windows SmartScreen will likely flag it on first run on someone else's machine. Fine for personal use; worth signing if you ever share it.
