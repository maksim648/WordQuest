using System.Runtime.InteropServices;

namespace WordQuest.UI.Services;

/// <summary>Короткі системні звуки для подій (без зовнішніх медіафайлів, повністю офлайн).</summary>
public sealed class SoundService
{
    private const uint SimpleBeep = 0xFFFFFFFF;
    private const uint Ok = 0x00000000;
    private const uint Error = 0x00000010;
    private const uint Warning = 0x00000030;
    private const uint Info = 0x00000040;

    [DllImport("user32.dll")]
    private static extern bool MessageBeep(uint uType);

    /// <summary>Вмикається/вимикається з налаштувань профілю (SoundEnabled).</summary>
    public bool Enabled { get; set; } = true;

    public void Click() => Play(SimpleBeep);
    public void Correct() => Play(Ok);
    public void Wrong() => Play(Error);
    public void Achievement() => Play(Info);
    public void LevelUp() => Play(Info);
    public void Finish() => Play(Ok);
    public void Reminder() => Play(Warning);

    private void Play(uint type)
    {
        if (!Enabled) return;
        try { MessageBeep(type); } catch { /* звук не критичний */ }
    }
}
