namespace DeckMeters;

internal interface IMicrophoneDevice : IDisposable
{
    string Name { get; }
    (float Peak, bool Muted) Read();
}