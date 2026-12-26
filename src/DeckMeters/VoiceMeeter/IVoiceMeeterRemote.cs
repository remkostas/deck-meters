namespace DeckMeters.VoiceMeeter;

/// <summary>What the meters need from VoiceMeeter. Used from one thread only, as its documentation demands.</summary>
internal interface IVoiceMeeterRemote : IDisposable
{
    /// <summary>1 is VoiceMeeter, 2 Banana, 3 Potato; 0 when it is not running.</summary>
    int Edition();

    /// <summary>The loudest channel of a strip after its fader and mute, 1 is the loudest possible.</summary>
    float Peak(int firstChannel, int count);

    /// <param name="strip">Counted from the left, starting at 1.</param>
    bool Muted(int strip);
}
