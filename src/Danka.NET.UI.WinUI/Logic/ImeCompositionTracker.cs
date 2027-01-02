namespace Danka.NET.UI.WinUI;

internal sealed class ImeCompositionTracker
{
    private readonly HashSet<object> active = new(ReferenceEqualityComparer.Instance);

    public bool IsComposing => active.Count != 0;
    public bool IsComposingIn(object field) => active.Contains(field);
    public event Action? Changed;
    public event Action? FocusLost;

    public void Start(object field)
    {
        if (active.Add(field) && active.Count == 1) Changed?.Invoke();
    }

    public void End(object field)
    {
        if (active.Remove(field) && !IsComposing) Changed?.Invoke();
    }

    public void Leave(object field)
    {
        End(field);
        if (!IsComposing) FocusLost?.Invoke();
    }
}
