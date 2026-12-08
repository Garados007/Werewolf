using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace W5Logic.GrammarGen;

/// <summary>
/// An immutable set of UTF-16 code units as sorted, disjoint, non-adjacent inclusive ranges.
/// </summary>
internal sealed class CharSet : IEquatable<CharSet>
{
    public const char MaxChar = char.MaxValue;

    private readonly (char From, char To)[] ranges;

    private CharSet((char, char)[] normalized) => ranges = normalized;

    public static CharSet Empty { get; } = new([]);

    public static CharSet All { get; } = new([('\0', MaxChar)]);

    public static CharSet Single(char c) => new([(c, c)]);

    public static CharSet Range(char from, char to)
        => from <= to ? new([(from, to)]) : throw new ArgumentException("from > to");

    public static CharSet FromRanges(IEnumerable<(char From, char To)> ranges)
        => new(Normalize(ranges));

    public IReadOnlyList<(char From, char To)> Ranges => ranges;

    public bool IsEmpty => ranges.Length == 0;

    public int Count => ranges.Sum(x => x.To - x.From + 1);

    public bool Contains(char c)
    {
        int lo = 0, hi = ranges.Length - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (c < ranges[mid].From)
                hi = mid - 1;
            else if (c > ranges[mid].To)
                lo = mid + 1;
            else return true;
        }
        return false;
    }

    private static (char, char)[] Normalize(IEnumerable<(char From, char To)> input)
    {
        var sorted = input.Where(x => x.From <= x.To).OrderBy(x => x.From).ThenBy(x => x.To).ToList();
        var result = new List<(char, char)>();
        foreach (var (from, to) in sorted)
        {
            if (result.Count > 0 && from <= result[^1].Item2 + 1)
            {
                var last = result[^1];
                result[^1] = (last.Item1, (char)Math.Max(last.Item2, to));
            }
            else result.Add((from, to));
        }
        return [.. result];
    }

    public CharSet Union(CharSet other)
        => new(Normalize(ranges.Concat(other.ranges)));

    public CharSet Complement()
    {
        var result = new List<(char, char)>();
        int next = 0;
        foreach (var (from, to) in ranges)
        {
            if (from > next)
                result.Add(((char)next, (char)(from - 1)));
            next = to + 1;
        }
        if (next <= MaxChar)
            result.Add(((char)next, MaxChar));
        return new([.. result]);
    }

    public CharSet Intersect(CharSet other)
        => Complement().Union(other.Complement()).Complement();

    public CharSet Subtract(CharSet other)
        => Intersect(other.Complement());

    public bool Overlaps(CharSet other) => !Intersect(other).IsEmpty;

    public bool Equals(CharSet? other)
        => other is not null && ranges.AsSpan().SequenceEqual(other.ranges);

    public override bool Equals(object? obj) => Equals(obj as CharSet);

    public override int GetHashCode()
    {
        int hash = 17;
        foreach (var (from, to) in ranges)
            hash = (hash * 31 + from) * 31 + to;
        return hash;
    }

    public static string Escape(char c) => c switch
    {
        '\n' => "\\n",
        '\r' => "\\r",
        '\t' => "\\t",
        '\\' => "\\\\",
        '\'' => "\\'",
        ']' => "\\]",
        '-' => "\\-",
        < ' ' or > '~' => $"\\u{(int)c:X4}",
        _ => c.ToString(),
    };

    public override string ToString()
    {
        if (ranges.Length == 1 && ranges[0] == ('\0', MaxChar))
            return ".";
        var sb = new StringBuilder("[");
        foreach (var (from, to) in ranges)
        {
            _ = sb.Append(Escape(from));
            if (to > from)
                _ = sb.Append('-').Append(Escape(to));
        }
        return sb.Append(']').ToString();
    }

    /// <summary>
    /// Split the alphabet into the coarsest classes such that every given set is a union of
    /// classes. Characters in no set form no class. The classes are disjoint and sorted by their
    /// first character.
    /// </summary>
    public static List<CharSet> Partition(IEnumerable<CharSet> sets)
    {
        // boundaries where membership can change
        var points = new SortedSet<int>();
        var all = sets.ToList();
        foreach (var set in all)
            foreach (var (from, to) in set.ranges)
            {
                _ = points.Add(from);
                _ = points.Add(to + 1);
            }
        // every elementary interval gets a signature (which sets contain it); equal signatures merge
        var bySignature = new Dictionary<string, List<(char, char)>>(StringComparer.Ordinal);
        var order = new List<string>();
        var list = points.ToList();
        for (int i = 0; i + 1 < list.Count; i++)
        {
            var from = (char)list[i];
            var to = (char)(list[i + 1] - 1);
            var signature = new StringBuilder();
            var any = false;
            for (int s = 0; s < all.Count; s++)
            {
                var hit = all[s].Contains(from);
                any |= hit;
                _ = signature.Append(hit ? '1' : '0');
            }
            if (!any)
                continue;
            var key = signature.ToString();
            if (!bySignature.TryGetValue(key, out var group))
            {
                bySignature[key] = group = [];
                order.Add(key);
            }
            group.Add((from, to));
        }
        return [.. order.Select(x => FromRanges(bySignature[x])).OrderBy(x => x.ranges[0].From)];
    }
}
