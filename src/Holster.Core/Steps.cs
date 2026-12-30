namespace Holster;

/// <param name="Part">How far it is, from 0 to 1, or null if that can't be told.</param>
public sealed record Step(string What, double? Part = null);

/// <summary>Tells whoever started a long piece of work what is going on. Goes along with the thread, so nothing has to be passed on.</summary>
public static class Steps
{
    static readonly AsyncLocal<Action<Step>?> Now = new();

    /// <summary>Is called often and from any thread, so it should only take note.</summary>
    public static Action<Step>? Listener { get => Now.Value; set => Now.Value = value; }

    public static void Say(string what) => Now.Value?.Invoke(new Step(what));

    public static void Say(string what, long done, long all) => Now.Value?.Invoke(new Step(what, all > 0 ? Math.Clamp((double)done / all, 0, 1) : null));
}
