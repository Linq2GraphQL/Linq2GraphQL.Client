using System.Collections.Concurrent;

namespace Linq2GraphQL.Client;

public abstract class GraphInputBase
{
    private ConcurrentDictionary<string, object> Values { get; } = new();

    internal Dictionary<string, object> GetValues()
    {
        return Values.ToDictionary(e => e.Key, e => e.Value);
    }

    protected void ClearValues()
    {
        Values.Clear();
    }

    protected T GetValue<T>(string name)
    {
        if (Values.TryGetValue(name, out var value))
        {
            return (T)value;
        }

        return default;
    }


    /// <summary>
    /// Sets a field of a <c>@oneOf</c> input (see <see cref="GraphQLOneOfAttribute"/>): exactly one field may be
    /// set, and not to null. Setting the field that is already set replaces its value.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="value"/> is null, or another field is already set.
    /// </exception>
    protected void SetOneOfValue(string name, object value)
    {
        if (value == null)
        {
            throw new InvalidOperationException(
                $"{GetType().Name} is a @oneOf input: its field '{name}' cannot be set to null. Set exactly one field.");
        }

        var other = Values.Keys.FirstOrDefault(key => key != name);
        if (other != null)
        {
            throw new InvalidOperationException(
                $"{GetType().Name} is a @oneOf input and already has '{other}' set; it cannot also have '{name}'. "
                + "Set exactly one field.");
        }

        SetValue(name, value);
    }

    /// <summary>Whether no field has been set.</summary>
    internal bool IsEmpty => Values.IsEmpty;

    protected void SetValue(string name, object value)
    {
        Values.TryRemove(name, out _);
        Values.TryAdd(name, value);
    }
}