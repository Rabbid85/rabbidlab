// .NET Framework 4.6.2 has no tuples yet, the compiler takes these. They're public because a shared class returns one
using System.Collections.Generic;

namespace System
{
    internal static class TupleItems
    {
        public static int HashOf<T>(T item) => item is null ? 0 : EqualityComparer<T>.Default.GetHashCode(item);

        public static int Mix(int one, int other) => unchecked((one * 397) ^ other);

        public static bool IsSame<T>(T one, T other) => EqualityComparer<T>.Default.Equals(one, other);
    }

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
            TupleItems.IsSame(Item1, other.Item1)
            && TupleItems.IsSame(Item2, other.Item2);

        public override bool Equals(object? other) => other is ValueTuple<T1, T2> tuple && Equals(tuple);

        public override int GetHashCode()
        {
            var hash = TupleItems.HashOf(Item1);
            hash = TupleItems.Mix(hash, TupleItems.HashOf(Item2));
            return hash;
        }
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
            TupleItems.IsSame(Item1, other.Item1)
            && TupleItems.IsSame(Item2, other.Item2)
            && TupleItems.IsSame(Item3, other.Item3);

        public override bool Equals(object? other) => other is ValueTuple<T1, T2, T3> tuple && Equals(tuple);

        public override int GetHashCode()
        {
            var hash = TupleItems.HashOf(Item1);
            hash = TupleItems.Mix(hash, TupleItems.HashOf(Item2));
            hash = TupleItems.Mix(hash, TupleItems.HashOf(Item3));
            return hash;
        }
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
            TupleItems.IsSame(Item1, other.Item1)
            && TupleItems.IsSame(Item2, other.Item2)
            && TupleItems.IsSame(Item3, other.Item3)
            && TupleItems.IsSame(Item4, other.Item4);

        public override bool Equals(object? other) => other is ValueTuple<T1, T2, T3, T4> tuple && Equals(tuple);

        public override int GetHashCode()
        {
            var hash = TupleItems.HashOf(Item1);
            hash = TupleItems.Mix(hash, TupleItems.HashOf(Item2));
            hash = TupleItems.Mix(hash, TupleItems.HashOf(Item3));
            hash = TupleItems.Mix(hash, TupleItems.HashOf(Item4));
            return hash;
        }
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
            TupleItems.IsSame(Item1, other.Item1)
            && TupleItems.IsSame(Item2, other.Item2)
            && TupleItems.IsSame(Item3, other.Item3)
            && TupleItems.IsSame(Item4, other.Item4)
            && TupleItems.IsSame(Item5, other.Item5);

        public override bool Equals(object? other) => other is ValueTuple<T1, T2, T3, T4, T5> tuple && Equals(tuple);

        public override int GetHashCode()
        {
            var hash = TupleItems.HashOf(Item1);
            hash = TupleItems.Mix(hash, TupleItems.HashOf(Item2));
            hash = TupleItems.Mix(hash, TupleItems.HashOf(Item3));
            hash = TupleItems.Mix(hash, TupleItems.HashOf(Item4));
            hash = TupleItems.Mix(hash, TupleItems.HashOf(Item5));
            return hash;
        }
    }
}

namespace System.Runtime.CompilerServices
{
    /// <summary>where the compiler keeps the names of a tuple's items</summary>
    [AttributeUsage(AttributeTargets.All)]
    public sealed class TupleElementNamesAttribute : Attribute
    {
        public TupleElementNamesAttribute(string?[] transformNames)
        {
            TransformNames = transformNames;
        }

        public string?[] TransformNames { get; }
    }
}
