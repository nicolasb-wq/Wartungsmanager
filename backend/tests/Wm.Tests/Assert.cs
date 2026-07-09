namespace Wm.Tests;

/// <summary>Bewusst xUnit-kompatible Signaturen — erleichtert spätere Portierung.</summary>
public static class Assert
{
    public sealed class AssertException(string message) : Exception(message);

    public static void True(bool condition, string? message = null)
    {
        if (!condition) throw new AssertException(message ?? "Erwartet: true.");
    }

    public static void False(bool condition, string? message = null)
    {
        if (condition) throw new AssertException(message ?? "Erwartet: false.");
    }

    public static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new AssertException($"Erwartet: {expected}, tatsächlich: {actual}.");
    }

    public static void Empty<T>(IReadOnlyCollection<T> collection)
    {
        if (collection.Count != 0)
            throw new AssertException($"Erwartet: leer, tatsächlich {collection.Count} Elemente.");
    }

    public static void Single<T>(IReadOnlyCollection<T> collection)
    {
        if (collection.Count != 1)
            throw new AssertException($"Erwartet: genau 1 Element, tatsächlich {collection.Count}.");
    }

    public static TException Throws<TException>(Action action) where TException : Exception
    {
        try { action(); }
        catch (TException ex) { return ex; }
        catch (Exception ex)
        {
            throw new AssertException(
                $"Erwartet: {typeof(TException).Name}, geworfen: {ex.GetType().Name}.");
        }
        throw new AssertException($"Erwartet: {typeof(TException).Name}, nichts geworfen.");
    }
}
