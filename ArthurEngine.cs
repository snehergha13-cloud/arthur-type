using Microsoft.ML.OnnxRuntimeGenAI;

namespace ArthurType;

/// <summary>
/// Loads Arthur once and generates short completions. Deliberately not
/// streamed - replies here are meant to be a handful of words, so it's
/// simpler and just as fast to generate the whole thing then type it in
/// one shot.
/// </summary>
internal sealed class ArthurEngine : IDisposable
{
    private readonly string _modelPath;
    private Model? _model;
    private Tokenizer? _tokenizer;

    // Keep this tight: the goal is a short, natural completion, not an
    // essay. Raising this is the main knob if replies feel cut off.
    private const int MaxNewTokens = 48;

    private const string SystemPrompt =
        "You are Arthur, typing on the user's behalf. You will be shown the " +
        "text currently visible on their screen (a conversation, a search box, " +
        "a caption field, etc). Write only what they should type next - a short, " +
        "natural reply or completion in their voice. Use as few words as " +
        "possible while still sounding like a real message. Never explain " +
        "yourself, never add quotes or labels, never write more than one or " +
        "two short sentences. Output nothing but the text to type.";

    public bool IsLoaded => _model != null;

    public ArthurEngine(string modelPath)
    {
        _modelPath = modelPath;
    }

    public Task LoadAsync() => Task.Run(() =>
    {
        if (_model != null) return;
        _model = new Model(_modelPath);
        _tokenizer = new Tokenizer(_model);
    });

    /// <summary>
    /// context: whatever text was read off the screen (UIA or OCR).
    /// instruction: optional - if the user typed something before hitting
    /// the hotkey (e.g. "say I'm running 10 min late"), that takes priority
    /// over just continuing the conversation blindly.
    /// </summary>
    public async Task<string> GenerateAsync(string context, string? instruction = null)
    {
        if (_model == null || _tokenizer == null)
            throw new InvalidOperationException("Arthur is not loaded yet - call LoadAsync first.");

        var userTurn = string.IsNullOrWhiteSpace(instruction)
            ? $"Here is what's on screen:\n\n{Truncate(context)}\n\nWrite the next short reply/message to type."
            : $"Here is what's on screen:\n\n{Truncate(context)}\n\nThe user wants you to write: {instruction}\n" +
              "Write it as a short, natural message matching that intent.";

        var prompt =
            "<start_of_turn>system\n" + SystemPrompt + "<end_of_turn>\n" +
            "<start_of_turn>user\n" + userTurn + "<end_of_turn>\n" +
            "<start_of_turn>model\n";

        return await Task.Run(() =>
        {
            var sequences = _tokenizer.Encode(prompt);

            using var generatorParams = new GeneratorParams(_model);
            generatorParams.SetSearchOption("max_length", MaxNewTokens);
            // Greedy: cheapest decode, and for "type this for me" the goal is
            // a plausible single answer, not creative variety.

            using var generator = new Generator(_model, generatorParams);
            generator.AppendTokenSequences(sequences);

            while (!generator.IsDone())
                generator.GenerateNextToken();

            var outputIds = generator.GetSequence(0);
            var decoded = _tokenizer.Decode(outputIds);

            return CleanUp(decoded, prompt);
        });
    }

    private static string Truncate(string text, int maxChars = 2000)
    {
        // Screen context can be long (a whole OCR'd window); Arthur only
        // needs enough of it to reply sensibly, and a shorter prompt means
        // fewer tokens to process before generation even starts - this
        // matters more than MaxNewTokens for perceived speed on this CPU.
        if (text.Length <= maxChars) return text;
        return "..." + text[^maxChars..];
    }

    private static string CleanUp(string decoded, string prompt)
    {
        var text = decoded;
        var modelTurnMarker = "<start_of_turn>model\n";
        var idx = text.LastIndexOf(modelTurnMarker, StringComparison.Ordinal);
        if (idx >= 0) text = text[(idx + modelTurnMarker.Length)..];

        text = text.Replace("<end_of_turn>", "").Trim();

        // Strip a leading/trailing quote if Arthur wrapped the reply in one -
        // common small-model habit, not wanted when we're about to type it
        // directly into a message box.
        if (text.Length >= 2 && text[0] == '"' && text[^1] == '"')
            text = text[1..^1].Trim();

        return text;
    }

    public void Dispose()
    {
        _tokenizer?.Dispose();
        _model?.Dispose();
    }
}
