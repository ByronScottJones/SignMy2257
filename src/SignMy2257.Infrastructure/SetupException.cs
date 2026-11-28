namespace SignMy2257.Infrastructure;

/// <summary>A fatal startup problem whose message is safe to show to the operator.</summary>
public sealed class SetupException(string message, Exception? inner = null) : Exception(message, inner);
