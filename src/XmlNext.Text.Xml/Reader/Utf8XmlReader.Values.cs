using System.Buffers;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace XmlNext.Text.Xml;

public ref partial struct Utf8XmlReader
{
    // ------------------------------------------------------------------ values

    private readonly void ThrowIfNoValue()
    {
        switch (_tokenType)
        {
            case XmlTokenType.Attribute:
            case XmlTokenType.Text:
            case XmlTokenType.Whitespace:
            case XmlTokenType.CData:
            case XmlTokenType.Comment:
            case XmlTokenType.ProcessingInstruction:
            case XmlTokenType.XmlDeclaration:
            case XmlTokenType.DocumentType:
                return;
            default:
                throw new InvalidOperationException($"Cannot get the value of a token type '{_tokenType}'. Use ReadContentAsString() to read the text content of an element.");
        }
    }

    /// <summary>Returns the unescaped value of the current token (may allocate when <see cref="ValueIsEscaped"/> is true).</summary>
    internal readonly ReadOnlySpan<byte> GetUnescapedValue()
    {
        ThrowIfNoValue();
        ReadOnlySpan<byte> raw = _buffer.Slice(_valueStart, _valueLength);
        if (!_valueIsEscaped)
        {
            return raw;
        }

        switch (_tokenType)
        {
            case XmlTokenType.Attribute:
                return XmlEscaping.UnescapeToArray(raw, isAttribute: true);
            case XmlTokenType.Text:
            case XmlTokenType.Whitespace:
                return XmlEscaping.UnescapeToArray(raw, isAttribute: false);
            default:
                return NormalizeNewLines(raw);
        }
    }

    private static byte[] NormalizeNewLines(ReadOnlySpan<byte> raw)
    {
        byte[] result = new byte[raw.Length];
        int written = 0;
        for (int i = 0; i < raw.Length; i++)
        {
            byte b = raw[i];
            if (b == XmlConstants.CarriageReturn)
            {
                result[written++] = XmlConstants.LineFeed;
                if (i + 1 < raw.Length && raw[i + 1] == XmlConstants.LineFeed)
                {
                    i++;
                }
            }
            else
            {
                result[written++] = b;
            }
        }

        Array.Resize(ref result, written);
        return result;
    }

    /// <summary>
    /// Gets the unescaped value of the current Attribute, Text, Whitespace, CData, Comment or processing-instruction token.
    /// </summary>
    /// <exception cref="InvalidOperationException">The current token does not carry a value (e.g. StartElement).</exception>
    public readonly string GetString() => Utf8Util.GetString(GetUnescapedValue());

    /// <summary>Copies the unescaped UTF-8 value of the current token into <paramref name="utf8Destination"/>.</summary>
    /// <returns>The number of bytes written.</returns>
    public readonly int CopyString(Span<byte> utf8Destination)
    {
        ReadOnlySpan<byte> value = GetUnescapedValue();
        if (value.Length > utf8Destination.Length)
        {
            throw new ArgumentException("The destination buffer is too small.", nameof(utf8Destination));
        }

        value.CopyTo(utf8Destination);
        return value.Length;
    }

    /// <summary>Decodes the current token's value as base64 (whitespace is ignored, as in xs:base64Binary).</summary>
    public readonly byte[] GetBytesFromBase64()
    {
        if (!TryGetBytesFromBase64(out byte[]? value))
        {
            throw new FormatException("The XML value is not in a valid base64 format.");
        }

        return value;
    }

    /// <summary>Attempts to decode the current token's value as base64.</summary>
    public readonly bool TryGetBytesFromBase64([NotNullWhen(true)] out byte[]? value) => TryDecodeBase64(GetUnescapedValue(), out value);

    internal static bool TryDecodeBase64(ReadOnlySpan<byte> utf8, [NotNullWhen(true)] out byte[]? value)
    {
        byte[]? compacted = null;
        for (int i = 0; i < utf8.Length; i++)
        {
            if (XmlCharacters.IsWhitespace(utf8[i]))
            {
                compacted = new byte[utf8.Length];
                int n = 0;
                foreach (byte b in utf8)
                {
                    if (!XmlCharacters.IsWhitespace(b))
                    {
                        compacted[n++] = b;
                    }
                }

                utf8 = new ReadOnlySpan<byte>(compacted, 0, n);
                break;
            }
        }

        byte[] decoded = new byte[Base64.GetMaxDecodedFromUtf8Length(utf8.Length)];
        OperationStatus status = Base64.DecodeFromUtf8(utf8, decoded, out int consumed, out int written);
        if (status != OperationStatus.Done || consumed != utf8.Length)
        {
            value = null;
            return false;
        }

        if (written != decoded.Length)
        {
            Array.Resize(ref decoded, written);
        }

        value = decoded;
        return true;
    }

    // ------------------------------------------------------------------ prolog

    /// <summary>Parses the current <see cref="XmlTokenType.XmlDeclaration"/> token.</summary>
    public readonly XmlDeclarationInfo GetXmlDeclaration()
    {
        if (_tokenType != XmlTokenType.XmlDeclaration)
        {
            throw new InvalidOperationException($"GetXmlDeclaration requires an XmlDeclaration token, not '{_tokenType}'.");
        }

        return XmlPrologParser.ParseDeclaration(ValueSpan);
    }

    /// <summary>Parses the current <see cref="XmlTokenType.DocumentType"/> token (name, public/system identifiers, raw internal subset).</summary>
    public readonly XmlDocumentTypeInfo GetDocumentType()
    {
        if (_tokenType != XmlTokenType.DocumentType)
        {
            throw new InvalidOperationException($"GetDocumentType requires a DocumentType token, not '{_tokenType}'.");
        }

        return XmlPrologParser.ParseDocumentType(ValueSpan);
    }

    // ------------------------------------------------------------------ names & namespaces

    /// <summary>Gets the qualified name of the current StartElement, EndElement, Attribute or processing-instruction token.</summary>
    public readonly string GetName()
    {
        switch (_tokenType)
        {
            case XmlTokenType.StartElement:
            case XmlTokenType.EndElement:
                return _tokenFrame!.Name.Value;
            case XmlTokenType.Attribute:
            case XmlTokenType.ProcessingInstruction:
            case XmlTokenType.XmlDeclaration:
                return Utf8Util.GetString(Name);
            default:
                throw new InvalidOperationException($"The token type '{_tokenType}' does not have a name.");
        }
    }

    /// <summary>Gets the local name of the current StartElement, EndElement or Attribute token.</summary>
    public readonly string GetLocalName()
    {
        if (_tokenType == XmlTokenType.StartElement || _tokenType == XmlTokenType.EndElement)
        {
            return _tokenFrame!.Name.LocalName;
        }

        if (_tokenType == XmlTokenType.Attribute)
        {
            return Utf8Util.GetString(LocalName);
        }

        throw new InvalidOperationException($"The token type '{_tokenType}' does not have a name.");
    }

    /// <summary>
    /// Gets the namespace URI of the current StartElement, EndElement or Attribute token ("" when the name is not in a namespace).
    /// </summary>
    public readonly string GetNamespaceUri()
    {
        ReadOnlySpan<byte> prefix;
        switch (_tokenType)
        {
            case XmlTokenType.StartElement:
            case XmlTokenType.EndElement:
                prefix = _tokenFrame!.Name.PrefixSpan;
                break;
            case XmlTokenType.Attribute:
                prefix = Prefix;
                if (prefix.IsEmpty)
                {
                    return Name.SequenceEqual(XmlConstants.XmlnsBytes) ? XmlConstants.XmlnsNamespace : string.Empty;
                }

                break;
            default:
                throw new InvalidOperationException($"The token type '{_tokenType}' does not have a namespace.");
        }

        return ElementFrame.ResolvePrefix(_tokenFrame, prefix)
            ?? throw new XmlException($"The namespace prefix '{Utf8Util.GetString(prefix)}' is not defined.");
    }

    /// <summary>Compares the local name of the current token with the given UTF-8 text.</summary>
    public readonly bool LocalNameEquals(ReadOnlySpan<byte> utf8LocalName) => LocalName.SequenceEqual(utf8LocalName);

    /// <summary>Compares the local name of the current token with the given text.</summary>
    public readonly bool LocalNameEquals(string localName) => Utf8Util.EqualsString(LocalName, localName);

    /// <summary>Compares the qualified name of the current token with the given UTF-8 text.</summary>
    public readonly bool NameEquals(ReadOnlySpan<byte> utf8Name) => Name.SequenceEqual(utf8Name);

    /// <summary>Compares the qualified name of the current token with the given text.</summary>
    public readonly bool NameEquals(string name) => Utf8Util.EqualsString(Name, name);

    /// <summary>
    /// Compares the namespace URI of the current StartElement, EndElement or Attribute token with the given UTF-8 text,
    /// without allocating (an unprefixed attribute is in no namespace, as in <see cref="GetNamespaceUri"/>).
    /// </summary>
    /// <exception cref="InvalidOperationException">The current token has no name.</exception>
    /// <exception cref="XmlException">The prefix of the name is not declared.</exception>
    public readonly bool NamespaceUriEquals(ReadOnlySpan<byte> utf8NamespaceUri)
    {
        ReadOnlySpan<byte> prefix;
        switch (_tokenType)
        {
            case XmlTokenType.StartElement:
            case XmlTokenType.EndElement:
                prefix = _tokenFrame!.Name.PrefixSpan;
                break;
            case XmlTokenType.Attribute:
                prefix = Prefix;
                if (prefix.IsEmpty)
                {
                    return Name.SequenceEqual(XmlConstants.XmlnsBytes)
                        ? utf8NamespaceUri.SequenceEqual(XmlNamespaces.XmlnsUtf8)
                        : utf8NamespaceUri.IsEmpty;
                }

                break;
            default:
                throw new InvalidOperationException($"The token type '{_tokenType}' does not have a namespace.");
        }

        if (!ElementFrame.TryResolvePrefixUtf8(_tokenFrame, prefix, out ReadOnlySpan<byte> uri))
        {
            throw new XmlException($"The namespace prefix '{Utf8Util.GetString(prefix)}' is not defined.");
        }

        return uri.SequenceEqual(utf8NamespaceUri);
    }

    /// <summary>Compares the namespace URI of the current StartElement, EndElement or Attribute token with the given text.</summary>
    public readonly bool NamespaceUriEquals(string namespaceUri)
    {
        ArgumentNullException.ThrowIfNull(namespaceUri);

        return GetNamespaceUri() == namespaceUri;
    }

    // ------------------------------------------------------------------ attribute look-up on a start tag

    /// <summary>Iterates the attributes of the current start tag without moving the reader.</summary>
    private readonly bool TryReadNextAttribute(ref int pos, out int nameStart, out int nameLength, out int valueStart, out int valueLength)
    {
        ReadOnlySpan<byte> buffer = _buffer;
        nameStart = nameLength = valueStart = valueLength = 0;
        while (pos < buffer.Length && XmlCharacters.IsWhitespace(buffer[pos]))
        {
            pos++;
        }

        if (pos >= buffer.Length || buffer[pos] == XmlConstants.GreaterThan || buffer[pos] == XmlConstants.Slash)
        {
            return false;
        }

        nameStart = pos;
        pos = XmlCharacters.SkipNameBytes(buffer, pos);

        nameLength = pos - nameStart;
        while (pos < buffer.Length && buffer[pos] != XmlConstants.Quote && buffer[pos] != XmlConstants.Apostrophe)
        {
            pos++; // whitespace and '='
        }

        if (pos >= buffer.Length)
        {
            return false;
        }

        byte quote = buffer[pos];
        valueStart = pos + 1;
        int close = buffer.Slice(valueStart).IndexOf(quote);
        if (close < 0)
        {
            return false;
        }

        valueLength = close;
        pos = valueStart + close + 1;
        return true;
    }

    /// <summary>
    /// Looks up an attribute (by qualified name) of the current StartElement without advancing the reader.
    /// </summary>
    /// <exception cref="InvalidOperationException">The reader is not positioned on a StartElement token.</exception>
    public readonly bool TryGetAttribute(string name, [NotNullWhen(true)] out string? value)
    {
        if (_tokenType != XmlTokenType.StartElement)
        {
            throw new InvalidOperationException("TryGetAttribute can only be called when the reader is positioned on a StartElement token.");
        }

        int pos = _attributeScanStart;
        while (TryReadNextAttribute(ref pos, out int nameStart, out int nameLength, out int valueStart, out int valueLength))
        {
            if (Utf8Util.EqualsString(_buffer.Slice(nameStart, nameLength), name))
            {
                value = XmlEscaping.UnescapeToString(_buffer.Slice(valueStart, valueLength), isAttribute: true);
                return true;
            }
        }

        value = null;
        return false;
    }

    /// <summary>
    /// Looks up an attribute (by local name and namespace URI) of the current StartElement without advancing the reader.
    /// </summary>
    public readonly bool TryGetAttribute(string localName, string namespaceUri, [NotNullWhen(true)] out string? value)
    {
        if (_tokenType != XmlTokenType.StartElement)
        {
            throw new InvalidOperationException("TryGetAttribute can only be called when the reader is positioned on a StartElement token.");
        }

        int pos = _attributeScanStart;
        while (TryReadNextAttribute(ref pos, out int nameStart, out int nameLength, out int valueStart, out int valueLength))
        {
            ReadOnlySpan<byte> name = _buffer.Slice(nameStart, nameLength);
            int colon = name.IndexOf(XmlConstants.Colon);
            ReadOnlySpan<byte> local = colon < 0 ? name : name.Slice(colon + 1);
            if (!Utf8Util.EqualsString(local, localName))
            {
                continue;
            }

            string ns = colon < 0 ? string.Empty : (ElementFrame.ResolvePrefix(_tokenFrame, name.Slice(0, colon)) ?? string.Empty);
            if (ns == (namespaceUri ?? string.Empty))
            {
                value = XmlEscaping.UnescapeToString(_buffer.Slice(valueStart, valueLength), isAttribute: true);
                return true;
            }
        }

        value = null;
        return false;
    }

    /// <summary>
    /// Looks up an attribute by UTF-8 local name and namespace URI on the current StartElement without advancing the
    /// reader or allocating for the comparison (e.g. <c>reader.TryGetAttribute("type"u8, XmlNamespaces.XsiUtf8, out var v)</c>).
    /// </summary>
    public readonly bool TryGetAttribute(ReadOnlySpan<byte> utf8LocalName, ReadOnlySpan<byte> utf8NamespaceUri, [NotNullWhen(true)] out string? value)
    {
        if (_tokenType != XmlTokenType.StartElement)
        {
            throw new InvalidOperationException("TryGetAttribute can only be called when the reader is positioned on a StartElement token.");
        }

        if (TryGetAttributeRaw(utf8LocalName, utf8NamespaceUri, out ReadOnlySpan<byte> raw))
        {
            value = XmlEscaping.UnescapeToString(raw, isAttribute: true);
            return true;
        }

        value = null;
        return false;
    }

    /// <summary>Finds an attribute by UTF-8 local name + namespace and returns its raw (still escaped) value bytes.</summary>
    internal readonly bool TryGetAttributeRaw(ReadOnlySpan<byte> utf8LocalName, ReadOnlySpan<byte> utf8NamespaceUri, out ReadOnlySpan<byte> rawValue)
    {
        int pos = _attributeScanStart;
        while (TryReadNextAttribute(ref pos, out int nameStart, out int nameLength, out int valueStart, out int valueLength))
        {
            ReadOnlySpan<byte> name = _buffer.Slice(nameStart, nameLength);
            int colon = name.IndexOf(XmlConstants.Colon);
            ReadOnlySpan<byte> local = colon < 0 ? name : name.Slice(colon + 1);
            if (!local.SequenceEqual(utf8LocalName))
            {
                continue;
            }

            // Unprefixed attributes are in no namespace (the default namespace does not apply to attributes).
            bool nsMatches = colon < 0
                ? utf8NamespaceUri.IsEmpty
                : ElementFrame.TryResolvePrefixUtf8(_tokenFrame, name.Slice(0, colon), out ReadOnlySpan<byte> uri) && uri.SequenceEqual(utf8NamespaceUri);
            if (nsMatches)
            {
                rawValue = _buffer.Slice(valueStart, valueLength);
                return true;
            }
        }

        rawValue = default;
        return false;
    }

    /// <summary>True when the current StartElement carries <c>xsi:nil="true"</c> (or <c>"1"</c>). Allocation-free.</summary>
    internal readonly bool IsNil()
    {
        if (_tokenType != XmlTokenType.StartElement || !TryGetAttributeRaw("nil"u8, XmlNamespaces.XsiUtf8, out ReadOnlySpan<byte> raw))
        {
            return false;
        }

        if (raw.IndexOf((byte)'&') >= 0)
        {
            string text = XmlEscaping.UnescapeToString(raw, isAttribute: true).Trim();
            return text is "true" or "1";
        }

        int start = 0;
        int end = raw.Length;
        while (start < end && XmlCharacters.IsWhitespace(raw[start]))
        {
            start++;
        }

        while (end > start && XmlCharacters.IsWhitespace(raw[end - 1]))
        {
            end--;
        }

        ReadOnlySpan<byte> trimmed = raw.Slice(start, end - start);
        return trimmed.SequenceEqual("true"u8) || trimmed.SequenceEqual("1"u8);
    }

    // ------------------------------------------------------------------ skipping & content

    /// <summary>
    /// Skips the children of the current element. When positioned on a StartElement (or one of its Attribute tokens)
    /// the reader is advanced to the matching EndElement. For other tokens this is a no-op.
    /// </summary>
    /// <exception cref="InvalidOperationException">The reader was created with <c>isFinalBlock: false</c>; use <see cref="TrySkip"/>.</exception>
    public void Skip()
    {
        if (!IsFinalBlock)
        {
            throw new InvalidOperationException("Cannot skip tokens on partial XML. Either get the whole payload and create a Utf8XmlReader instance where isFinalBlock is true or call TrySkip.");
        }

        SkipHelper();
    }

    /// <summary>Tries to skip the children of the current element; restores the reader if there is not enough data.</summary>
    public bool TrySkip()
    {
        if (IsFinalBlock)
        {
            SkipHelper();
            return true;
        }

        Checkpoint restore = GetCheckpoint(); // not a copy of the reader (see GetCheckpoint)
        if (SkipHelper())
        {
            return true;
        }

        Restore(restore);
        return false;
    }

    private bool SkipHelper()
    {
        ElementFrame? target;
        if (_tokenType == XmlTokenType.StartElement)
        {
            target = _tokenFrame;
        }
        else if (_tokenType == XmlTokenType.Attribute)
        {
            target = _frame;
        }
        else
        {
            return true;
        }

        while (Read())
        {
            if (_tokenType == XmlTokenType.EndElement && ReferenceEquals(_tokenFrame, target))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Reads the text content of the current element (positioned on its StartElement or one of its attributes),
    /// concatenating Text, Whitespace and CDATA tokens, and leaves the reader on the element's EndElement.
    /// </summary>
    /// <exception cref="XmlException">The element contains child elements.</exception>
    public string ReadContentAsString() => Utf8Util.GetString(ReadContentAsUtf8());

    /// <summary>Same as <see cref="ReadContentAsString"/> but returns unescaped UTF-8 (no allocation for a single unescaped text run).</summary>
    internal ReadOnlySpan<byte> ReadContentAsUtf8()
    {
        ElementFrame target;
        if (_tokenType == XmlTokenType.StartElement)
        {
            target = _tokenFrame!;
        }
        else if (_tokenType == XmlTokenType.Attribute)
        {
            target = _frame!;
        }
        else
        {
            throw new InvalidOperationException($"ReadContentAsString cannot be called when the reader is positioned on a '{_tokenType}' token.");
        }

        // A span rather than offsets: a sequence reader may move to another buffer before the end tag (the earlier buffer
        // stays valid, as segments belong to the caller and joined buffers are never reused).
        ReadOnlySpan<byte> single = default;
        byte[]? singleArray = null;
        bool haveSingle = false;
        byte[]? accumulator = null;
        int accumulated = 0;

        while (true)
        {
            if (!Read())
            {
                throw new XmlException($"Unexpected end of data while reading the content of element '{target.Name.Value}'.");
            }

            switch (_tokenType)
            {
                case XmlTokenType.Text:
                case XmlTokenType.Whitespace:
                case XmlTokenType.CData:
                    if (!haveSingle)
                    {
                        haveSingle = true;
                        if (_valueIsEscaped)
                        {
                            singleArray = GetUnescapedValue().ToArray();
                        }
                        else
                        {
                            single = ValueSpan;
                        }
                    }
                    else
                    {
                        if (accumulator is null)
                        {
                            ReadOnlySpan<byte> first = singleArray is not null ? new ReadOnlySpan<byte>(singleArray) : single;
                            accumulator = new byte[Math.Max(256, (first.Length + _valueLength) * 2)];
                            first.CopyTo(accumulator);
                            accumulated = first.Length;
                        }

                        ReadOnlySpan<byte> next = GetUnescapedValue();
                        if (accumulated + next.Length > accumulator.Length)
                        {
                            Array.Resize(ref accumulator, Math.Max(accumulator.Length * 2, accumulated + next.Length));
                        }

                        next.CopyTo(accumulator.AsSpan(accumulated));
                        accumulated += next.Length;
                    }

                    break;

                case XmlTokenType.StartElement:
                    throw new XmlException($"The element '{target.Name.Value}' contains the child element '{GetName()}' where simple (text) content was expected.");

                case XmlTokenType.EndElement:
                    if (ReferenceEquals(_tokenFrame, target))
                    {
                        if (accumulator is not null)
                        {
                            return new ReadOnlySpan<byte>(accumulator, 0, accumulated);
                        }

                        if (singleArray is not null)
                        {
                            return singleArray;
                        }

                        return single;
                    }

                    break;
            }
        }
    }

    // ------------------------------------------------------------------ complete elements (streaming deserialization)

    /// <summary>
    /// When the reader is on a StartElement whose whole subtree is in the buffer, makes this reader final over the part of
    /// the buffer that holds the subtree (up to the next incomplete element), so code written for complete data
    /// (<see cref="Skip"/>, <see cref="ReadContentAsString"/>, converters) can read the element in place, stopping at its end
    /// tag; <see cref="ExitCompleteElement"/> then makes the reader partial again. Returns false (leaving the reader as it is)
    /// when the subtree is not complete yet.
    /// </summary>
    /// <remarks>
    /// <para>In place rather than on a copy: the reader is larger than the JIT copies inline, and copying it per element
    /// (through a ref) went through a bulk-copy helper that dominated streaming deserialization.</para>
    /// <para>When the buffered part of the subtree is not well-formed, the reader may be made final over the whole buffer
    /// instead: reading reports the error at the point, and with the path, that reading complete data would.</para>
    /// </remarks>
    internal bool TryEnterCompleteElement(out XmlElementScope scope)
    {
        scope = default; // inactive: exiting changes nothing
        if (IsFinalBlock)
        {
            return true; // a final sequence reader reads on across its segments
        }

        // A partial sequence reader looks in its current buffer only (the probes below stay in it).
        XmlSequenceCursor? cursor = _cursor;
        _cursor = null;
        int limit = FindCompleteElementLimit();

        if (limit == IncompleteElement)
        {
            _cursor = cursor;
            return false;
        }

        // Inside the element the reader is a span reader over the buffer (BytesConsumed, TokenStartIndex and Position are
        // relative to it) until ExitCompleteElement.
        scope = new XmlElementScope(_buffer, _isFinalBlock, cursor);
        if (limit >= 0)
        {
            _buffer = _buffer.Slice(0, limit);
        }

        _isFinalBlock = true;
        return true;
    }

    /// <summary>
    /// Between tokens in element content, makes this reader final over the run of complete tokens that follows: up to the
    /// next incomplete element, or a partial token at the end of the buffer. Code written for complete data can then read
    /// sibling elements one after another (a collection's items) without asking for each whether it is complete; it must
    /// stop at <see cref="IsAtEndOfRun"/>, since the enclosing elements end beyond the run. <see cref="ExitCompleteElement"/>
    /// makes the reader partial again. Returns false (leaving the reader as it is) when no complete token follows.
    /// </summary>
    internal bool TryEnterCompleteRun(out XmlElementScope scope)
    {
        scope = default;
        if (IsFinalBlock)
        {
            return false; // already final: read as usual
        }

        // Right after a StartElement the reader is still in its start tag (attributes are read lazily): the content, and so
        // the run, starts after the tag's '>', which the first Read consumes.
        int start = _consumed;
        if ((_flags & ReaderFlags.InStartTag) != 0)
        {
            start = FindStartTagEnd(_buffer, _consumed);
            if (start < 0)
            {
                return false;
            }
        }

        XmlElementFrontier? frontier = _frontier;
        if (frontier is null || start < frontier.ScanStart)
        {
            frontier = XmlElementFrontier.Scan(_buffer, start);
            _frontier = frontier;
            XmlStreamingCounters.Add(ref XmlStreamingCounters.Scans, 1);
            XmlStreamingCounters.Add(ref XmlStreamingCounters.ScanBytes, _buffer.Length - start);
        }

        if (!frontier.Valid)
        {
            return false;
        }

        // At least one complete token after the start: reading never reaches the end of the run inside a token.
        int next = frontier.NextOpenAfter(start - 1);
        int limit = next < 0 ? frontier.End : Math.Min(next, frontier.End);
        if (limit <= start)
        {
            return false;
        }

        XmlStreamingCounters.Add(ref XmlStreamingCounters.Runs, 1);
        _inRun = true;
        scope = new XmlElementScope(_buffer, _isFinalBlock, _cursor);
        _cursor = null; // a sequence reader reads its current buffer only, as in TryEnterCompleteElement
        _buffer = _buffer.Slice(0, limit);
        _isFinalBlock = true;
        return true;
    }

    /// <summary>
    /// Like <see cref="TryEnterCompleteRun"/>, but without scanning for incomplete elements: the reader is made final over the
    /// whole buffer, and the caller reads items optimistically. Running out of data inside an item sets <see cref="RunHitEnd"/>
    /// (or makes the reading code throw); the caller then restores the checkpoint taken before the item and stops the run.
    /// <see cref="LimitRunToLastEndTag"/> ends the run after the last end tag of the first item's name, so this is rare.
    /// </summary>
    internal bool TryEnterOptimisticRun(out XmlElementScope scope)
    {
        scope = default;
        if (IsFinalBlock)
        {
            return false;
        }

        int start = _consumed;
        if ((_flags & ReaderFlags.InStartTag) != 0)
        {
            start = FindStartTagEnd(_buffer, _consumed);
            if (start < 0)
            {
                return false;
            }
        }

        if (start >= _buffer.Length)
        {
            return false;
        }

        XmlStreamingCounters.Add(ref XmlStreamingCounters.OptimisticRuns, 1);
        _inRun = true;
        _runHitEnd = false;
        scope = new XmlElementScope(_buffer, _isFinalBlock, _cursor);
        _cursor = null;
        _isFinalBlock = true;
        return true;
    }

    /// <summary>Inside an optimistic run: whether a read ran out of data (the item being read may be incomplete).</summary>
    internal bool RunHitEnd
    {
        readonly get => _runHitEnd;
        set => _runHitEnd = value;
    }

    /// <summary>
    /// On the StartElement of an item in an optimistic run: ends the run after the last end tag with the item's name in the
    /// buffer, when that is after the current position (items are usually complete up to there).
    /// </summary>
    internal void LimitRunToLastEndTag()
    {
        ReadOnlySpan<byte> name = _tokenFrame!.Name.Span;
        ReadOnlySpan<byte> buffer = _buffer;
        int end = buffer.Length;
        while (true)
        {
            int close = buffer.Slice(0, end).LastIndexOf("</"u8);
            if (close < _consumed)
            {
                return; // the item's end is not in the buffer: reading it hits the end, and the caller rolls back
            }

            ReadOnlySpan<byte> rest = buffer.Slice(close + 2);
            if (rest.StartsWith(name) && rest.Length > name.Length && (rest[name.Length] == (byte)'>' || XmlCharacters.IsWhitespace(rest[name.Length])))
            {
                int gt = rest.Slice(name.Length).IndexOf((byte)'>');
                if (gt >= 0)
                {
                    _buffer = buffer.Slice(0, close + 2 + name.Length + gt + 1);
                    return;
                }
            }

            end = close;
        }
    }

    /// <summary>The position after the '&gt;' of the start tag that <paramref name="position"/> is in (outside quoted attribute values), or -1 when it is not in the buffer.</summary>
    private static int FindStartTagEnd(ReadOnlySpan<byte> buffer, int position)
    {
        int j = position;
        while (j < buffer.Length)
        {
            int k = buffer.Slice(j).IndexOfAny((byte)'>', (byte)'"', (byte)'\'');
            if (k < 0)
            {
                return -1;
            }

            j += k;
            if (buffer[j] == (byte)'>')
            {
                return j + 1;
            }

            int close = buffer.Slice(j + 1).IndexOf(buffer[j]);
            if (close < 0)
            {
                return -1;
            }

            j += 1 + close + 1;
        }

        return -1;
    }

    /// <summary>
    /// Inside <see cref="TryEnterCompleteRun"/>: whether every token of the run has been read. <see cref="Read"/> also
    /// returns false at the end of a run (whitespace, comments or processing instructions it skips may end it).
    /// </summary>
    internal readonly bool IsAtEndOfRun => _consumed >= _buffer.Length;

    /// <summary>Makes the reader partial again after <see cref="TryEnterCompleteElement(out XmlElementScope)"/>, positioned after what was read.</summary>
    internal void ExitCompleteElement(XmlElementScope scope)
    {
        if (scope.IsActive)
        {
            _inRun = false;
            _runHitEnd = false;
            _buffer = scope.Buffer;
            _isFinalBlock = scope.WasFinal;
            _cursor = scope.Cursor;
        }
    }

    private const int IncompleteElement = -2;
    private const int WholeBuffer = -1;

    /// <summary>
    /// Where a final view over the current (complete) StartElement may end: an offset, <see cref="WholeBuffer"/>, or
    /// <see cref="IncompleteElement"/> when the subtree is not complete.
    /// </summary>
    private int FindCompleteElementLimit()
    {
        // Usually answered by one fast scan of the buffer per pass, rather than by tokenizing every child twice.
        if (_tokenType == XmlTokenType.StartElement)
        {
            XmlElementFrontier? frontier = _frontier;
            XmlStreamingCounters.Add(ref XmlStreamingCounters.LimitQueries, 1);
            if (frontier is null || _tokenStart < frontier.ScanStart)
            {
                if (frontier is null)
                {
                    XmlStreamingCounters.Add(ref XmlStreamingCounters.ScansAfterNull, 1);
                }
                else
                {
                    XmlStreamingCounters.Add(ref XmlStreamingCounters.ScansBeforeStart, 1);
                }

                frontier = XmlElementFrontier.Scan(_buffer, _tokenStart);
                _frontier = frontier;
                XmlStreamingCounters.Add(ref XmlStreamingCounters.Scans, 1);
                XmlStreamingCounters.Add(ref XmlStreamingCounters.ScanBytes, _buffer.Length - _tokenStart);
                if (XmlStreamingCounters.Enabled && frontier.Count > XmlStreamingCounters.MaxOpen)
                {
                    XmlStreamingCounters.MaxOpen = frontier.Count;
                }
            }

            if (frontier.Valid)
            {
                if (frontier.IsOpen(_tokenStart))
                {
                    return IncompleteElement;
                }

                // Up to the next incomplete element (a later sibling): reading this one stops at its end tag before.
                int next = frontier.NextOpenAfter(_tokenStart);
                return next < 0 ? WholeBuffer : next;
            }
        }

        Checkpoint start = GetCheckpoint();
        try
        {
            if (!TrySkip())
            {
                return IncompleteElement; // TrySkip restored the position
            }

            int end = _consumed;
            Restore(start);
            return end;
        }
        catch (XmlException)
        {
            // Every token before the error is complete, so the code reading the element reaches the same error.
            Restore(start);
            return WholeBuffer;
        }
    }

    /// <summary>Captures the position (cheaper than copying the reader, which needs a bulk-copy helper).</summary>
    internal readonly Checkpoint GetCheckpoint()
    {
        Checkpoint checkpoint;
        checkpoint.Consumed = _consumed;
        checkpoint.Flags = _flags;
        checkpoint.Frame = _frame;
        checkpoint.TokenType = _tokenType;
        checkpoint.TokenStart = _tokenStart;
        checkpoint.TokenFrame = _tokenFrame;
        checkpoint.NameStart = _nameStart;
        checkpoint.NameLength = _nameLength;
        checkpoint.ValueStart = _valueStart;
        checkpoint.ValueLength = _valueLength;
        checkpoint.ValueIsEscaped = _valueIsEscaped;
        checkpoint.IsEmptyElement = _isEmptyElement;
        checkpoint.CurrentDepth = _currentDepth;
        checkpoint.AttributeScanStart = _attributeScanStart;
        checkpoint.Cursor = _cursor;
        return checkpoint;
    }

    /// <summary>Goes back to a position from <see cref="GetCheckpoint"/> (a sequence reader goes back to that buffer too).</summary>
    internal void Restore(in Checkpoint checkpoint)
    {
        if (checkpoint.Cursor is not null && !ReferenceEquals(checkpoint.Cursor, _cursor))
        {
            RestoreCursor(checkpoint.Cursor);
        }

        _consumed = checkpoint.Consumed;
        _flags = checkpoint.Flags;
        _frame = checkpoint.Frame;
        _tokenType = checkpoint.TokenType;
        _tokenStart = checkpoint.TokenStart;
        _tokenFrame = checkpoint.TokenFrame;
        _nameStart = checkpoint.NameStart;
        _nameLength = checkpoint.NameLength;
        _valueStart = checkpoint.ValueStart;
        _valueLength = checkpoint.ValueLength;
        _valueIsEscaped = checkpoint.ValueIsEscaped;
        _isEmptyElement = checkpoint.IsEmptyElement;
        _currentDepth = checkpoint.CurrentDepth;
        _attributeScanStart = checkpoint.AttributeScanStart;
    }

    /// <summary>The mutable part of a reader's position (see <see cref="GetCheckpoint"/>).</summary>
    internal struct Checkpoint
    {
        internal int Consumed;
        internal ReaderFlags Flags;
        internal ElementFrame? Frame;
        internal XmlTokenType TokenType;
        internal int TokenStart;
        internal ElementFrame? TokenFrame;
        internal int NameStart;
        internal int NameLength;
        internal int ValueStart;
        internal int ValueLength;
        internal bool ValueIsEscaped;
        internal bool IsEmptyElement;
        internal int CurrentDepth;
        internal int AttributeScanStart;
        internal XmlSequenceCursor? Cursor;
    }

    // ------------------------------------------------------------------ internal accessors (DOM builders)

    internal readonly int TokenStart => _tokenStart;
    internal readonly int NameStartIndex => _nameStart;
    internal readonly int NameLengthValue => _nameLength;
    internal readonly int ValueStartIndex => _valueStart;
    internal readonly int ValueLengthValue => _valueLength;
    internal readonly int ConsumedIndex => _consumed;
    internal readonly ReadOnlySpan<byte> OriginalBuffer => _buffer;

    /// <summary>The input from <paramref name="start"/> (a <see cref="TokenStartIndex"/>) to <see cref="BytesConsumed"/>.</summary>
    internal readonly ReadOnlySpan<byte> GetConsumedSince(long start)
    {
        long bufferStart = _cursor?.AbsoluteStart ?? 0;
        if (start >= bufferStart)
        {
            int offset = (int)(start - bufferStart);
            return _buffer.Slice(offset, _consumed - offset);
        }

        // A sequence reader has moved on to another buffer since: copy from the segments.
        return _cursor!.Sequence.Slice(start, bufferStart + _consumed - start).ToArray();
    }
    internal readonly ElementFrame? TokenFrame => _tokenFrame;

    /// <summary>Resolves a namespace prefix in the scope of the current token (null when undeclared).</summary>
    public readonly string? LookupNamespace(string prefix) =>
        ElementFrame.ResolvePrefix(_tokenFrame, Utf8Util.GetBytes(prefix ?? throw new ArgumentNullException(nameof(prefix))));

    /// <summary>Namespace declarations inherited by the current element from its ancestors.</summary>
    internal readonly List<KeyValuePairOfStrings> GetInheritedNamespaces()
    {
        List<KeyValuePairOfStrings> inherited = ElementFrame.GetInScopeNamespaces(_tokenFrame?.Parent);
        _names.ChargeInheritedNamespaces(inherited, _documentBase + BytesConsumed);
        return inherited;
    }
}
