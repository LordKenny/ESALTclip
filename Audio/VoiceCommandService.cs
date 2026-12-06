using System.Speech.Recognition;

namespace ClipForge.Audio;

internal sealed class VoiceCommandService : IDisposable
{
    private SpeechRecognitionEngine? _engine;
    public static IReadOnlyList<RecognizerInfo> Recognizers() => SpeechRecognitionEngine.InstalledRecognizers();
    public void Start(string phrase, string id, Action recognized)
    {
        Dispose();
        var recognizers = Recognizers();
        var info = recognizers.FirstOrDefault(r => r.Id == id)
            ?? recognizers.FirstOrDefault(r => r.Culture.Name == "en-US")
            ?? recognizers.FirstOrDefault()
            ?? throw new InvalidOperationException("Aucun moteur vocal Windows compatible installé.");
        if (string.IsNullOrWhiteSpace(phrase) || phrase.Length > 120)
            throw new InvalidOperationException("La commande vocale doit contenir 1 à 120 caractères.");
        var engine = new SpeechRecognitionEngine(info);
        try
        {
            var grammar = new GrammarBuilder { Culture = info.Culture };
            grammar.Append(phrase.Trim());
            engine.LoadGrammar(new Grammar(grammar));
            engine.SpeechRecognized += (_, e) =>
            {
                if (e.Result.Confidence >= 0.70f && string.Equals(e.Result.Text, phrase.Trim(), StringComparison.OrdinalIgnoreCase))
                    recognized();
            };
            engine.SetInputToDefaultAudioDevice();
            engine.RecognizeAsync(RecognizeMode.Multiple);
            _engine = engine;
        }
        catch { engine.Dispose(); throw; }
    }
    public void Dispose()
    {
        var engine = _engine;
        _engine = null;
        if (engine is null) return;
        try { engine.RecognizeAsyncCancel(); } catch (InvalidOperationException) { }
        engine.Dispose();
    }
}
