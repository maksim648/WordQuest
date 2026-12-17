using System.Globalization;
using System.Speech.Synthesis;

namespace WordQuest.Infrastructure.Speech;

/// <summary>Озвучення слів системним TTS Windows (офлайн, без мережі).</summary>
public sealed class TtsService : IDisposable
{
    private readonly object _gate = new();
    private SpeechSynthesizer? _synth;
    private bool _failed;

    public bool IsAvailable
    {
        get
        {
            lock (_gate)
            {
                if (_failed) return false;
                try { return Ensure() is not null; }
                catch { _failed = true; return false; }
            }
        }
    }

    private SpeechSynthesizer? Ensure()
    {
        if (_synth is not null) return _synth;
        try { _synth = new SpeechSynthesizer(); }
        catch { _failed = true; }
        return _synth;
    }

    public void Speak(string text, string? languageCode = null, int rate = 0)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        lock (_gate)
        {
            if (_failed) return;
            try
            {
                var synth = Ensure();
                if (synth is null) return;
                synth.SpeakAsyncCancelAll();
                var culture = MapCulture(languageCode);
                try
                {
                    var voice = synth.GetInstalledVoices(culture).FirstOrDefault(v => v.Enabled)?.VoiceInfo;
                    if (voice is not null) synth.SelectVoice(voice.Name);
                }
                catch { /* використовуємо голос за замовчуванням */ }
                synth.Rate = Math.Clamp(rate, -10, 10);
                synth.SpeakAsync(text);
            }
            catch { _failed = true; }
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            try { _synth?.SpeakAsyncCancelAll(); } catch { }
        }
    }

    private static CultureInfo MapCulture(string? code) => (code ?? "en").Trim().ToLowerInvariant() switch
    {
        "uk" or "uk-ua" => new CultureInfo("uk-UA"),
        "de" or "de-de" => new CultureInfo("de-DE"),
        "pl" or "pl-pl" => new CultureInfo("pl-PL"),
        _ => new CultureInfo("en-US"),
    };

    public void Dispose()
    {
        lock (_gate)
        {
            try { _synth?.Dispose(); } catch { }
            _synth = null;
        }
    }
}
