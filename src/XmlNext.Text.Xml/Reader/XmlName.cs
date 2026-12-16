namespace XmlNext.Text.Xml;

/// <summary>An interned, immutable XML qualified name (UTF-8 bytes plus lazily created strings).</summary>
internal sealed class XmlName
{
    public XmlName(byte[] bytes, int hash)
    {
        Bytes = bytes;
        Hash = hash;
        ColonIndex = Array.IndexOf(bytes, (byte)':');
    }

    public byte[] Bytes { get; }
    public int Hash { get; }

    /// <summary>Set once the bytes have been validated as a qualified element name, so repeated names skip validation.</summary>
    public bool IsValidatedElementName { get; set; }

    /// <summary>Hint: the element name that last followed an element with this name as its next sibling.</summary>
    public XmlName? NextSibling { get; set; }

    /// <summary>Hint: the name of the first child element last seen under an element with this name.</summary>
    public XmlName? FirstChild { get; set; }

    /// <summary>Index of ':' in <see cref="Bytes"/>, or -1 when the name has no prefix.</summary>
    public int ColonIndex { get; }

    public ReadOnlySpan<byte> Span => Bytes;
    public ReadOnlySpan<byte> LocalSpan => ColonIndex < 0 ? Bytes : new ReadOnlySpan<byte>(Bytes, ColonIndex + 1, Bytes.Length - ColonIndex - 1);
    public ReadOnlySpan<byte> PrefixSpan => ColonIndex < 0 ? default : new ReadOnlySpan<byte>(Bytes, 0, ColonIndex);

    // Well-known namespace URIs (xsi, xsd, xml, xmlns) reuse the XmlNamespaces constants: no allocation, and
    // comparisons against the constants succeed on reference equality.
    public string Value => field ??= XmlNamespaces.GetWellKnown(Bytes) ?? Utf8Util.GetString(Bytes);
    public string LocalName => field ??= ColonIndex < 0 ? Value : Utf8Util.GetString(LocalSpan);
    public string Prefix => field ??= ColonIndex < 0 ? string.Empty : Utf8Util.GetString(PrefixSpan);

    public override string ToString() => Value;
}

/// <summary>
/// Append-only table that interns names and namespace URIs read by a <see cref="Utf8XmlReader"/>.
/// Because it is append-only it can be shared safely between copies of a reader.
/// </summary>
internal sealed class XmlNameTable
{
    private XmlName?[] _entries = new XmlName?[64];
    private int[] _next = new int[64];
    private int[] _buckets = new int[64]; // 1-based index into _entries; 0 = empty
    private int _count;
    private ElementFrame?[] _frames = new ElementFrame?[16];

    /// <summary>
    /// Returns the reusable frame for <paramref name="depth"/> (1-based) under <paramref name="parent"/>. Frames are
    /// allocated once per depth level, not once per element.
    /// </summary>
    public ElementFrame GetFrame(ElementFrame? parent, int depth)
    {
        if (depth > _frames.Length)
        {
            Array.Resize(ref _frames, Math.Max(_frames.Length * 2, depth));
        }

        ElementFrame? frame = _frames[depth - 1];
        if (frame is null || !ReferenceEquals(frame.Parent, parent))
        {
            frame = new ElementFrame(parent, depth);
            _frames[depth - 1] = frame;
        }

        return frame;
    }

    /// <summary>Returns the frame last used at <paramref name="depth"/> (1-based), or null.</summary>
    public ElementFrame? PeekFrame(int depth) => depth <= _frames.Length ? _frames[depth - 1] : null;

    public XmlName GetOrAdd(ReadOnlySpan<byte> bytes)
    {
        int hash = ComputeHash(bytes);
        int bucket = hash & (_buckets.Length - 1);
        for (int i = _buckets[bucket]; i != 0; i = _next[i - 1])
        {
            XmlName entry = _entries[i - 1]!;
            if (entry.Hash == hash && bytes.SequenceEqual(entry.Bytes))
            {
                return entry;
            }
        }

        if (_count == _entries.Length)
        {
            Grow();
            bucket = hash & (_buckets.Length - 1);
        }

        var name = new XmlName(bytes.ToArray(), hash);
        _entries[_count] = name;
        _next[_count] = _buckets[bucket];
        _count++;
        _buckets[bucket] = _count;
        return name;
    }

    private void Grow()
    {
        int newSize = _entries.Length * 2;
        Array.Resize(ref _entries, newSize);
        _next = new int[newSize];
        _buckets = new int[newSize];
        for (int i = 0; i < _count; i++)
        {
            int bucket = _entries[i]!.Hash & (newSize - 1);
            _next[i] = _buckets[bucket];
            _buckets[bucket] = i + 1;
        }
    }

    /// <summary>
    /// Keyed hash of every byte (<see cref="XmlHashing"/>): names come from the input, so a hash an attacker can predict
    /// would let a document put thousands of distinct names into one bucket and make reading quadratic.
    /// </summary>
    private static int ComputeHash(ReadOnlySpan<byte> bytes) => XmlHashing.Hash(bytes);

    /// <summary>The slots of the duplicate-attribute check of the start tag being read (see <see cref="XmlHashSlots"/>).</summary>
    internal XmlHashSlots AttributeSlots;

    /// <summary>Where the reader last counted line information (created when first asked for).</summary>
    internal XmlLineCache? LineCache;

    /// <summary>
    /// Characters of namespace declarations copied into extracted elements so far (see <see cref="ChargeInheritedNamespaces"/>).
    /// </summary>
    private long _copiedNamespaceCharacters;

    /// <summary>The copied declarations always allowed, whatever the document size.</summary>
    internal const long InheritedNamespaceAllowance = 64 * 1024 * 1024;

    /// <summary>How many times the document read so far the copied declarations may be.</summary>
    internal const int InheritedNamespaceAmplification = 100;

    /// <summary>
    /// Counts the namespace declarations an extracted element gets from its ancestors (a DOM member, an any element). A
    /// document that declares many or long namespaces and then has many such elements would otherwise make every copy
    /// carry all of them: a small document that needs huge memory. As Expat limits entity amplification, the copies may
    /// not exceed <see cref="InheritedNamespaceAmplification"/> times the document read so far (after an allowance of
    /// <see cref="InheritedNamespaceAllowance"/>).
    /// </summary>
    public void ChargeInheritedNamespaces(System.Collections.Generic.List<KeyValuePairOfStrings> declarations, long documentPosition)
    {
        long cost = 0;
        foreach (KeyValuePairOfStrings declaration in declarations)
        {
            cost += 16 + declaration.Key.Length + declaration.Value.Length;
        }

        _copiedNamespaceCharacters += cost;
        long allowed = documentPosition >= long.MaxValue / InheritedNamespaceAmplification
            ? long.MaxValue
            : Math.Max(InheritedNamespaceAllowance, documentPosition * InheritedNamespaceAmplification);
        if (_copiedNamespaceCharacters > allowed)
        {
            throw new XmlException(
                $"The namespace declarations copied into extracted elements exceed {InheritedNamespaceAmplification} times the size of the document read so far. The document declares too many or too long namespaces for the elements it contains.");
        }
    }
}

internal readonly struct NamespaceDeclaration
{
    public NamespaceDeclaration(XmlName? prefix, XmlName uri)
    {
        Prefix = prefix;
        Uri = uri;
    }

    /// <summary>The declared prefix, or null for the default namespace (<c>xmlns="..."</c>).</summary>
    public XmlName? Prefix { get; }
    public XmlName Uri { get; }
}

/// <summary>
/// An open element on the reader's element stack. There is one frame object per depth level (owned by
/// <see cref="XmlNameTable"/>); it is reused for every element opened at that depth, so reading allocates nothing per
/// element. <see cref="Parent"/> and <see cref="Depth"/> never change; the element data is replaced when a new element
/// starts at this depth.
/// </summary>
/// <remarks>
/// Consequence for reader copies (look-ahead): a copy may read anywhere inside the current element's subtree and be
/// discarded (or restored over the original, as <c>TrySkip</c> does). A copy must not read past the end of an element the
/// original is still inside and then be thrown away, because the copy would overwrite that depth's frame.
/// System.Text.Json's reader has the same rule for its depth stack.
/// </remarks>
internal sealed class ElementFrame
{
    public ElementFrame(ElementFrame? parent, int depth)
    {
        Parent = parent;
        Depth = depth;
        Name = null!;
    }

    /// <summary>True when <c>xml:space="preserve"</c> is in effect for this element (whitespace-only text is reported).</summary>
    public bool PreserveSpace { get; private set; }

    /// <summary>True once a child element has started in the current element (drives name prediction).</summary>
    public bool HasChildElement { get; set; }

    public ElementFrame? Parent { get; }
    public XmlName Name { get; private set; }
    public NamespaceDeclaration[]? Namespaces { get; private set; }

    /// <summary>Loads the data of the element being opened at this depth.</summary>
    public void Set(XmlName name, NamespaceDeclaration[]? namespaces, bool preserveSpace)
    {
        Name = name;
        Namespaces = namespaces;
        PreserveSpace = preserveSpace;
        HasChildElement = false;
        if (namespaces is { Length: >= XmlHashSlots.Threshold })
        {
            _prefixSlots.Reset(namespaces.Length);
            for (int i = 0; i < namespaces.Length; i++)
            {
                _prefixSlots.Insert(XmlHashing.Hash(PrefixBytes(namespaces[i])), i);
            }
        }
        else
        {
            _prefixSlots.Clear();
        }
    }

    /// <summary>Hashed prefixes of <see cref="Namespaces"/> when there are many (else unused).</summary>
    private XmlHashSlots _prefixSlots;

    private static ReadOnlySpan<byte> PrefixBytes(NamespaceDeclaration declaration) =>
        declaration.Prefix is { } prefix ? prefix.Bytes : default;

    /// <summary>
    /// Returns the index in <see cref="Namespaces"/> of the declaration of <paramref name="prefix"/> (empty = the default
    /// namespace) on this element, or -1. Hashed when the element has many declarations, so that resolving the prefixes
    /// of many attributes stays linear.
    /// </summary>
    public int FindDeclaration(ReadOnlySpan<byte> prefix)
    {
        NamespaceDeclaration[]? decls = Namespaces;
        if (decls is null)
        {
            return -1;
        }

        if (_prefixSlots.IsActive)
        {
            for (int slot = _prefixSlots.Start(XmlHashing.Hash(prefix)); ; slot = _prefixSlots.Next(slot))
            {
                int entry = _prefixSlots.EntryAt(slot);
                if (entry < 0)
                {
                    return -1;
                }

                if (prefix.SequenceEqual(PrefixBytes(decls[entry])))
                {
                    return entry;
                }
            }
        }

        for (int i = 0; i < decls.Length; i++)
        {
            if (prefix.SequenceEqual(PrefixBytes(decls[i])))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Number of open elements including this one (the root element has depth 1).</summary>
    public int Depth { get; }

    /// <summary>
    /// Resolves a namespace prefix (empty = default namespace) to a URI.
    /// Returns null when the prefix is not declared. The default namespace resolves to "" when undeclared.
    /// </summary>
    public static string? ResolvePrefix(ElementFrame? frame, ReadOnlySpan<byte> prefix)
    {
        if (prefix.Length == 3 && prefix.SequenceEqual(XmlConstants.XmlBytes))
        {
            return XmlConstants.XmlNamespace;
        }

        if (prefix.Length == 5 && prefix.SequenceEqual(XmlConstants.XmlnsBytes))
        {
            return XmlConstants.XmlnsNamespace;
        }

        for (ElementFrame? f = frame; f is not null; f = f.Parent)
        {
            int i = f.FindDeclaration(prefix);
            if (i >= 0)
            {
                return f.Namespaces![i].Uri.Value;
            }
        }

        return prefix.IsEmpty ? string.Empty : null;
    }

    /// <summary>
    /// Resolves a namespace prefix to the UTF-8 bytes of its URI without allocating. Returns false when the prefix is
    /// not declared; the default namespace resolves to empty when undeclared.
    /// </summary>
    public static bool TryResolvePrefixUtf8(ElementFrame? frame, ReadOnlySpan<byte> prefix, out ReadOnlySpan<byte> uri)
    {
        if (prefix.Length == 3 && prefix.SequenceEqual(XmlConstants.XmlBytes))
        {
            uri = XmlNamespaces.XmlUtf8;
            return true;
        }

        if (prefix.Length == 5 && prefix.SequenceEqual(XmlConstants.XmlnsBytes))
        {
            uri = XmlNamespaces.XmlnsUtf8;
            return true;
        }

        for (ElementFrame? f = frame; f is not null; f = f.Parent)
        {
            int i = f.FindDeclaration(prefix);
            if (i >= 0)
            {
                uri = f.Namespaces![i].Uri.Bytes;
                return true;
            }
        }

        uri = default;
        return prefix.IsEmpty;
    }

    /// <summary>Collects all namespace declarations in scope (innermost wins), used when extracting a sub-tree.</summary>
    public static System.Collections.Generic.List<KeyValuePairOfStrings> GetInScopeNamespaces(ElementFrame? frame)
    {
        var result = new System.Collections.Generic.List<KeyValuePairOfStrings>();
        System.Collections.Generic.HashSet<string>? seenPrefixes = null; // once there are many, so the walk stays linear
        for (ElementFrame? f = frame; f is not null; f = f.Parent)
        {
            if (f.Namespaces is null)
            {
                continue;
            }

            foreach (NamespaceDeclaration d in f.Namespaces)
            {
                string prefix = d.Prefix?.Value ?? string.Empty;
                bool seen = false;
                if (seenPrefixes is not null)
                {
                    seen = !seenPrefixes.Add(prefix);
                }
                else
                {
                    foreach (KeyValuePairOfStrings existing in result)
                    {
                        if (existing.Key == prefix)
                        {
                            seen = true;
                            break;
                        }
                    }
                }

                if (!seen)
                {
                    result.Add(new KeyValuePairOfStrings(prefix, d.Uri.Value));
                    if (seenPrefixes is null && result.Count >= XmlHashSlots.Threshold)
                    {
                        seenPrefixes = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
                        foreach (KeyValuePairOfStrings existing in result)
                        {
                            seenPrefixes.Add(existing.Key);
                        }
                    }
                }
            }
        }

        return result;
    }
}

internal readonly struct KeyValuePairOfStrings
{
    public KeyValuePairOfStrings(string key, string value)
    {
        Key = key;
        Value = value;
    }

    public string Key { get; }
    public string Value { get; }
}

/// <summary>
/// The last line information the reader counted (<c>Utf8XmlReader.GetLineInfo</c>), so the next count continues from
/// there. One per name table, that is per document; <see cref="Key"/> tells which buffer it belongs to.
/// </summary>
internal sealed class XmlLineCache
{
    /// <summary>The document position of the start of the buffer counted (-1: none).</summary>
    public long Key = -1;

    /// <summary>The buffer position counted to.</summary>
    public int Offset;

    /// <summary>Line feeds in the buffer before <see cref="Offset"/>.</summary>
    public int Lines;

    /// <summary>The position of the last of them, or -1.</summary>
    public int LastNewLine = -1;

    /// <summary>Characters (UTF-16 code units) between the start of the line (or the buffer) and <see cref="Offset"/>.</summary>
    public long Chars;

    public static int CountLineFeeds(ReadOnlySpan<byte> data)
    {
#if NET
        return data.Count(XmlConstants.LineFeed);
#else
        int count = 0;
        int index;
        while ((index = data.IndexOf(XmlConstants.LineFeed)) >= 0)
        {
            count++;
            data = data.Slice(index + 1);
        }

        return count;
#endif
    }

    /// <summary>UTF-16 code units of UTF-8 <paramref name="data"/>: one per lead byte, two for a four-byte sequence.</summary>
    public static long CountChars(ReadOnlySpan<byte> data)
    {
        long count = 0;
        foreach (byte b in data)
        {
            if ((b & 0xC0) != 0x80)
            {
                count++;
                if (b >= 0xF0)
                {
                    count++;
                }
            }
        }

        return count;
    }
}
