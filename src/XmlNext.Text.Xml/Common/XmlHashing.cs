using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace XmlNext.Text.Xml;

/// <summary>
/// Keyed hashing of names read from untrusted input: Marvin (the randomized string hash of .NET's own dictionaries) on
/// .NET, SipHash-1-3 with a random key per process on .NET Standard. Hash tables of names stay linear even when the input
/// is built to collide: without the key, collisions cannot be computed in advance.
/// </summary>
internal static class XmlHashing
{
    /// <summary>
    /// The SipHash key, in its own class so that only SipHash creates it: on .NET, Marvin needs no key of ours and
    /// reading does not load the cryptography assembly (startup).
    /// </summary>
    private static class SipKey
    {
        public static readonly ulong K0;
        public static readonly ulong K1;

        static SipKey()
        {
            byte[] key = new byte[16];
            using (var random = RandomNumberGenerator.Create())
            {
                random.GetBytes(key);
            }

            K0 = BinaryPrimitives.ReadUInt64LittleEndian(key);
            K1 = BinaryPrimitives.ReadUInt64LittleEndian(key.AsSpan(8));
        }
    }

    /// <summary>Returns the keyed hash of <paramref name="data"/>.</summary>
    public static int Hash(ReadOnlySpan<byte> data)
    {
#if NET
        int even = data.Length & ~1;
        int hash = string.GetHashCode(MemoryMarshal.Cast<byte, char>(data.Slice(0, even)));
        return even == data.Length ? hash : HashCode.Combine(hash, data[even]);
#else
        return SipHash(data);
#endif
    }

    /// <summary>SipHash-1-3 of <paramref name="data"/> with the process key, folded to 32 bits.</summary>
    internal static int SipHash(ReadOnlySpan<byte> data)
    {
        ulong k0 = SipKey.K0;
        ulong k1 = SipKey.K1;
        ulong v0 = k0 ^ 0x736f6d6570736575UL;
        ulong v1 = k1 ^ 0x646f72616e646f6dUL;
        ulong v2 = k0 ^ 0x6c7967656e657261UL;
        ulong v3 = k1 ^ 0x7465646279746573UL;

        int length = data.Length;
        int blocks = length & ~7;
        for (int i = 0; i < blocks; i += 8)
        {
            ulong m = BinaryPrimitives.ReadUInt64LittleEndian(data.Slice(i));
            v3 ^= m;
            Round(ref v0, ref v1, ref v2, ref v3);
            v0 ^= m;
        }

        ulong last = (ulong)length << 56;
        ReadOnlySpan<byte> tail = data.Slice(blocks);
        for (int i = 0; i < tail.Length; i++)
        {
            last |= (ulong)tail[i] << (8 * i);
        }

        v3 ^= last;
        Round(ref v0, ref v1, ref v2, ref v3);
        v0 ^= last;

        v2 ^= 0xff;
        Round(ref v0, ref v1, ref v2, ref v3);
        Round(ref v0, ref v1, ref v2, ref v3);
        Round(ref v0, ref v1, ref v2, ref v3);

        ulong hash = v0 ^ v1 ^ v2 ^ v3;
        return unchecked((int)hash ^ (int)(hash >> 32));
    }

    private static void Round(ref ulong v0, ref ulong v1, ref ulong v2, ref ulong v3)
    {
        unchecked
        {
            v0 += v1;
            v1 = RotateLeft(v1, 13);
            v1 ^= v0;
            v0 = RotateLeft(v0, 32);
            v2 += v3;
            v3 = RotateLeft(v3, 16);
            v3 ^= v2;
            v0 += v3;
            v3 = RotateLeft(v3, 21);
            v3 ^= v0;
            v2 += v1;
            v1 = RotateLeft(v1, 17);
            v1 ^= v2;
            v2 = RotateLeft(v2, 32);
        }
    }

    private static ulong RotateLeft(ulong value, int offset) => (value << offset) | (value >> (64 - offset));
}

/// <summary>
/// The slots of a small open-addressing hash set whose entries live elsewhere (attributes in a buffer, declarations of an
/// element). Used once a list is long enough that comparing each new entry with every earlier one would be quadratic.
/// The caller probes: <c>for (int slot = Start(hash); EntryAt(slot) is int e and &gt;= 0; slot = Next(slot))</c> and
/// compares the entry itself.
/// </summary>
internal struct XmlHashSlots
{
    /// <summary>Below this many entries, a linear search is faster than hashing.</summary>
    public const int Threshold = 16;

    private int[]? _slots;
    private int _count;

    /// <summary>Gets whether the slots are in use.</summary>
    public readonly bool IsActive => _slots is not null && _count > 0;

    /// <summary>Gets whether one more entry needs <see cref="Reset"/> with a larger capacity first.</summary>
    public readonly bool IsFull => _slots is null || (_count + 1) * 2 > _slots.Length;

    /// <summary>Empties the slots and makes room for at least <paramref name="capacity"/> entries.</summary>
    public void Reset(int capacity)
    {
        int size = 64;
        while (size < capacity * 2 + 2)
        {
            size *= 2;
        }

        if (_slots is null || _slots.Length < size)
        {
            _slots = new int[size];
        }
        else if (_count > 0)
        {
            Array.Clear(_slots, 0, _slots.Length);
        }

        _count = 0;
    }

    /// <summary>Forgets the entries without freeing the storage.</summary>
    public void Clear()
    {
        if (_count > 0)
        {
            Array.Clear(_slots!, 0, _slots!.Length);
            _count = 0;
        }
    }

    /// <summary>Gets the first slot to look at for <paramref name="hash"/>.</summary>
    public readonly int Start(int hash) => hash & (_slots!.Length - 1);

    /// <summary>Gets the entry in <paramref name="slot"/>, or -1 when the slot is empty (the probe ends there).</summary>
    public readonly int EntryAt(int slot) => _slots![slot] - 1;

    /// <summary>Gets the slot after <paramref name="slot"/>.</summary>
    public readonly int Next(int slot) => (slot + 1) & (_slots!.Length - 1);

    /// <summary>Adds <paramref name="entry"/> (not already present; call <see cref="IsFull"/> first).</summary>
    public void Insert(int hash, int entry)
    {
        int[] slots = _slots!;
        int mask = slots.Length - 1;
        int slot = hash & mask;
        while (slots[slot] != 0)
        {
            slot = (slot + 1) & mask;
        }

        slots[slot] = entry + 1;
        _count++;
    }
}
