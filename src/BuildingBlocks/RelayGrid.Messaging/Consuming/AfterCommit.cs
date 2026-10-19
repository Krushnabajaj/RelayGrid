namespace RelayGrid.Messaging.Consuming;

/// <summary>
/// Scoped: lets a message handler run code only after the consumer's transaction has committed, for example waking
/// a dispatcher. Waking it earlier would let it look for rows that aren't visible yet.
/// </summary>
public sealed class AfterCommit
{
    private readonly List<Action> _actions = [];

    public void Add(Action action) => _actions.Add(action);

    internal void Run()
    {
        foreach (var action in _actions)
        {
            action();
        }

        _actions.Clear();
    }
}
