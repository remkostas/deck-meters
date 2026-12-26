using MacroDeck.Sdk.Ui;
using MacroDeck.Ui.Model.Events;
using MacroDeck.Ui.Model.Nodes;
using MacroDeck.Ui.Model.Patches;
using MacroDeck.Ui.Runtime;

namespace DeckMeters;

/// <summary>Connects one tile to its view. Closing the tile also stops its measuring.</summary>
internal sealed class MeterSession : IUiSession
{
    private readonly UiView _view;
    private readonly IDisposable? _source;

    public MeterSession(UiView view, IDisposable? source)
    {
        _view = view;
        _source = source;
        _view.Changed += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
        _view.HandlerFaulted += (_, fault)
            => Faulted?.Invoke(this, new UiSessionFaultedEventArgs(fault.Exception.Message, fault.Exception));
    }

    public event EventHandler? Changed;

    public event EventHandler<UiSessionFaultedEventArgs>? Faulted;

    public UiTree BuildTree() => _view.Tree;

    public IReadOnlyList<UiPatch> DrainPatches() => _view.DrainPatches();

    public void Dispatch(UiEvent uiEvent) => _view.Dispatch(uiEvent);

    public ValueTask DisposeAsync()
    {
        _source?.Dispose();
        _view.Dispose();
        return ValueTask.CompletedTask;
    }
}
