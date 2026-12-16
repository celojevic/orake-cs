// Newer instance methods the shared code calls, as extension methods. C# only looks at extension methods when no
// instance method fits, so they only fill in what .NET Framework 4.5 lacks.

namespace System
{
    public static class StringCompat
    {
        public static bool Contains(this string text, char value) => text.IndexOf(value) >= 0;

        public static bool Contains(this string text, string value, StringComparison comparison) => text.IndexOf(value, comparison) >= 0;

        public static bool StartsWith(this string text, char value) => text.Length > 0 && text[0] == value;

        public static bool EndsWith(this string text, char value) => text.Length > 0 && text[text.Length - 1] == value;

        public static string[] Split(this string text, char separator, StringSplitOptions options) => text.Split(new[] { separator }, options);

        public static string[] Split(this string text, char separator, int count, StringSplitOptions options = StringSplitOptions.None) =>
            text.Split(new[] { separator }, count, options);

        public static string[] Split(this string text, string separator, StringSplitOptions options = StringSplitOptions.None) =>
            text.Split(new[] { separator }, options);

        public static string Replace(this string text, string oldValue, string? newValue, StringComparison comparison)
        {
            if (comparison == StringComparison.Ordinal)
            {
                return text.Replace(oldValue, newValue);
            }

            var result = new Text.StringBuilder();
            var start = 0;
            int found;
            while ((found = text.IndexOf(oldValue, start, comparison)) >= 0)
            {
                result.Append(text, start, found - start).Append(newValue);
                start = found + oldValue.Length;
            }

            return result.Append(text, start, text.Length - start).ToString();
        }

        public static int IndexOf(this string text, char value, StringComparison comparison) => text.IndexOf(value.ToString(), comparison);
    }

    public static class SpanCompat
    {
        public static int IndexOfAnyExcept(this ReadOnlySpan<byte> span, byte value)
        {
            for (var i = 0; i < span.Length; i++)
            {
                if (span[i] != value)
                {
                    return i;
                }
            }

            return -1;
        }

        public static int IndexOfAnyExcept(this Span<byte> span, byte value) => ((ReadOnlySpan<byte>)span).IndexOfAnyExcept(value);
    }

    public static class TupleCompat
    {
        public static int CompareTo<T1, T2, T3>(this (T1, T2, T3) a, (T1, T2, T3) b)
        {
            var c = Collections.Generic.Comparer<T1>.Default.Compare(a.Item1, b.Item1);
            if (c != 0)
            {
                return c;
            }

            c = Collections.Generic.Comparer<T2>.Default.Compare(a.Item2, b.Item2);
            return c != 0 ? c : Collections.Generic.Comparer<T3>.Default.Compare(a.Item3, b.Item3);
        }

        public static int CompareTo<T1, T2>(this (T1, T2) a, (T1, T2) b)
        {
            var c = Collections.Generic.Comparer<T1>.Default.Compare(a.Item1, b.Item1);
            return c != 0 ? c : Collections.Generic.Comparer<T2>.Default.Compare(a.Item2, b.Item2);
        }
    }

    public static class CollectionCompat
    {
        public static void Deconstruct<TKey, TValue>(this Collections.Generic.KeyValuePair<TKey, TValue> pair, out TKey key, out TValue value)
        {
            key = pair.Key;
            value = pair.Value;
        }

        public static bool TryAdd<TKey, TValue>(this Collections.Generic.Dictionary<TKey, TValue> dictionary, TKey key, TValue value)
        {
            if (dictionary.ContainsKey(key))
            {
                return false;
            }

            dictionary.Add(key, value);
            return true;
        }

        public static TValue? GetValueOrDefault<TKey, TValue>(this Collections.Generic.Dictionary<TKey, TValue> dictionary, TKey key) =>
            dictionary.TryGetValue(key, out var value) ? value : default;

        public static TValue GetValueOrDefault<TKey, TValue>(this Collections.Generic.Dictionary<TKey, TValue> dictionary, TKey key, TValue fallback) =>
            dictionary.TryGetValue(key, out var value) ? value : fallback;

        public static TValue? GetValueOrDefault<TKey, TValue>(this Collections.Generic.IReadOnlyDictionary<TKey, TValue> dictionary, TKey key) =>
            dictionary.TryGetValue(key, out var value) ? value : default;

        public static TValue GetValueOrDefault<TKey, TValue>(this Collections.Generic.IReadOnlyDictionary<TKey, TValue> dictionary, TKey key, TValue fallback) =>
            dictionary.TryGetValue(key, out var value) ? value : fallback;

        public static bool Remove<TKey, TValue>(this Collections.Generic.Dictionary<TKey, TValue> dictionary, TKey key, out TValue value)
        {
            if (dictionary.TryGetValue(key, out value!))
            {
                dictionary.Remove(key);
                return true;
            }

            return false;
        }

        public static Collections.Generic.HashSet<T> ToHashSet<T>(this Collections.Generic.IEnumerable<T> items) => new(items);

        public static Collections.Generic.HashSet<T> ToHashSet<T>(this Collections.Generic.IEnumerable<T> items, Collections.Generic.IEqualityComparer<T> comparer) => new(items, comparer);

        public static Collections.Generic.IEnumerable<T> Append<T>(this Collections.Generic.IEnumerable<T> items, T item)
        {
            foreach (var existing in items)
            {
                yield return existing;
            }

            yield return item;
        }

        public static Collections.Generic.IEnumerable<T> Prepend<T>(this Collections.Generic.IEnumerable<T> items, T item)
        {
            yield return item;
            foreach (var existing in items)
            {
                yield return existing;
            }
        }

        public static Collections.Generic.IEnumerable<T[]> Chunk<T>(this Collections.Generic.IEnumerable<T> items, int size)
        {
            var chunk = new Collections.Generic.List<T>(size);
            foreach (var item in items)
            {
                chunk.Add(item);
                if (chunk.Count == size)
                {
                    yield return chunk.ToArray();
                    chunk.Clear();
                }
            }

            if (chunk.Count > 0)
            {
                yield return chunk.ToArray();
            }
        }

        public static Collections.Generic.IEnumerable<T> Take<T>(this Collections.Generic.IEnumerable<T> items, Range range) =>
            throw new NotSupportedException("Take(Range) is not available in this build.");

        public static T? MaxBy<T, TKey>(this Collections.Generic.IEnumerable<T> items, Func<T, TKey> key) =>
            items.OrderByDescending(key).FirstOrDefault();

        public static T? MinBy<T, TKey>(this Collections.Generic.IEnumerable<T> items, Func<T, TKey> key) =>
            items.OrderBy(key).FirstOrDefault();

        public static Collections.Generic.IEnumerable<T> DistinctBy<T, TKey>(this Collections.Generic.IEnumerable<T> items, Func<T, TKey> key)
        {
            var seen = new Collections.Generic.HashSet<TKey>();
            foreach (var item in items)
            {
                if (seen.Add(key(item)))
                {
                    yield return item;
                }
            }
        }
    }
}
