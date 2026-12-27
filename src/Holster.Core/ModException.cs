namespace Holster;

/// <summary>Something the user can understand and act on. The message is shown as it is.</summary>
public sealed class ModException(string message, Exception? inner = null) : Exception(message, inner);
