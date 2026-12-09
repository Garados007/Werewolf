using System.Collections.Generic;
using System.Linq;

namespace W5Logic;

/// <summary>
/// Methods of newer .NET versions that the compiler uses; this project targets netstandard2.0, so
/// it can run inside a Roslyn source generator.
/// </summary>
internal static class Polyfills
{
    public static bool StartsWith(this string text, char value)
        => text.Length > 0 && text[0] == value;

    public static IOrderedEnumerable<T> Order<T>(this IEnumerable<T> source, IComparer<T> comparer)
        => source.OrderBy(x => x, comparer);

    public static bool TryAdd<K, V>(this Dictionary<K, V> dict, K key, V value)
        where K : notnull
    {
        if (dict.ContainsKey(key))
            return false;
        dict.Add(key, value);
        return true;
    }

    public static bool TryPop<T>(this Stack<T> stack, out T result)
    {
        if (stack.Count == 0)
        {
            result = default!;
            return false;
        }
        result = stack.Pop();
        return true;
    }

    public static bool TryDequeue<T>(this Queue<T> queue, out T result)
    {
        if (queue.Count == 0)
        {
            result = default!;
            return false;
        }
        result = queue.Dequeue();
        return true;
    }

    public static void Deconstruct<K, V>(this KeyValuePair<K, V> pair, out K key, out V value)
    {
        key = pair.Key;
        value = pair.Value;
    }
}
