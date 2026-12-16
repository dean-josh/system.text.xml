using System.Diagnostics;

namespace XmlNext.Text.Xml;

/// <summary>
/// Provides a high-performance API for forward-only, read-only access to UTF-8 encoded XML text.
/// Counterpart of <c>System.Text.Json.Utf8JsonReader</c>.
/// </summary>
/// <remarks>
/// <para>
/// The reader processes the text sequentially with no caching. Element start tags are reported as
/// <see cref="XmlTokenType.StartElement"/> followed by one <see cref="XmlTokenType.Attribute"/> token per attribute.
/// Self-closing elements (<c>&lt;a/&gt;</c>) are reported as a StartElement followed by an EndElement
/// (check <see cref="IsEmptyElement"/> to tell them apart).
/// </para>
/// <para>
/// To read incomplete data, pass <c>isFinalBlock: false</c>. When <see cref="Read"/> returns false the caller must
/// create a new reader over the unprocessed bytes (starting at <see cref="BytesConsumed"/>) using <see cref="CurrentState"/>.
/// A single token (e.g. a whole start tag, text run or comment) must fit in the buffer.
/// </para>
/// <para>
/// Input held in segments (a <see cref="System.Buffers.ReadOnlySequence{T}"/>, such as a
/// <see cref="System.IO.Pipelines.PipeReader"/> buffer) is read in place; tokens that cross a segment boundary are
/// joined into a small buffer, so <see cref="ValueSpan"/> is always contiguous.
/// </para>
/// <para>
/// The element stack reuses one frame per depth level, so reading allocates nothing per element. As with
/// <c>Utf8JsonReader</c>, a copy of the reader can be advanced for look-ahead inside the current element's subtree and then
/// discarded; a discarded copy must not read past the end of an element the original is still inside.
/// </para>
/// </remarks>
[DebuggerDisplay("{DebuggerDisplay,nq}")]
[System.Runtime.CompilerServices.SkipLocalsInit] // the start-tag scratch buffer is always written before it is read
public ref partial struct Utf8XmlReader
{
    private ReadOnlySpan<byte> _buffer;
    private bool _isFinalBlock; // of _buffer; also set while a complete element is read in place (TryEnterCompleteElement)
    private readonly XmlReaderOptions _options;
    private readonly bool _resumedInStartTag; // created from a state inside a start tag: its attributes were checked by another reader
    private readonly XmlNameTable _names;
    private long _documentBase;          // bytes of the document read by earlier readers (CurrentState) before this one
    private long _lineBase;              // line information of _buffer[0] (changes when a sequence reader moves on)
    private long _bytePositionBase;
    private long _charPositionBase;      // character (UTF-16) position in its line of _buffer[0]
    private long _bufferStart;           // sequence input: the offset in the sequence of _buffer[0] (kept inside complete-element scopes, which clear _cursor)

    private int _consumed;
    private ReaderFlags _flags;
    private ElementFrame? _frame;        // innermost open element

    // Current token
    private XmlTokenType _tokenType;
    private int _tokenStart;
    private ElementFrame? _tokenFrame;   // element the current token belongs to (Start/End: the element itself)
    private int _nameStart;              // buffer-relative (Attribute / PI tokens only)
    private int _nameLength;
    private int _valueStart;
    private int _valueLength;
    private bool _valueIsEscaped;
    private bool _isEmptyElement;
    private int _currentDepth;
    private int _attributeScanStart;     // position just after the element name of the current start tag
    private bool _inRun; // inside TryEnterCompleteRun: the end of the run is not the end of the data
    private bool _runHitEnd; // inside a run: a read ran out of data (see TryEnterOptimisticRun)
    private XmlElementFrontier? _frontier; // streaming deserialization: incomplete elements of this buffer (see TryEnterCompleteElement)
    private XmlSequenceCursor? _cursor;  // ReadOnlySequence input: where _buffer is in the sequence (null for span input)

    /// <summary>The reference resolver of the deserialization call in progress (<see cref="XmlSerializerOptions.ReferenceHandler"/>), or null.</summary>
    internal Serialization.XmlReferenceResolver? ReferenceResolver { readonly get; set; }

    /// <summary>Constructs a new reader over a complete UTF-8 encoded XML document.</summary>
    public Utf8XmlReader(ReadOnlySpan<byte> xmlData, XmlReaderOptions options = default)
        : this(xmlData, isFinalBlock: true, new XmlReaderState(options))
    {
    }

    /// <summary>Constructs a new reader over (possibly partial) UTF-8 XML data, continuing from <paramref name="state"/>.</summary>
    public Utf8XmlReader(ReadOnlySpan<byte> xmlData, bool isFinalBlock, XmlReaderState state)
    {
        _buffer = xmlData;
        _isFinalBlock = isFinalBlock;
        _options = state._options;
        _names = state._names ?? new XmlNameTable();
        _frame = state._frame;
        _flags = state._flags;
        _lineBase = state._lineNumber;
        _bytePositionBase = state._bytePositionInLine;
        _charPositionBase = state._charPositionInLine;
        _documentBase = state._bytesBefore;
        _resumedInStartTag = (state._flags & ReaderFlags.InStartTag) != 0;

        _consumed = 0;
        _tokenType = XmlTokenType.None;
        _tokenStart = 0;
        _tokenFrame = null;
        _nameStart = 0;
        _nameLength = 0;
        _valueStart = 0;
        _valueLength = 0;
        _valueIsEscaped = false;
        _isEmptyElement = false;
        _currentDepth = _frame?.Depth ?? 0;
        _attributeScanStart = 0;

        if ((_flags & (ReaderFlags.BomChecked | ReaderFlags.ContentStarted)) == 0 && (xmlData.Length >= 4 || isFinalBlock))
        {
            if (xmlData.Length >= 3 && xmlData.Slice(0, 3).SequenceEqual(XmlConstants.Utf8Bom))
            {
                _consumed = 3;
                _charPositionBase = -1; // the byte order mark is not a character an editor shows (its 3 bytes count 1)
            }
            else if (XmlEncoding.LooksLikeWideEncoding(xmlData))
            {
                throw new XmlException("The input appears to be UTF-16 or UTF-32 encoded. Utf8XmlReader reads UTF-8 only; convert it with XmlEncoding.ToUtf8, or use the Stream/byte/TextReader overloads of XmlSerializer, XmlDocument and XmlNode, which detect the encoding.");
            }

            _flags |= ReaderFlags.BomChecked;
        }
    }

    // ------------------------------------------------------------------ public surface

    /// <summary>Gets the type of the last processed XML token.</summary>
    public readonly XmlTokenType TokenType => _tokenType;

    /// <summary>Gets the total number of bytes consumed so far by this instance.</summary>
    public readonly long BytesConsumed => _cursor is null ? _consumed : _cursor.AbsoluteStart + _consumed;

    /// <summary>Gets the index (from the start of the input) at which the last processed token starts.</summary>
    public readonly long TokenStartIndex => _cursor is null ? _tokenStart : _cursor.AbsoluteStart + _tokenStart;

    /// <summary>
    /// Gets the depth of the current token. The root element's StartElement/EndElement are at depth 0,
    /// its attributes and content at depth 1, and so on.
    /// </summary>
    public readonly int CurrentDepth => _currentDepth;

    /// <summary>Gets the mode of this instance (true when the input contains the complete document).</summary>
    public readonly bool IsFinalBlock => _cursor is null ? _isFinalBlock : _cursor.SequenceIsFinal;

    /// <summary>True when the current <see cref="XmlTokenType.StartElement"/> is self-closing (<c>&lt;a/&gt;</c>).</summary>
    public readonly bool IsEmptyElement => _tokenType == XmlTokenType.StartElement && _isEmptyElement;

    /// <summary>
    /// Gets the raw value of the last processed token (attribute value, text, CDATA content, comment text,
    /// processing-instruction data). Entity references are NOT expanded; see <see cref="ValueIsEscaped"/>.
    /// Empty for StartElement/EndElement tokens.
    /// </summary>
    public readonly ReadOnlySpan<byte> ValueSpan => _buffer.Slice(_valueStart, _valueLength);

    /// <summary>
    /// True when <see cref="ValueSpan"/> contains entity references or characters that are normalized when the value
    /// is materialized (line endings, attribute whitespace). Use <see cref="GetString"/> or <see cref="CopyString(Span{byte})"/>
    /// to get the unescaped value.
    /// </summary>
    public readonly bool ValueIsEscaped => _valueIsEscaped;

    /// <summary>
    /// Gets the qualified name (<c>prefix:local</c>) of the current StartElement, EndElement or Attribute token,
    /// or the target of a processing instruction. Empty for other tokens.
    /// </summary>
    public readonly ReadOnlySpan<byte> Name
    {
        get
        {
            switch (_tokenType)
            {
                case XmlTokenType.StartElement:
                case XmlTokenType.EndElement:
                    return _tokenFrame!.Name.Span;
                case XmlTokenType.Attribute:
                case XmlTokenType.ProcessingInstruction:
                case XmlTokenType.XmlDeclaration:
                    return _buffer.Slice(_nameStart, _nameLength);
                default:
                    return default;
            }
        }
    }

    /// <summary>Gets the local part (after the colon) of <see cref="Name"/>.</summary>
    public readonly ReadOnlySpan<byte> LocalName
    {
        get
        {
            ReadOnlySpan<byte> name = Name;
            int colon = name.IndexOf((byte)':');
            return colon < 0 ? name : name.Slice(colon + 1);
        }
    }

    /// <summary>Gets the prefix part (before the colon) of <see cref="Name"/>, or empty.</summary>
    public readonly ReadOnlySpan<byte> Prefix
    {
        get
        {
            ReadOnlySpan<byte> name = Name;
            int colon = name.IndexOf((byte)':');
            return colon < 0 ? default : name.Slice(0, colon);
        }
    }

    /// <summary>Gets the current reader state to pass to a new reader when continuing with more data.</summary>
    public readonly XmlReaderState CurrentState
    {
        get
        {
            GetLineInfo(_consumed, out long line, out long position, out long chars);
            return new XmlReaderState(_options, _frame, _names, _flags, line, position, chars, _documentBase + BytesConsumed);
        }
    }

    private readonly string DebuggerDisplay => _tokenType switch
    {
        XmlTokenType.StartElement => $"StartElement <{Utf8Util.GetString(Name)}>",
        XmlTokenType.EndElement => $"EndElement </{Utf8Util.GetString(Name)}>",
        XmlTokenType.Attribute => $"Attribute {Utf8Util.GetString(Name)}=\"{Utf8Util.GetString(ValueSpan)}\"",
        _ => $"{_tokenType} \"{Utf8Util.GetString(ValueSpan)}\"",
    };

    // ------------------------------------------------------------------ Read

    /// <summary>
    /// Reads the next XML token from the input source.
    /// </summary>
    /// <returns>True if the token was read successfully; false when the input is exhausted (or, for a non-final block, incomplete).</returns>
    /// <exception cref="XmlException">The XML is not well-formed or exceeds the maximum depth.</exception>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public bool Read() => ReadCore() || (_cursor is not null && ReadNextBuffers()); // per token, a sequence costs nothing extra

    /// <summary>Reads the next token from <see cref="_buffer"/>.</summary>
    private bool ReadCore()
    {
        try
        {
            if ((_flags & ReaderFlags.InStartTag) != 0)
            {
                ConsumeResult r = ReadAttributeOrTagEnd();
                if (r == ConsumeResult.Success)
                {
                    return true;
                }

                if (r == ConsumeResult.NeedMoreData)
                {
                    return false;
                }
            }

            return ReadContent();
        }
        catch (XmlException ex) when (ex.LineNumber is null)
        {
            GetLineInfo(_consumed, out long line, out long position, out long chars);
            ex.LineNumber = line;
            ex.BytePositionInLine = position;
            ex.CharPositionInLine = chars;
            ex.DocumentOffset = _documentBase + _bufferStart + _consumed;
            throw;
        }
    }

    private enum ConsumeResult : byte
    {
        Success,
        Skipped,
        NeedMoreData,
    }

    private ConsumeResult NeedMoreData()
    {
        if (_isFinalBlock && !_inRun)
        {
            throw new XmlException("Unexpected end of data while reading XML.");
        }

        _runHitEnd = _inRun; // a partial token at the end of an optimistic run: the caller rolls back
        return ConsumeResult.NeedMoreData;
    }

    private bool ReadContent()
    {
        while (true)
        {
            if (_consumed >= _buffer.Length)
            {
                return HandleEndOfData();
            }

            byte b = _buffer[_consumed];
            ConsumeResult r;
            if (b != XmlConstants.LessThan)
            {
                r = ReadText();
            }
            else
            {
                if (_consumed + 1 >= _buffer.Length)
                {
                    r = NeedMoreData();
                }
                else
                {
                    byte next = _buffer[_consumed + 1];
                    if (next == XmlConstants.Slash)
                    {
                        r = ReadEndTag();
                    }
                    else if (next == XmlConstants.Question)
                    {
                        r = ReadProcessingInstruction();
                    }
                    else if (next == XmlConstants.Exclamation)
                    {
                        r = ReadMarkupDeclaration();
                    }
                    else
                    {
                        r = ReadStartTag();
                    }
                }
            }

            if (r == ConsumeResult.NeedMoreData)
            {
                return false;
            }

            _flags |= ReaderFlags.ContentStarted;
            if (r == ConsumeResult.Success)
            {
                return true;
            }
        }
    }

    private bool HandleEndOfData()
    {
        if (!_isFinalBlock || _inRun)
        {
            _runHitEnd = _inRun;
            return false; // more data may follow (after a run: the rest of the buffer)
        }

        if (_frame is not null)
        {
            throw new XmlException($"Unexpected end of data. The element '{_frame.Name.Value}' is not closed.");
        }

        if ((_flags & ReaderFlags.RootSeen) == 0 && !_options.AllowMultipleValues)
        {
            throw new XmlException("The XML document has no root element.");
        }

        return false;
    }

    // ------------------------------------------------------------------ text

#if NET
    // Bytes that need per-byte handling in text: controls/whitespace (0x00-0x20), '&' (references) and ']' (for "]]>").
    private static readonly System.Buffers.SearchValues<byte> s_textSpecialBytes = System.Buffers.SearchValues.Create(
        [0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0A, 0x0B, 0x0C, 0x0D, 0x0E, 0x0F,
         0x10, 0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x17, 0x18, 0x19, 0x1A, 0x1B, 0x1C, 0x1D, 0x1E, 0x1F, 0x20,
         (byte)'&', (byte)']']);
#endif

    private ConsumeResult ReadText()
    {
        int start = _consumed;
        int lt = _buffer.Slice(start).IndexOf(XmlConstants.LessThan);
        int end;
        if (lt < 0)
        {
            if (!_isFinalBlock)
            {
                return ConsumeResult.NeedMoreData;
            }

            end = _buffer.Length;
        }
        else
        {
            end = start + lt;
        }

        ReadOnlySpan<byte> text = _buffer.Slice(start, end - start);
        bool escaped = false;
        bool allWhitespace = true;
        int first = 0;
#if NET
        // Vectorized fast path: most text runs contain no control characters, whitespace, '&' or ']'.
        first = text.IndexOfAny(s_textSpecialBytes);
        if (first < 0)
        {
            first = text.Length;
        }

        if (first > 0)
        {
            allWhitespace = false;
        }
#endif
        for (int i = first; i < text.Length; i++)
        {
            byte c = text[i];
            if (c == XmlConstants.Ampersand)
            {
                int len = XmlEscaping.ValidateReference(text.Slice(i), out _);
                if (len < 0)
                {
                    throw new XmlException("An entity reference is not terminated by ';'.");
                }

                escaped = true;
                allWhitespace = false;
                i += len - 1;
                continue;
            }

            if (c <= 0x20)
            {
                if (c == XmlConstants.CarriageReturn)
                {
                    escaped = true;
                }
                else if (XmlCharacters.IsInvalidControl(c))
                {
                    throw new XmlException($"The character 0x{c:X2} is not allowed in XML content.");
                }

                if (!XmlCharacters.IsWhitespace(c))
                {
                    allWhitespace = false;
                }

                continue;
            }

            allWhitespace = false;
            if (c == XmlConstants.CloseBracket && i + 2 < text.Length && text[i + 1] == XmlConstants.CloseBracket && text[i + 2] == XmlConstants.GreaterThan)
            {
                throw new XmlException("The sequence ']]>' is not allowed in text content.");
            }
        }

        if (_frame is null)
        {
            if (!allWhitespace && !_options.AllowMultipleValues)
            {
                throw new XmlException("Data at the root level is invalid; text must be inside the root element.");
            }

            // A fragment's text between top-level elements is reported (its whitespace with PreserveWhitespace only).
            if (allWhitespace && !(_options.AllowMultipleValues && _options.PreserveWhitespace))
            {
                _consumed = end;
                return ConsumeResult.Skipped;
            }
        }
        else if (allWhitespace && !_options.PreserveWhitespace && !_frame.PreserveSpace)
        {
            _consumed = end;
            return ConsumeResult.Skipped;
        }

        SetValueToken(allWhitespace ? XmlTokenType.Whitespace : XmlTokenType.Text, start, start, end - start, escaped);
        _consumed = end;
        return ConsumeResult.Success;
    }

    private void SetValueToken(XmlTokenType type, int tokenStart, int valueStart, int valueLength, bool escaped)
    {
        _tokenType = type;
        _tokenStart = tokenStart;
        _tokenFrame = _frame;
        _valueStart = valueStart;
        _valueLength = valueLength;
        _valueIsEscaped = escaped;
        _nameStart = 0;
        _nameLength = 0;
        _isEmptyElement = false;
        _currentDepth = _frame?.Depth ?? 0;
    }

    // ------------------------------------------------------------------ start tags & attributes

    private ConsumeResult ReadStartTag()
    {
        if ((_flags & ReaderFlags.RootClosed) != 0 && !_options.AllowMultipleValues)
        {
            throw new XmlException("There are multiple root elements.");
        }

        ReadOnlySpan<byte> buffer = _buffer;
        int tagStart = _consumed;
        int pos = tagStart + 1;

        // Element name
        int nameStart = pos;
        if (!XmlCharacters.IsNameStartByte(buffer[pos]))
        {
            throw new XmlException($"'{(char)buffer[pos]}' is not a valid start character for an element name.");
        }

        // Name prediction: documents repeat the same element sequences, so each name remembers the name of the element
        // that followed it as a sibling, and each parent the name of its first child. A predicted name is confirmed byte
        // for byte (plus a non-name byte after it), which replaces both the name scan and the name-table lookup.
        ElementFrame? parent = _frame;
        XmlName? previousSibling = null;
        XmlName? predicted = null;
        if (parent is not null)
        {
            if (parent.HasChildElement)
            {
                ElementFrame? previous = _names.PeekFrame(parent.Depth + 1);
                if (previous is not null && ReferenceEquals(previous.Parent, parent))
                {
                    previousSibling = previous.Name;
                    predicted = previousSibling?.NextSibling;
                }
            }
            else
            {
                predicted = parent.Name.FirstChild;
            }
        }

        XmlName elementXmlName;
        if (predicted is not null && NameMatchesAt(buffer, pos, predicted.Bytes))
        {
            elementXmlName = predicted;
            pos += predicted.Bytes.Length;
        }
        else
        {
            pos = XmlCharacters.SkipNameBytes(buffer, pos);
            if (pos >= buffer.Length)
            {
                return NeedMoreData();
            }

            // Names are interned; a name is validated the first time it is seen only.
            ReadOnlySpan<byte> scannedName = buffer.Slice(nameStart, pos - nameStart);
            elementXmlName = _names.GetOrAdd(scannedName);
            if (!elementXmlName.IsValidatedElementName)
            {
                if (!XmlCharacters.IsValidQualifiedName(scannedName))
                {
                    throw new XmlException($"'{Utf8Util.GetString(scannedName)}' is not a valid element name.");
                }

                elementXmlName.IsValidatedElementName = true;
            }

            // Learn the sequence for next time (hints only: a wrong hint just falls back to this path).
            if (previousSibling is not null)
            {
                previousSibling.NextSibling = elementXmlName;
            }
            else if (parent is not null && !parent.HasChildElement)
            {
                parent.Name.FirstChild = elementXmlName;
            }
        }

        int nameLength = pos - nameStart;
        ReadOnlySpan<byte> elementName = buffer.Slice(nameStart, nameLength);

        // Pre-scan attributes so the whole start tag is validated (and namespace declarations known) up front.
        Span<int> attributes = stackalloc int[32]; // (nameStart, nameLength, valueStart, valueLength) tuples
        int attributeCount = 0;
        int namespaceDeclarationCount = 0;
        bool prefixedAttributes = false; // an attribute other than a namespace declaration has a prefix
        bool maybeXmlSpace = false;      // one of them has a three-letter prefix (xml:space)
        bool selfClosing;
        while (true)
        {
            if (pos >= buffer.Length)
            {
                return NeedMoreData();
            }

            byte b = buffer[pos];
            if (b == XmlConstants.GreaterThan)
            {
                selfClosing = false;
                break;
            }

            if (b == XmlConstants.Slash)
            {
                if (pos + 1 >= buffer.Length)
                {
                    return NeedMoreData();
                }

                if (buffer[pos + 1] != XmlConstants.GreaterThan)
                {
                    throw new XmlException("Expected '>' after '/' in a start tag.");
                }

                selfClosing = true;
                break;
            }

            if (!XmlCharacters.IsWhitespace(b))
            {
                throw new XmlException($"Unexpected character '{(char)b}' in the start tag of element '{Utf8Util.GetString(elementName)}'.");
            }

            while (pos < buffer.Length && XmlCharacters.IsWhitespace(buffer[pos]))
            {
                pos++;
            }

            if (pos >= buffer.Length)
            {
                return NeedMoreData();
            }

            b = buffer[pos];
            if (b == XmlConstants.GreaterThan || b == XmlConstants.Slash)
            {
                continue;
            }

            ConsumeResult attr = ScanAttribute(buffer, ref pos, out int aNameStart, out int aNameLength, out int aColon, out int aValueStart, out int aValueLength, validate: true);
            if (attr != ConsumeResult.Success)
            {
                return attr;
            }

            ReadOnlySpan<byte> aName = buffer.Slice(aNameStart, aNameLength);
            if (attributeCount < XmlHashSlots.Threshold)
            {
                for (int i = 0; i < attributeCount; i++)
                {
                    if (attributes[i * 4 + 1] == aNameLength && aName.SequenceEqual(buffer.Slice(attributes[i * 4], aNameLength)))
                    {
                        throw new XmlException($"The attribute '{Utf8Util.GetString(aName)}' is specified more than once.");
                    }
                }
            }
            else
            {
                // Many attributes: hashed, so that a start tag with thousands of them is not checked in quadratic time.
                ref XmlHashSlots slots = ref _names.AttributeSlots;
                if (attributeCount == XmlHashSlots.Threshold || slots.IsFull)
                {
                    IndexAttributes(ref slots, buffer, attributes, attributeCount);
                }

                int hash = XmlHashing.Hash(aName);
                for (int slot = slots.Start(hash); ; slot = slots.Next(slot))
                {
                    int entry = slots.EntryAt(slot);
                    if (entry < 0)
                    {
                        break;
                    }

                    if (aName.SequenceEqual(buffer.Slice(attributes[entry * 4], attributes[entry * 4 + 1])))
                    {
                        throw new XmlException($"The attribute '{Utf8Util.GetString(aName)}' is specified more than once.");
                    }
                }

                slots.Insert(hash, attributeCount);
            }

            if ((attributeCount + 1) * 4 > attributes.Length)
            {
                int[] larger = new int[attributes.Length * 2];
                attributes.CopyTo(larger);
                attributes = larger;
            }

            attributes[attributeCount * 4] = aNameStart;
            attributes[attributeCount * 4 + 1] = aNameLength;
            attributes[attributeCount * 4 + 2] = aValueStart;
            attributes[attributeCount * 4 + 3] = aValueLength;
            attributeCount++;

            // Classified once here, so the passes below only run when there is something for them.
            if (aColon < 0)
            {
                if (aNameLength == 5 && IsNamespaceDeclaration(aName))
                {
                    namespaceDeclarationCount++;
                }
            }
            else if (aColon == 5 && IsNamespaceDeclaration(aName))
            {
                namespaceDeclarationCount++;
            }
            else
            {
                prefixedAttributes = true;
                if (aColon == 3)
                {
                    maybeXmlSpace = true;
                }
            }
        }

        // Depth check
        int newDepth = (_frame?.Depth ?? 0) + 1;
        if (newDepth > _options.EffectiveMaxDepth)
        {
            throw new XmlException($"The maximum configured depth of {_options.EffectiveMaxDepth} has been exceeded.");
        }

        // Namespace declarations
        NamespaceDeclaration[]? declarations = null;
        if (namespaceDeclarationCount > 0)
        {
            declarations = new NamespaceDeclaration[namespaceDeclarationCount];
            int d = 0;
            for (int i = 0; i < attributeCount; i++)
            {
                ReadOnlySpan<byte> aName = buffer.Slice(attributes[i * 4], attributes[i * 4 + 1]);
                if (!IsNamespaceDeclaration(aName))
                {
                    continue;
                }

                ReadOnlySpan<byte> rawUri = buffer.Slice(attributes[i * 4 + 2], attributes[i * 4 + 3]);
                XmlName uri = rawUri.IndexOf(XmlConstants.Ampersand) >= 0 || rawUri.IndexOfAny((byte)'\r', (byte)'\n', (byte)'\t') >= 0
                    ? _names.GetOrAdd(XmlEscaping.UnescapeToArray(rawUri, isAttribute: true))
                    : _names.GetOrAdd(rawUri);

                XmlName? prefix = null;
                if (aName.Length > 5)
                {
                    prefix = _names.GetOrAdd(aName.Slice(6));
                    if (uri.Bytes.Length == 0)
                    {
                        throw new XmlException($"The namespace prefix '{prefix.Value}' cannot be bound to an empty namespace name.");
                    }
                }

                declarations[d++] = new NamespaceDeclaration(prefix, uri);
            }
        }

        bool preserveSpace = _frame?.PreserveSpace ?? false;
        for (int i = 0; maybeXmlSpace && i < attributeCount; i++)
        {
            ReadOnlySpan<byte> aName = buffer.Slice(attributes[i * 4], attributes[i * 4 + 1]);
            if (aName.SequenceEqual(XmlSpaceName))
            {
                ReadOnlySpan<byte> value = buffer.Slice(attributes[i * 4 + 2], attributes[i * 4 + 3]);
                if (value.SequenceEqual(PreserveValue))
                {
                    preserveSpace = true;
                }
                else if (value.SequenceEqual(DefaultValue))
                {
                    preserveSpace = false;
                }
                else
                {
                    throw new XmlException("The value of xml:space must be 'preserve' or 'default'.");
                }
            }
        }

        ElementFrame frame = _names.GetFrame(_frame, newDepth);
        frame.Set(elementXmlName, declarations, preserveSpace);

        // Validate that all prefixes used by the element and its attributes are declared.
        int colon = elementXmlName.ColonIndex;
        if (colon > 0 && ElementFrame.ResolvePrefix(frame, elementName.Slice(0, colon)) is null)
        {
            throw new XmlException($"The namespace prefix '{Utf8Util.GetString(elementName.Slice(0, colon))}' is not defined.");
        }

        for (int i = 0; prefixedAttributes && i < attributeCount; i++)
        {
            ReadOnlySpan<byte> aName = buffer.Slice(attributes[i * 4], attributes[i * 4 + 1]);
            int aColon = aName.IndexOf(XmlConstants.Colon);
            if (aColon > 0 && !IsNamespaceDeclaration(aName) && ElementFrame.ResolvePrefix(frame, aName.Slice(0, aColon)) is null)
            {
                throw new XmlException($"The namespace prefix '{Utf8Util.GetString(aName.Slice(0, aColon))}' is not defined.");
            }
        }

        // Commit
        if (parent is not null)
        {
            parent.HasChildElement = true;
        }

        _frame = frame;
        _flags |= ReaderFlags.RootSeen | ReaderFlags.InStartTag;
        _consumed = nameStart + nameLength;
        _attributeScanStart = _consumed;

        _tokenType = XmlTokenType.StartElement;
        _tokenStart = tagStart;
        _tokenFrame = frame;
        _nameStart = nameStart;
        _nameLength = nameLength;
        _valueStart = 0;
        _valueLength = 0;
        _valueIsEscaped = false;
        _isEmptyElement = selfClosing;
        _currentDepth = newDepth - 1;
        return ConsumeResult.Success;
    }

    /// <summary>Hashes the names of the first <paramref name="count"/> attributes of the start tag into <paramref name="slots"/>.</summary>
    private static void IndexAttributes(ref XmlHashSlots slots, ReadOnlySpan<byte> buffer, ReadOnlySpan<int> attributes, int count)
    {
        slots.Reset(count * 2);
        for (int i = 0; i < count; i++)
        {
            slots.Insert(XmlHashing.Hash(buffer.Slice(attributes[i * 4], attributes[i * 4 + 1])), i);
        }
    }

    private static ReadOnlySpan<byte> AttributeValueSpecialBytes => "&\r\n\t"u8;

#if NET
    // The bytes the start-tag scan stops at in a value: the quote that ends it, '<', '&' and the control characters.
    private static readonly System.Buffers.SearchValues<byte> s_doubleQuotedValueStops = System.Buffers.SearchValues.Create(
        [0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0A, 0x0B, 0x0C, 0x0D, 0x0E, 0x0F,
         0x10, 0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x17, 0x18, 0x19, 0x1A, 0x1B, 0x1C, 0x1D, 0x1E, 0x1F,
         (byte)'<', (byte)'&', (byte)'"']);

    private static readonly System.Buffers.SearchValues<byte> s_singleQuotedValueStops = System.Buffers.SearchValues.Create(
        [0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0A, 0x0B, 0x0C, 0x0D, 0x0E, 0x0F,
         0x10, 0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x17, 0x18, 0x19, 0x1A, 0x1B, 0x1C, 0x1D, 0x1E, 0x1F,
         (byte)'<', (byte)'&', (byte)'\'']);
#endif

    private static ReadOnlySpan<byte> XmlSpaceName => "xml:space"u8;
    private static ReadOnlySpan<byte> PreserveValue => "preserve"u8;
    private static ReadOnlySpan<byte> DefaultValue => "default"u8;

    /// <summary>True when <paramref name="name"/> appears at <paramref name="pos"/> followed by a byte that cannot continue a name.</summary>
    private static bool NameMatchesAt(ReadOnlySpan<byte> buffer, int pos, byte[] name)
    {
        int end = pos + name.Length;
        return end < buffer.Length && !XmlCharacters.IsNameByte(buffer[end]) && buffer.Slice(pos, name.Length).SequenceEqual(name);
    }

    private static bool IsNamespaceDeclaration(ReadOnlySpan<byte> attributeName) =>
        attributeName.Length >= 5 &&
        attributeName.Slice(0, 5).SequenceEqual(XmlConstants.XmlnsBytes) &&
        (attributeName.Length == 5 || attributeName[5] == XmlConstants.Colon);

    /// <summary>
    /// Scans <c>name = "value"</c> starting at <paramref name="pos"/> (which points at the name). With
    /// <paramref name="validate"/> false the name and value are not checked: the attribute tokens after a start tag are
    /// scanned again, and the start tag scan checked them already.
    /// </summary>
    private ConsumeResult ScanAttribute(ReadOnlySpan<byte> buffer, ref int pos, out int nameStart, out int nameLength, out int colon, out int valueStart, out int valueLength, bool validate)
    {
        nameStart = pos;
        nameLength = valueStart = valueLength = 0;
        colon = -1;

        if (!XmlCharacters.IsNameStartByte(buffer[pos]))
        {
            throw new XmlException($"'{(char)buffer[pos]}' is not a valid start character for an attribute name.");
        }

        pos = XmlCharacters.SkipNameBytes(buffer, pos);

        if (pos >= buffer.Length)
        {
            return NeedMoreData();
        }

        nameLength = pos - nameStart;
        colon = buffer.Slice(nameStart, nameLength).IndexOf(XmlConstants.Colon);

        // SkipNameBytes accepted only name bytes and the first is a name start: only the colon rules are left.
        if (validate && !XmlCharacters.HasValidColons(buffer.Slice(nameStart, nameLength), colon))
        {
            throw new XmlException($"'{Utf8Util.GetString(buffer.Slice(nameStart, nameLength))}' is not a valid attribute name.");
        }

        while (pos < buffer.Length && XmlCharacters.IsWhitespace(buffer[pos]))
        {
            pos++;
        }

        if (pos >= buffer.Length)
        {
            return NeedMoreData();
        }

        if (buffer[pos] != XmlConstants.Equal)
        {
            throw new XmlException($"Expected '=' after the attribute name '{Utf8Util.GetString(buffer.Slice(nameStart, nameLength))}'.");
        }

        pos++;
        while (pos < buffer.Length && XmlCharacters.IsWhitespace(buffer[pos]))
        {
            pos++;
        }

        if (pos >= buffer.Length)
        {
            return NeedMoreData();
        }

        byte quote = buffer[pos];
        if (quote != XmlConstants.Quote && quote != XmlConstants.Apostrophe)
        {
            throw new XmlException("Attribute values must be enclosed in quotes.");
        }

        valueStart = pos + 1;
#if NET
        if (validate)
        {
            // One vectorized pass finds the closing quote and checks the value: it jumps from one byte that needs a look
            // ('<', '&', a control character or the quote) to the next.
            ReadOnlySpan<byte> rest = buffer.Slice(valueStart);
            System.Buffers.SearchValues<byte> stops = quote == XmlConstants.Quote ? s_doubleQuotedValueStops : s_singleQuotedValueStops;
            int close = -1; // the closing quote, once a reference needed it
            int i = rest.IndexOfAny(stops);
            while (true)
            {
                if (i < 0)
                {
                    return NeedMoreData();
                }

                byte c = rest[i];
                if (c == quote)
                {
                    close = i;
                    break;
                }

                if (c == XmlConstants.LessThan)
                {
                    throw new XmlException("The '<' character cannot be used in an attribute value.");
                }

                if (c == XmlConstants.Ampersand)
                {
                    // A reference is checked within the value, which needs its end (else the buffer may end inside it).
                    if (close < 0)
                    {
                        int q = rest.Slice(i).IndexOf(quote);
                        if (q < 0)
                        {
                            return NeedMoreData();
                        }

                        close = i + q;
                    }

                    int len = XmlEscaping.ValidateReference(rest.Slice(i, close - i), out _);
                    if (len < 0)
                    {
                        throw new XmlException("An entity reference is not terminated by ';'.");
                    }

                    i += len;
                }
                else if (XmlCharacters.IsInvalidControl(c))
                {
                    throw new XmlException($"The character 0x{c:X2} is not allowed in XML content.");
                }
                else
                {
                    i++;
                }

                int next = rest.Slice(i).IndexOfAny(stops);
                i = next < 0 ? -1 : i + next;
            }

            valueLength = close;
        }
        else
#endif
        {
            int close = buffer.Slice(valueStart).IndexOf(quote);
            if (close < 0)
            {
                return NeedMoreData();
            }

            valueLength = close;
#if !NET
            ReadOnlySpan<byte> value = buffer.Slice(valueStart, valueLength);
            for (int i = 0; validate && i < value.Length; i++)
            {
                byte c = value[i];
                if (c == XmlConstants.LessThan)
                {
                    throw new XmlException("The '<' character cannot be used in an attribute value.");
                }

                if (c == XmlConstants.Ampersand)
                {
                    int len = XmlEscaping.ValidateReference(value.Slice(i), out _);
                    if (len < 0)
                    {
                        throw new XmlException("An entity reference is not terminated by ';'.");
                    }

                    i += len - 1;
                }
                else if (XmlCharacters.IsInvalidControl(c))
                {
                    throw new XmlException($"The character 0x{c:X2} is not allowed in XML content.");
                }
            }
#endif
        }

        pos = valueStart + valueLength + 1;
        return ConsumeResult.Success;
    }

    private ConsumeResult ReadAttributeOrTagEnd()
    {
        ReadOnlySpan<byte> buffer = _buffer;
        int pos = _consumed;
        while (pos < buffer.Length && XmlCharacters.IsWhitespace(buffer[pos]))
        {
            pos++;
        }

        if (pos >= buffer.Length)
        {
            return NeedMoreData();
        }

        byte b = buffer[pos];
        if (b == XmlConstants.Slash)
        {
            if (pos + 1 >= buffer.Length)
            {
                return NeedMoreData();
            }

            _flags &= ~ReaderFlags.InStartTag;
            int tokenStart = pos;
            _consumed = pos + 2;
            SetEndElementToken(tokenStart);
            return ConsumeResult.Success;
        }

        if (b == XmlConstants.GreaterThan)
        {
            _flags &= ~ReaderFlags.InStartTag;
            _consumed = pos + 1;
            return ConsumeResult.Skipped;
        }

        // The start tag scan checked these attributes. A reader resumed inside a start tag checks them again: it relies on
        // the caller passing the same bytes, and a caller that does not must not get unchecked attributes.
        ConsumeResult r = ScanAttribute(buffer, ref pos, out int nameStart, out int nameLength, out _, out int valueStart, out int valueLength, validate: _resumedInStartTag);
        if (r != ConsumeResult.Success)
        {
            return r;
        }

        // References and whitespace that attribute-value normalization changes.
        bool escaped = buffer.Slice(valueStart, valueLength).IndexOfAny(AttributeValueSpecialBytes) >= 0;

        _consumed = pos;
        _tokenType = XmlTokenType.Attribute;
        _tokenStart = nameStart;
        _tokenFrame = _frame;
        _nameStart = nameStart;
        _nameLength = nameLength;
        _valueStart = valueStart;
        _valueLength = valueLength;
        _valueIsEscaped = escaped;
        _isEmptyElement = false;
        _currentDepth = _frame!.Depth;
        return ConsumeResult.Success;
    }

    // ------------------------------------------------------------------ end tags

    private ConsumeResult ReadEndTag()
    {
        ReadOnlySpan<byte> buffer = _buffer;
        int tagStart = _consumed;
        int pos = tagStart + 2;

        // Fast path: an end tag almost always is exactly "</name>" for the open element, so compare it directly
        // instead of scanning the name first. Anything else (whitespace, mismatch, truncated data) takes the full path.
        ElementFrame? open = _frame;
        if (open is not null)
        {
            ReadOnlySpan<byte> expected = open.Name.Bytes;
            int after = pos + expected.Length;
            if (after < buffer.Length && buffer[after] == XmlConstants.GreaterThan && buffer.Slice(pos, expected.Length).SequenceEqual(expected))
            {
                _consumed = after + 1;
                SetEndElementToken(tagStart);
                return ConsumeResult.Success;
            }
        }

        int nameStart = pos;
        pos = XmlCharacters.SkipNameBytes(buffer, pos);

        if (pos >= buffer.Length)
        {
            return NeedMoreData();
        }

        ReadOnlySpan<byte> name = buffer.Slice(nameStart, pos - nameStart);
        while (pos < buffer.Length && XmlCharacters.IsWhitespace(buffer[pos]))
        {
            pos++;
        }

        if (pos >= buffer.Length)
        {
            return NeedMoreData();
        }

        if (buffer[pos] != XmlConstants.GreaterThan)
        {
            throw new XmlException("Expected '>' at the end of an end tag.");
        }

        if (_frame is null)
        {
            throw new XmlException($"Unexpected end tag '</{Utf8Util.GetString(name)}>'.");
        }

        if (!name.SequenceEqual(_frame.Name.Bytes))
        {
            throw new XmlException($"The end tag '</{Utf8Util.GetString(name)}>' does not match the start tag '<{_frame.Name.Value}>'.");
        }

        _consumed = pos + 1;
        SetEndElementToken(tagStart);
        return ConsumeResult.Success;
    }

    private void SetEndElementToken(int tokenStart)
    {
        ElementFrame frame = _frame!;
        _tokenType = XmlTokenType.EndElement;
        _tokenStart = tokenStart;
        _tokenFrame = frame;
        _nameStart = 0;
        _nameLength = 0;
        _valueStart = 0;
        _valueLength = 0;
        _valueIsEscaped = false;
        _isEmptyElement = false;
        _currentDepth = frame.Depth - 1;
        _frame = frame.Parent;
        if (_frame is null)
        {
            _flags |= ReaderFlags.RootClosed;
        }
    }

    // ------------------------------------------------------------------ PIs, comments, CDATA, DOCTYPE

    private ConsumeResult ReadProcessingInstruction()
    {
        ReadOnlySpan<byte> buffer = _buffer;
        int start = _consumed;
        int pos = start + 2;
        int targetStart = pos;
        pos = XmlCharacters.SkipNameBytes(buffer, pos);

        if (pos >= buffer.Length)
        {
            return NeedMoreData();
        }

        int targetLength = pos - targetStart;
        if (targetLength == 0)
        {
            throw new XmlException("A processing instruction must have a target name.");
        }

        int endRel = buffer.Slice(pos).IndexOf(XmlConstants.PIEnd);
        if (endRel < 0)
        {
            return NeedMoreData();
        }

        int end = pos + endRel;
        if (pos < end && !XmlCharacters.IsWhitespace(buffer[pos]))
        {
            throw new XmlException("Expected whitespace after the processing instruction target.");
        }

        while (pos < end && XmlCharacters.IsWhitespace(buffer[pos]))
        {
            pos++;
        }

        ReadOnlySpan<byte> target = buffer.Slice(targetStart, targetLength);
        bool isDeclaration = false;
        if (targetLength == 3 && (target[0] | 0x20) == 'x' && (target[1] | 0x20) == 'm' && (target[2] | 0x20) == 'l')
        {
            if (!target.SequenceEqual(XmlConstants.XmlBytes) || (_flags & ReaderFlags.ContentStarted) != 0)
            {
                throw new XmlException("The XML declaration is only allowed at the very beginning of the document; processing instruction targets matching 'xml' are reserved.");
            }

            isDeclaration = true;
            XmlPrologParser.ParseDeclaration(buffer.Slice(pos, end - pos)); // validates
        }

        _consumed = end + 2;
        if (!_options.ReadProcessingInstructions && !(isDeclaration && _options.ReadXmlDeclaration))
        {
            return ConsumeResult.Skipped;
        }

        // Line endings in the data are normalized when the value is read, as for comments (no references in a PI).
        SetValueToken(isDeclaration ? XmlTokenType.XmlDeclaration : XmlTokenType.ProcessingInstruction, start, pos, end - pos,
            escaped: buffer.Slice(pos, end - pos).IndexOf(XmlConstants.CarriageReturn) >= 0);
        _nameStart = targetStart;
        _nameLength = targetLength;
        return ConsumeResult.Success;
    }

    private enum PrefixMatch : byte
    {
        NoMatch,
        Match,
        NeedMore,
    }

    private static PrefixMatch MatchPrefix(ReadOnlySpan<byte> remaining, ReadOnlySpan<byte> literal)
    {
        if (remaining.Length >= literal.Length)
        {
            return remaining.Slice(0, literal.Length).SequenceEqual(literal) ? PrefixMatch.Match : PrefixMatch.NoMatch;
        }

        return literal.Slice(0, remaining.Length).SequenceEqual(remaining) ? PrefixMatch.NeedMore : PrefixMatch.NoMatch;
    }

    private ConsumeResult ReadMarkupDeclaration()
    {
        ReadOnlySpan<byte> remaining = _buffer.Slice(_consumed);

        PrefixMatch m = MatchPrefix(remaining, XmlConstants.CommentStart);
        if (m == PrefixMatch.Match) return ReadComment();
        bool needMore = m == PrefixMatch.NeedMore;

        m = MatchPrefix(remaining, XmlConstants.CDataStart);
        if (m == PrefixMatch.Match) return ReadCData();
        needMore |= m == PrefixMatch.NeedMore;

        m = MatchPrefix(remaining, XmlConstants.DocTypeStart);
        if (m == PrefixMatch.Match) return ReadDocumentType();
        needMore |= m == PrefixMatch.NeedMore;

        if (needMore)
        {
            return NeedMoreData();
        }

        throw new XmlException("Unrecognized markup declaration starting with '<!'.");
    }

    private ConsumeResult ReadComment()
    {
        int start = _consumed;
        int contentStart = start + 4;
        int endRel = _buffer.Slice(contentStart).IndexOf(XmlConstants.CommentEnd);
        if (endRel < 0)
        {
            return NeedMoreData();
        }

        ReadOnlySpan<byte> content = _buffer.Slice(contentStart, endRel);
        if (content.IndexOf(XmlConstants.DoubleDash) >= 0 || (content.Length > 0 && content[content.Length - 1] == XmlConstants.Dash))
        {
            throw new XmlException("The string '--' is not allowed inside a comment.");
        }

        if (_options.CommentHandling == XmlCommentHandling.Disallow)
        {
            throw new XmlException("Comments are not allowed by the reader options.");
        }

        _consumed = contentStart + endRel + 3;
        if (_options.CommentHandling == XmlCommentHandling.Skip)
        {
            return ConsumeResult.Skipped;
        }

        SetValueToken(XmlTokenType.Comment, start, contentStart, endRel, escaped: content.IndexOf(XmlConstants.CarriageReturn) >= 0);
        return ConsumeResult.Success;
    }

    private ConsumeResult ReadCData()
    {
        if (_frame is null && !_options.AllowMultipleValues)
        {
            throw new XmlException("CDATA sections are only allowed inside the root element.");
        }

        int start = _consumed;
        int contentStart = start + 9;
        int endRel = _buffer.Slice(contentStart).IndexOf(XmlConstants.CDataEnd);
        if (endRel < 0)
        {
            return NeedMoreData();
        }

        ReadOnlySpan<byte> content = _buffer.Slice(contentStart, endRel);
        for (int i = 0; i < content.Length; i++)
        {
            if (XmlCharacters.IsInvalidControl(content[i]))
            {
                throw new XmlException($"The character 0x{content[i]:X2} is not allowed in XML content.");
            }
        }

        _consumed = contentStart + endRel + 3;
        SetValueToken(XmlTokenType.CData, start, contentStart, endRel, escaped: content.IndexOf(XmlConstants.CarriageReturn) >= 0);
        return ConsumeResult.Success;
    }

    private ConsumeResult ReadDocumentType()
    {
        if ((_flags & ReaderFlags.RootSeen) != 0)
        {
            throw new XmlException("A DOCTYPE declaration must appear before the root element.");
        }

        ReadOnlySpan<byte> buffer = _buffer;
        int start = _consumed;
        int pos = start + 9;
        byte quote = 0;
        int brackets = 0;
        int end;
        while (true)
        {
            if (pos >= buffer.Length)
            {
                return NeedMoreData();
            }

            byte c = buffer[pos];
            if (quote != 0)
            {
                if (c == quote) quote = 0;
            }
            else if (c == XmlConstants.Quote || c == XmlConstants.Apostrophe)
            {
                quote = c;
            }
            else if (c == XmlConstants.OpenBracket)
            {
                brackets++;
            }
            else if (c == XmlConstants.CloseBracket)
            {
                brackets--;
            }
            else if (c == XmlConstants.GreaterThan && brackets <= 0)
            {
                end = pos;
                break;
            }

            pos++;
        }

        if (_options.DocumentTypeHandling == XmlDocumentTypeHandling.Disallow)
        {
            throw new XmlException("DTDs are prohibited by the reader options. Set XmlReaderOptions.DocumentTypeHandling to Skip or Allow to accept them (DTDs are never processed).");
        }

        int valueStart = start + 9;
        if (valueStart >= end || !XmlCharacters.IsWhitespace(buffer[valueStart]))
        {
            throw new XmlException("Whitespace is required after '<!DOCTYPE'.");
        }

        while (valueStart < end && XmlCharacters.IsWhitespace(buffer[valueStart]))
        {
            valueStart++;
        }

        if ((_flags & ReaderFlags.DocumentTypeSeen) != 0)
        {
            throw new XmlException("A document can contain only one DOCTYPE declaration.");
        }

        XmlPrologParser.ParseDocumentType(buffer.Slice(valueStart, end - valueStart)); // validates
        _flags |= ReaderFlags.DocumentTypeSeen;
        _consumed = end + 1;
        if (_options.DocumentTypeHandling == XmlDocumentTypeHandling.Skip)
        {
            return ConsumeResult.Skipped;
        }

        SetValueToken(XmlTokenType.DocumentType, start, valueStart, end - valueStart, escaped: false);
        return ConsumeResult.Success;
    }

    // ------------------------------------------------------------------ diagnostics

    /// <summary>
    /// The zero-based line, byte position and character (UTF-16) position in that line of <paramref name="position"/> in
    /// the buffer. Counted from the last position asked for in the same buffer when that is not after it
    /// (<see cref="XmlLineCache"/>), so asking for the position of every token costs one pass over the document.
    /// </summary>
    private readonly void GetLineInfo(int position, out long lineNumber, out long bytePositionInLine, out long charPositionInLine)
    {
        int limit = Math.Min(position, _buffer.Length);
        XmlLineCache cache = _names.LineCache ??= new XmlLineCache();
        long key = _documentBase + _bufferStart;
        if (cache.Key != key || cache.Offset > limit)
        {
            cache.Key = key;
            cache.Offset = 0;
            cache.Lines = 0;
            cache.LastNewLine = -1;
            cache.Chars = 0;
        }

        int start = cache.Offset;
        ReadOnlySpan<byte> segment = _buffer.Slice(start, limit - start);
        int last = segment.LastIndexOf(XmlConstants.LineFeed);
        if (last >= 0)
        {
            cache.Lines += XmlLineCache.CountLineFeeds(segment.Slice(0, last + 1));
            cache.LastNewLine = start + last;
            cache.Chars = XmlLineCache.CountChars(segment.Slice(last + 1));
        }
        else
        {
            cache.Chars += XmlLineCache.CountChars(segment);
        }

        cache.Offset = limit;
        lineNumber = _lineBase + cache.Lines;
        bytePositionInLine = cache.LastNewLine < 0 ? _bytePositionBase + limit : limit - cache.LastNewLine - 1;
        charPositionInLine = cache.LastNewLine < 0 ? _charPositionBase + cache.Chars : cache.Chars;
    }

    /// <summary>
    /// Gets the zero-based line of the start of the current token (counting line feeds, as
    /// <see cref="XmlException.LineNumber"/> does).
    /// </summary>
    /// <remarks>Line information is counted when asked for, from the last position asked for: free unless used.</remarks>
    public readonly long LineNumber
    {
        get
        {
            GetLineInfo(_tokenStart, out long line, out _, out _);
            return line;
        }
    }

    /// <summary>Gets the zero-based byte position in its line of the start of the current token.</summary>
    public readonly long BytePositionInLine
    {
        get
        {
            GetLineInfo(_tokenStart, out _, out long position, out _);
            return position;
        }
    }

    /// <summary>
    /// Gets the zero-based character (UTF-16 code unit) position in its line of the start of the current token: the
    /// column an editor shows, minus one (<c>System.Xml.IXmlLineInfo.LinePosition</c> is one-based).
    /// </summary>
    public readonly long CharPositionInLine
    {
        get
        {
            GetLineInfo(_tokenStart, out _, out _, out long chars);
            return chars;
        }
    }

    /// <summary>Sets the line information of <paramref name="exception"/> to the start of the current token, unless it has some.</summary>
    internal readonly void AttachTokenLineInfo(XmlException exception)
    {
        if (exception.LineNumber is null)
        {
            GetLineInfo(_tokenStart, out long line, out long position, out long chars);
            exception.LineNumber = line;
            exception.BytePositionInLine = position;
            exception.CharPositionInLine = chars;
            exception.DocumentOffset = _documentBase + _bufferStart + _tokenStart;
        }
    }
}
