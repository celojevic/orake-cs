// Types the C# compiler needs that .NET Framework 4.5 lacks, or that it would otherwise generate itself with an
// [AttributeUsage] attribute (which the Player.IO code checker rejects). None of them carry [AttributeUsage].

namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit
    {
    }

    internal sealed class RefSafetyRulesAttribute : Attribute
    {
        public RefSafetyRulesAttribute(int version)
        {
            Version = version;
        }

        public readonly int Version;
    }

    internal sealed class IsReadOnlyAttribute : Attribute
    {
    }

    internal sealed class NullableAttribute : Attribute
    {
        public NullableAttribute(byte value)
        {
            NullableFlags = new[] { value };
        }

        public NullableAttribute(byte[] value)
        {
            NullableFlags = value;
        }

        public readonly byte[] NullableFlags;
    }

    internal sealed class NullableContextAttribute : Attribute
    {
        public NullableContextAttribute(byte value)
        {
            Flag = value;
        }

        public readonly byte Flag;
    }

    internal sealed class NullablePublicOnlyAttribute : Attribute
    {
        public NullablePublicOnlyAttribute(bool value)
        {
            IncludesInternals = value;
        }

        public readonly bool IncludesInternals;
    }

    internal sealed class TupleElementNamesAttribute : Attribute
    {
        public TupleElementNamesAttribute(string?[] transformNames)
        {
            TransformNames = transformNames;
        }

        public IList<string?> TransformNames { get; }
    }

    internal sealed class ScopedRefAttribute : Attribute
    {
    }

    internal sealed class ParamCollectionAttribute : Attribute
    {
    }
}

namespace System.Diagnostics.CodeAnalysis
{
    internal sealed class NotNullWhenAttribute : Attribute
    {
        public NotNullWhenAttribute(bool returnValue)
        {
            ReturnValue = returnValue;
        }

        public bool ReturnValue { get; }
    }

    internal sealed class MaybeNullWhenAttribute : Attribute
    {
        public MaybeNullWhenAttribute(bool returnValue)
        {
            ReturnValue = returnValue;
        }

        public bool ReturnValue { get; }
    }

    internal sealed class NotNullIfNotNullAttribute : Attribute
    {
        public NotNullIfNotNullAttribute(string parameterName)
        {
            ParameterName = parameterName;
        }

        public string ParameterName { get; }
    }

    internal sealed class MemberNotNullAttribute : Attribute
    {
        public MemberNotNullAttribute(params string[] members)
        {
            Members = members;
        }

        public string[] Members { get; }
    }

    internal sealed class MemberNotNullWhenAttribute : Attribute
    {
        public MemberNotNullWhenAttribute(bool returnValue, params string[] members)
        {
            ReturnValue = returnValue;
            Members = members;
        }

        public bool ReturnValue { get; }

        public string[] Members { get; }
    }

    internal sealed class NotNullAttribute : Attribute
    {
    }

    internal sealed class MaybeNullAttribute : Attribute
    {
    }

    internal sealed class AllowNullAttribute : Attribute
    {
    }

    internal sealed class DoesNotReturnAttribute : Attribute
    {
    }
}

namespace System
{
    /// <summary>Tuples: the compiler maps <c>(a, b)</c> onto these.</summary>
    public struct ValueTuple<T1, T2> : IEquatable<ValueTuple<T1, T2>>
    {
        public T1 Item1;
        public T2 Item2;

        public ValueTuple(T1 item1, T2 item2)
        {
            Item1 = item1;
            Item2 = item2;
        }

        public bool Equals(ValueTuple<T1, T2> other) =>
            EqualityComparer<T1>.Default.Equals(Item1, other.Item1) && EqualityComparer<T2>.Default.Equals(Item2, other.Item2);

        public override bool Equals(object? obj) => obj is ValueTuple<T1, T2> other && Equals(other);

        public override int GetHashCode() => Hash.Combine(Item1, Item2);

        public override string ToString() => $"({Item1}, {Item2})";
    }

    public struct ValueTuple<T1, T2, T3> : IEquatable<ValueTuple<T1, T2, T3>>
    {
        public T1 Item1;
        public T2 Item2;
        public T3 Item3;

        public ValueTuple(T1 item1, T2 item2, T3 item3)
        {
            Item1 = item1;
            Item2 = item2;
            Item3 = item3;
        }

        public bool Equals(ValueTuple<T1, T2, T3> other) =>
            EqualityComparer<T1>.Default.Equals(Item1, other.Item1) && EqualityComparer<T2>.Default.Equals(Item2, other.Item2)
            && EqualityComparer<T3>.Default.Equals(Item3, other.Item3);

        public override bool Equals(object? obj) => obj is ValueTuple<T1, T2, T3> other && Equals(other);

        public override int GetHashCode() => Hash.Combine(Hash.Combine(Item1, Item2), Item3);

        public override string ToString() => $"({Item1}, {Item2}, {Item3})";
    }

    public struct ValueTuple<T1, T2, T3, T4> : IEquatable<ValueTuple<T1, T2, T3, T4>>
    {
        public T1 Item1;
        public T2 Item2;
        public T3 Item3;
        public T4 Item4;

        public ValueTuple(T1 item1, T2 item2, T3 item3, T4 item4)
        {
            Item1 = item1;
            Item2 = item2;
            Item3 = item3;
            Item4 = item4;
        }

        public bool Equals(ValueTuple<T1, T2, T3, T4> other) =>
            EqualityComparer<T1>.Default.Equals(Item1, other.Item1) && EqualityComparer<T2>.Default.Equals(Item2, other.Item2)
            && EqualityComparer<T3>.Default.Equals(Item3, other.Item3) && EqualityComparer<T4>.Default.Equals(Item4, other.Item4);

        public override bool Equals(object? obj) => obj is ValueTuple<T1, T2, T3, T4> other && Equals(other);

        public override int GetHashCode() => Hash.Combine(Hash.Combine(Item1, Item2), Hash.Combine(Item3, Item4));

        public override string ToString() => $"({Item1}, {Item2}, {Item3}, {Item4})";
    }

    public struct ValueTuple<T1, T2, T3, T4, T5> : IEquatable<ValueTuple<T1, T2, T3, T4, T5>>
    {
        public T1 Item1;
        public T2 Item2;
        public T3 Item3;
        public T4 Item4;
        public T5 Item5;

        public ValueTuple(T1 item1, T2 item2, T3 item3, T4 item4, T5 item5)
        {
            Item1 = item1;
            Item2 = item2;
            Item3 = item3;
            Item4 = item4;
            Item5 = item5;
        }

        public bool Equals(ValueTuple<T1, T2, T3, T4, T5> other) =>
            EqualityComparer<T1>.Default.Equals(Item1, other.Item1) && EqualityComparer<T2>.Default.Equals(Item2, other.Item2)
            && EqualityComparer<T3>.Default.Equals(Item3, other.Item3) && EqualityComparer<T4>.Default.Equals(Item4, other.Item4)
            && EqualityComparer<T5>.Default.Equals(Item5, other.Item5);

        public override bool Equals(object? obj) => obj is ValueTuple<T1, T2, T3, T4, T5> other && Equals(other);

        public override int GetHashCode() => Hash.Combine(Hash.Combine(Item1, Item2), Hash.Combine(Hash.Combine(Item3, Item4), Item5));

        public override string ToString() => $"({Item1}, {Item2}, {Item3}, {Item4}, {Item5})";
    }

    internal static class Hash
    {
        public static int Combine<TA, TB>(TA a, TB b) =>
            unchecked(((a is null ? 0 : EqualityComparer<TA>.Default.GetHashCode(a)) * 397) ^ (b is null ? 0 : EqualityComparer<TB>.Default.GetHashCode(b)));
    }

    /// <summary>The compiler uses this for <c>^1</c> on arrays and strings.</summary>
    public readonly struct Index
    {
        private readonly int _value;

        public Index(int value, bool fromEnd = false)
        {
            _value = fromEnd ? ~value : value;
        }

        public bool IsFromEnd => _value < 0;

        public int Value => _value < 0 ? ~_value : _value;

        public static Index FromStart(int value) => new(value);

        public static Index FromEnd(int value) => new(value, true);

        public int GetOffset(int length) => IsFromEnd ? length - Value : Value;

        public static implicit operator Index(int value) => FromStart(value);
    }

    public readonly struct Range
    {
        public Range(Index start, Index end)
        {
            Start = start;
            End = end;
        }

        public Index Start { get; }

        public Index End { get; }

        public static Range StartAt(Index start) => new(start, Index.FromEnd(0));

        public static Range EndAt(Index end) => new(Index.FromStart(0), end);

        public static Range All => new(Index.FromStart(0), Index.FromEnd(0));
    }
}
