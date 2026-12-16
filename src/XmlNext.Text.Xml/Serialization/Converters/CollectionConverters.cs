using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using XmlNext.Text.Xml.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;

namespace XmlNext.Text.Xml.Serialization.Converters;

/// <summary>Operations the object converter needs for [XmlArrayItem] mappings and inline ([XmlElement]) collections.</summary>
internal interface IXmlCollectionConverter
{
    /// <summary>The .NET item type.</summary>
    Type ElementType { get; }

    /// <summary>Returns a copy of the converter that uses the given item elements.</summary>
    XmlConverter WithItemMapping(XmlItemMapping mapping);

    /// <summary>Creates a buffer that accumulates items for an inline collection.</summary>
    object CreateBuffer();

    /// <summary>Adds an item to a buffer.</summary>
    void AddItem(object buffer, object? item);

    /// <summary>Converts a buffer into the collection instance.</summary>
    object? CompleteBuffer(object buffer);

    /// <summary>Enumerates the items of a collection instance.</summary>
    System.Collections.IEnumerable EnumerateItems(object collection);

    /// <summary>
    /// Adds the items of <paramref name="items"/> (a collection read by this converter) to <paramref name="existing"/>;
    /// false when it cannot grow (an array, a read-only collection).
    /// </summary>
    bool TryAppend(object existing, object items);
}

/// <summary>Shared logic for element-per-item collections.</summary>
internal abstract class XmlCollectionConverterBase<TCollection, TElement> : XmlConverter<TCollection>, IXmlCollectionConverter
{
    private readonly XmlItemMapping? _mapping;
    private XmlConverter<TElement>? _elementConverter;
    private List<XmlElementChoice>? _defaultChoices;

    protected XmlCollectionConverterBase(XmlItemMapping? mapping)
    {
        _mapping = mapping;
    }

    internal override XmlTypeInfoKind ConverterKind => XmlTypeInfoKind.Enumerable;

    public Type ElementType => typeof(TElement);

    protected XmlConverter<TElement> GetElementConverter(XmlSerializerOptions options) =>
        _elementConverter ??= CreateElementConverter(options);

    /// <summary>The converter of one item (by default the one <paramref name="options"/> resolves for <typeparamref name="TElement"/>).</summary>
    protected virtual XmlConverter<TElement> CreateElementConverter(XmlSerializerOptions options) =>
        (XmlConverter<TElement>)options.GetConverterInternal(typeof(TElement));

    /// <summary>The default item element name: the item type's XML type name.</summary>
    protected virtual string GetDefaultItemName(XmlSerializerOptions options) => options.GetTypeInfoInternal(typeof(TElement)).TypeName;

    private List<XmlElementChoice> GetChoices(XmlSerializerOptions options) =>
        _mapping?.Choices ?? (_defaultChoices ??= new List<XmlElementChoice>
        {
            new XmlElementChoice(GetDefaultItemName(options), null, typeof(TElement), null, isNullable: true),
        });

    protected abstract XmlCollectionConverterBase<TCollection, TElement> CloneWithMapping(XmlItemMapping mapping);

    protected abstract TCollection CreateCollection(List<TElement?> items);

    protected abstract IEnumerable<TElement> Enumerate(TCollection collection);

    public XmlConverter WithItemMapping(XmlItemMapping mapping) => CloneWithMapping(mapping);

    private static bool IsDefaultChoice(XmlElementChoice choice) =>
        choice.Type == typeof(TElement) && choice.DataType is null && choice.CustomConverter is null && choice.NestedItems is null;

    public override TCollection? Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options)
    {
        // XmlReferenceHandler.Preserve: z:Ref = the collection read earlier; z:Id is registered once the collection exists.
        string? referenceId = null;
        if (!typeof(TCollection).IsValueType && TryReadReference(ref reader, out object? referenced, out referenceId))
        {
            return CastReference<TCollection>(referenced!);
        }

        var items = new List<TElement?>();
        List<XmlElementChoice> choices = GetChoices(options);
        string wrapperNamespace = reader.GetNamespaceUri();
        while (reader.Read())
        {
            switch (reader.TokenType)
            {
                case XmlTokenType.StartElement:
                    string itemLocalName = reader.GetLocalName();
                    XmlElementChoice? choice = XmlItemMapping.Find(choices, reader.LocalName, reader.GetNamespaceUri(), wrapperNamespace, options.IgnoreNamespacesOnRead);
                    if (choice is null)
                    {
                        if (options.UnmappedMemberHandling == XmlUnmappedMemberHandling.Disallow)
                        {
                            throw new XmlException($"The element '{reader.GetName()}' is not an expected item of the collection type '{typeof(TCollection)}'.");
                        }

                        UnmappedNodes.SkipElement(ref reader, options, typeof(TCollection));
                        break;
                    }

                    try
                    {
                        if (IsDefaultChoice(choice))
                        {
                            items.Add(GetElementConverter(options).ReadCore(ref reader, typeof(TElement), options));
                        }
                        else
                        {
                            object? value = choice.GetConverter(options).ReadAsObject(ref reader, choice.Type, options);
                            items.Add(value is null ? default : (TElement)value);
                        }
                    }
                    catch (Exception ex) when (XmlSerializer.IsWrappable(ex))
                    {
                        throw XmlSerializer.WrapException(ex, choice.Type, $"{itemLocalName}[{items.Count}]");
                    }

                    break;
                case XmlTokenType.Text:
                case XmlTokenType.CData:
                    if (options.UnmappedMemberHandling == XmlUnmappedMemberHandling.Disallow)
                    {
                        throw new XmlException($"Unexpected text content in the collection of type '{typeof(TCollection)}'.");
                    }

                    if (options.OnUnmappedNode is not null && !XmlCharacters.IsAllWhitespace(reader.ValueSpan))
                    {
                        UnmappedNodes.Report(ref reader, options, XmlUnmappedNodeType.Text, typeof(TCollection));
                    }

                    break;
                case XmlTokenType.EndElement:
                    TCollection result = CreateCollection(items);
                    if (referenceId is not null && result is not null)
                    {
                        RegisterReference(ref reader, referenceId, result);
                    }

                    return result;
            }
        }

        throw new XmlException("Unexpected end of data while reading a collection.");
    }

    // ------------------------------------------------------------------ streaming read (resumable)

    /// <summary>
    /// Reads a collection whose element is not completely buffered, like <see cref="Read"/>, stopping at the last complete
    /// token when the input ends. Complete items are read by the normal code; an incomplete item continues resumably when
    /// its converter allows it, and is otherwise read once complete. Nil and <c>z:Ref</c> elements are not started.
    /// </summary>
    internal override bool TryReadAsObject(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options, XmlReadStack state, out object? value)
    {
        XmlReadFrame frame = state.Push();
        value = null;
        if (!frame.Started)
        {
            if (reader.IsNil() || (!typeof(TCollection).IsValueType && IsReferenceElement(ref reader)))
            {
                state.Pop();
                return false;
            }

            frame.Started = true;
            if (!typeof(TCollection).IsValueType && reader.ReferenceResolver is not null &&
                reader.TryGetAttribute("Id"u8, XmlReferenceHandler.NamespaceUtf8, out string? id))
            {
                frame.ReferenceId = id.Trim();
            }

            frame.Scratch = new List<TElement?>();
            frame.Namespace = reader.GetNamespaceUri();
        }

        var items = (List<TElement?>)frame.Scratch!;
        if (!TryReadItems(ref reader, options, state, frame, items))
        {
            state.Suspend();
            return false;
        }

        TCollection result = CreateCollection(items);
        if (frame.ReferenceId is not null && result is not null)
        {
            RegisterReference(ref reader, frame.ReferenceId, result);
        }

        state.Pop();
        value = result;
        return true;
    }

    /// <summary>
    /// Reads the items of a run of complete tokens (<see cref="Utf8XmlReader.TryEnterCompleteRun"/>) as <see cref="Read"/> reads
    /// them; true when the collection's end element was reached (left on it), false when the run ended between items.
    /// </summary>
    private bool ReadRun(ref Utf8XmlReader reader, XmlSerializerOptions options, XmlReadFrame frame, List<TElement?> items, List<XmlElementChoice> choices)
    {
        while (!reader.IsAtEndOfRun && reader.Read())
        {
            switch (reader.TokenType)
            {
                case XmlTokenType.StartElement:
                    XmlElementChoice? choice = XmlItemMapping.Find(choices, reader.LocalName, reader.GetNamespaceUri(), frame.Namespace!, options.IgnoreNamespacesOnRead);
                    if (choice is null)
                    {
                        if (options.UnmappedMemberHandling == XmlUnmappedMemberHandling.Disallow)
                        {
                            throw new XmlException($"The element '{reader.GetName()}' is not an expected item of the collection type '{typeof(TCollection)}'.");
                        }

                        UnmappedNodes.SkipElement(ref reader, options, typeof(TCollection));
                        break;
                    }

                    string itemLocalName = reader.GetLocalName();
                    try
                    {
                        if (IsDefaultChoice(choice))
                        {
                            items.Add(GetElementConverter(options).ReadCore(ref reader, typeof(TElement), options));
                        }
                        else
                        {
                            object? item = choice.GetConverter(options).ReadAsObject(ref reader, choice.Type, options);
                            items.Add(item is null ? default : (TElement)item);
                        }
                    }
                    catch (Exception ex) when (XmlSerializer.IsWrappable(ex))
                    {
                        // The reader is on the token where reading stopped.
                        throw XmlSerializer.AttachLineInfo(XmlSerializer.WrapException(ex, choice.Type, $"{itemLocalName}[{items.Count}]"), ref reader);
                    }

                    break;
                case XmlTokenType.Text:
                case XmlTokenType.CData:
                    if (options.UnmappedMemberHandling == XmlUnmappedMemberHandling.Disallow)
                    {
                        throw new XmlException($"Unexpected text content in the collection of type '{typeof(TCollection)}'.");
                    }

                    if (options.OnUnmappedNode is not null && !XmlCharacters.IsAllWhitespace(reader.ValueSpan))
                    {
                        UnmappedNodes.Report(ref reader, options, XmlUnmappedNodeType.Text, typeof(TCollection));
                    }

                    break;
                case XmlTokenType.EndElement:
                    return true; // the items' end elements are read by their converters: this is the collection's
            }
        }

        return false;
    }

    /// <summary>
    /// Reads items in an optimistic run (<see cref="Utf8XmlReader.TryEnterOptimisticRun"/>) as <see cref="ReadRun"/> does. An
    /// item (or token) that runs out of data is rolled back to the checkpoint before it and the run stops there; the caller
    /// continues with the per-item path, which also reports real errors (the rolled-back item is read again).
    /// </summary>
    private bool ReadOptimisticRun(ref Utf8XmlReader reader, XmlSerializerOptions options, XmlReadFrame frame, List<TElement?> items, List<XmlElementChoice> choices)
    {
        bool limited = false;
        while (!reader.IsAtEndOfRun)
        {
            Utf8XmlReader.Checkpoint checkpoint = reader.GetCheckpoint();
            int count = items.Count;
            reader.RunHitEnd = false;
            try
            {
                if (!reader.Read())
                {
                    if (reader.RunHitEnd)
                    {
                        RollBack(ref reader, checkpoint, items, count, exception: false);
                    }

                    return false;
                }

                switch (reader.TokenType)
                {
                    case XmlTokenType.StartElement:
                        if (!limited)
                        {
                            reader.LimitRunToLastEndTag();
                            limited = true;
                        }

                        XmlElementChoice? choice = XmlItemMapping.Find(choices, reader.LocalName, reader.GetNamespaceUri(), frame.Namespace!, options.IgnoreNamespacesOnRead);
                        if (choice is null)
                        {
                            if (options.UnmappedMemberHandling == XmlUnmappedMemberHandling.Disallow)
                            {
                                RollBack(ref reader, checkpoint, items, count, exception: false); // the per-item path reports it
                                return false;
                            }

                            reader.Skip();
                        }
                        else if (IsDefaultChoice(choice))
                        {
                            items.Add(GetElementConverter(options).ReadCore(ref reader, typeof(TElement), options));
                        }
                        else
                        {
                            object? item = choice.GetConverter(options).ReadAsObject(ref reader, choice.Type, options);
                            items.Add(item is null ? default : (TElement)item);
                        }

                        break;
                    case XmlTokenType.Text:
                    case XmlTokenType.CData:
                        if (options.UnmappedMemberHandling == XmlUnmappedMemberHandling.Disallow)
                        {
                            RollBack(ref reader, checkpoint, items, count, exception: false);
                            return false;
                        }

                        break;
                    case XmlTokenType.EndElement:
                        return true;
                }
            }
            catch (Exception ex) when (XmlSerializer.IsWrappable(ex))
            {
                RollBack(ref reader, checkpoint, items, count, exception: true);
                return false;
            }

            if (reader.RunHitEnd)
            {
                RollBack(ref reader, checkpoint, items, count, exception: false); // the item was read past the data
                return false;
            }
        }

        return false;
    }

    private static void RollBack(ref Utf8XmlReader reader, in Utf8XmlReader.Checkpoint checkpoint, List<TElement?> items, int count, bool exception)
    {
        XmlStreamingCounters.Add(ref XmlStreamingCounters.Rollbacks, 1);
        if (exception)
        {
            XmlStreamingCounters.Add(ref XmlStreamingCounters.RollbackExceptions, 1);
        }

        reader.Restore(checkpoint);
        if (items.Count > count)
        {
            items.RemoveRange(count, items.Count - count);
        }
    }

    /// <summary>The items from where the collection stopped, up to its end element; false when the input ended first.</summary>
    private bool TryReadItems(ref Utf8XmlReader reader, XmlSerializerOptions options, XmlReadStack state, XmlReadFrame frame, List<TElement?> items)
    {
        if (frame.ChildConverter is not null)
        {
            // Continue the item that stopped.
            try
            {
                if (!frame.ChildConverter.TryReadAsObject(ref reader, frame.ChildType!, options, state, out object? item))
                {
                    return false;
                }

                items.Add(item is null ? default : (TElement)item);
            }
            catch (Exception ex) when (XmlSerializer.IsWrappable(ex))
            {
                throw XmlSerializer.WrapException(ex, frame.ChildType!, frame.ChildSegment!);
            }

            frame.ClearChild();
        }

        List<XmlElementChoice> choices = GetChoices(options);

        // The complete items ahead are read as complete data, one after another, rather than asking for each item whether
        // it is complete (incremental scan: one look at the buffer per pass).
        // (Not with OnUnmappedNode: a rolled-back run would report its skipped nodes twice.)
        if (XmlStreamingCounters.UseOptimisticRuns && reader.ReferenceResolver is null && options.OnUnmappedNode is null)
        {
            if (reader.TryEnterOptimisticRun(out XmlElementScope optimistic))
            {
                bool ended = ReadOptimisticRun(ref reader, options, frame, items, choices);
                reader.ExitCompleteElement(optimistic);
                if (ended)
                {
                    return true;
                }
            }
        }
        else if (reader.TryEnterCompleteRun(out XmlElementScope run))
        {
            bool ended = ReadRun(ref reader, options, frame, items, choices);
            reader.ExitCompleteElement(run);
            if (ended)
            {
                return true; // the collection's end element was in the run
            }
        }

        while (true)
        {
            Utf8XmlReader.Checkpoint checkpoint = reader.GetCheckpoint();
            if (!reader.Read())
            {
                return false;
            }

            switch (reader.TokenType)
            {
                case XmlTokenType.StartElement:
                    XmlElementChoice? choice = XmlItemMapping.Find(choices, reader.LocalName, reader.GetNamespaceUri(), frame.Namespace!, options.IgnoreNamespacesOnRead);
                    if (choice is null)
                    {
                        if (options.UnmappedMemberHandling == XmlUnmappedMemberHandling.Disallow)
                        {
                            throw new XmlException($"The element '{reader.GetName()}' is not an expected item of the collection type '{typeof(TCollection)}'.");
                        }

                        XmlUnmappedNode? skipped = options.OnUnmappedNode is null ? null : UnmappedNodes.Capture(ref reader, XmlUnmappedNodeType.Element, typeof(TCollection));
                        if (!reader.TrySkip())
                        {
                            reader.Restore(checkpoint); // reported once the element is skipped
                            return false;
                        }

                        if (skipped is { } skippedNode)
                        {
                            options.OnUnmappedNode!(skippedNode);
                        }

                        break;
                    }

                    if (reader.TryEnterCompleteElement(out XmlElementScope scope))
                    {
                        string itemLocalName = reader.GetLocalName();
                        try
                        {
                            if (IsDefaultChoice(choice))
                            {
                                items.Add(GetElementConverter(options).ReadCore(ref reader, typeof(TElement), options));
                            }
                            else
                            {
                                object? item = choice.GetConverter(options).ReadAsObject(ref reader, choice.Type, options);
                                items.Add(item is null ? default : (TElement)item);
                            }
                        }
                        catch (Exception ex) when (XmlSerializer.IsWrappable(ex))
                        {
                            // The reader is on the token where reading stopped.
                            throw XmlSerializer.AttachLineInfo(XmlSerializer.WrapException(ex, choice.Type, $"{itemLocalName}[{items.Count}]"), ref reader);
                        }

                        reader.ExitCompleteElement(scope);
                        break;
                    }

                    // An incomplete item: continue it part-way when its converter allows it, otherwise wait until it is complete.
                    XmlConverter converter = IsDefaultChoice(choice) ? GetElementConverter(options) : choice.GetConverter(options);
                    if (converter.CanSuspendFor(options))
                    {
                        string segment = $"{reader.GetLocalName()}[{items.Count}]";
                        frame.ChildConverter = converter;
                        frame.ChildType = choice.Type;
                        frame.ChildSegment = segment;
                        try
                        {
                            if (converter.TryReadAsObject(ref reader, choice.Type, options, state, out object? item))
                            {
                                items.Add(item is null ? default : (TElement)item);
                                frame.ClearChild();
                                break;
                            }
                        }
                        catch (Exception ex) when (XmlSerializer.IsWrappable(ex))
                        {
                            throw XmlSerializer.WrapException(ex, choice.Type, segment);
                        }

                        if (state.ChildSuspended)
                        {
                            return false;
                        }

                        frame.ClearChild();
                    }

                    reader.Restore(checkpoint);
                    return false;

                case XmlTokenType.Text:
                case XmlTokenType.CData:
                    if (options.UnmappedMemberHandling == XmlUnmappedMemberHandling.Disallow)
                    {
                        throw new XmlException($"Unexpected text content in the collection of type '{typeof(TCollection)}'.");
                    }

                    if (options.OnUnmappedNode is not null && !XmlCharacters.IsAllWhitespace(reader.ValueSpan))
                    {
                        UnmappedNodes.Report(ref reader, options, XmlUnmappedNodeType.Text, typeof(TCollection));
                    }

                    break;

                case XmlTokenType.EndElement:
                    return true;
            }
        }
    }

    public override void Write(Utf8XmlWriter writer, TCollection value, XmlSerializerOptions options)
    {
        if (typeof(TCollection).IsValueType || writer.ReferenceResolver is null)
        {
            WriteItems(writer, value, options);
            return;
        }

        // XmlReferenceHandler: z:Ref for a collection written before (Preserve), nil for a cycle (IgnoreCycles).
        if (BeginReferenceWrite(writer, value!, out bool pushed))
        {
            return;
        }

        try
        {
            WriteItems(writer, value, options);
        }
        finally
        {
            EndReferenceWrite(writer, value!, pushed);
        }
    }

    private void WriteItems(Utf8XmlWriter writer, TCollection value, XmlSerializerOptions options)
    {
        List<XmlElementChoice> choices = GetChoices(options);
        foreach (TElement item in Enumerate(value))
        {
            // A single choice needs no runtime-type selection (and avoids boxing value-type items).
            XmlElementChoice choice = SelectChoice(choices, item);
            if (item is null)
            {
                if (choice.IsNullable)
                {
                    WriteStartElement(writer, choice.EncodedName, choice.Namespace);
                    WriteNil(writer);
                    writer.WriteEndElement();
                }

                continue;
            }

            WriteStartElement(writer, choice.EncodedName, choice.Namespace);
            if (IsDefaultChoice(choice))
            {
                GetElementConverter(options).WriteCore(writer, item, options);
            }
            else
            {
                choice.GetConverter(options).WriteAsObject(writer, item, options);
            }

            writer.WriteEndElement();
        }
    }

    // ------------------------------------------------------------------ streaming write (resumable)

    internal override bool CanSuspend => true;

    /// <summary>Writes the items like <see cref="Write"/>, stopping between items when the state asks for a flush.</summary>
    internal override bool TryWriteAsObject(Utf8XmlWriter writer, object? value, XmlSerializerOptions options, XmlWriteStack state)
    {
        XmlWriteFrame frame = state.Push();
        if (!frame.Started)
        {
            CheckDepth(writer, options);
            frame.Started = true;
            frame.Value = value;

            // XmlReferenceHandler: z:Ref for a collection written before (Preserve), nil for a cycle (IgnoreCycles).
            if (!typeof(TCollection).IsValueType && writer.ReferenceResolver is not null)
            {
                if (BeginReferenceWrite(writer, value!, out bool pushed))
                {
                    state.Pop();
                    return true;
                }

                frame.Pushed = pushed;
            }

            frame.Enumerator = BeginWriteItems((TCollection)value!, state, frame);
        }

        if (!frame.ItemsDone)
        {
            if (!TryWriteItems(writer, options, state, frame))
            {
                state.Suspend();
                return false;
            }

            frame.ItemsDone = true;
        }

        if (!TryEndWriteItems(state, frame))
        {
            state.Suspend(); // waiting for an asynchronous source to be disposed
            return false;
        }

        frame.ClearItems();
        if (frame.Pushed)
        {
            EndReferenceWrite(writer, frame.Value!, pushed: true);
        }

        state.Pop();
        return true;
    }

    private bool TryWriteItems(Utf8XmlWriter writer, XmlSerializerOptions options, XmlWriteStack state, XmlWriteFrame frame)
    {
        if (frame.ChildOpen)
        {
            // Continue the item that stopped.
            if (!frame.ChildConverter!.TryWriteAsObject(writer, frame.ChildValue, options, state))
            {
                return false;
            }

            writer.WriteEndElement();
            frame.ClearChild();
        }

        List<XmlElementChoice> choices = GetChoices(options);
        while (true)
        {
            if (state.ShouldFlush)
            {
                return false;
            }

            NextItem next = MoveNextItem(state, frame, out TElement item);
            if (next == NextItem.End)
            {
                return true;
            }

            if (next == NextItem.Pending)
            {
                return false; // the source has not produced the item yet: the caller awaits it (state.PendingTask)
            }

            XmlElementChoice choice = SelectChoice(choices, item);
            if (item is null)
            {
                if (choice.IsNullable)
                {
                    WriteStartElement(writer, choice.EncodedName, choice.Namespace);
                    WriteNil(writer);
                    writer.WriteEndElement();
                }

                continue;
            }

            WriteStartElement(writer, choice.EncodedName, choice.Namespace);
            bool isDefault = IsDefaultChoice(choice);
            XmlConverter converter = isDefault ? GetElementConverter(options) : choice.GetConverter(options);
            if (!converter.CanSuspendFor(options))
            {
                if (isDefault)
                {
                    GetElementConverter(options).WriteCore(writer, item, options); // typed: no boxing
                }
                else
                {
                    converter.WriteAsObject(writer, item, options);
                }
            }
            else
            {
                frame.ChildOpen = true;
                frame.ChildValue = item;
                frame.ChildConverter = converter;
                if (!converter.TryWriteAsObject(writer, item, options, state))
                {
                    return false;
                }

                frame.ClearChild();
            }

            writer.WriteEndElement();
        }
    }

    /// <summary>The outcome of <see cref="MoveNextItem"/>.</summary>
    protected enum NextItem : byte
    {
        Item,
        End,
        Pending,
    }

    /// <summary>Starts writing the items of a streaming write: the enumerator (or null when the converter keeps its own source in the frame).</summary>
    protected virtual System.Collections.IEnumerator? BeginWriteItems(TCollection value, XmlWriteStack state, XmlWriteFrame frame) =>
        Enumerate(value).GetEnumerator();

    /// <summary>The next item of a streaming write.</summary>
    protected virtual NextItem MoveNextItem(XmlWriteStack state, XmlWriteFrame frame, out TElement item)
    {
        var items = (IEnumerator<TElement>)frame.Enumerator!;
        if (items.MoveNext())
        {
            item = items.Current;
            return NextItem.Item;
        }

        item = default!;
        return NextItem.End;
    }

    /// <summary>Finishes the items of a streaming write; false while waiting (<see cref="XmlWriteStack.PendingTask"/>).</summary>
    protected virtual bool TryEndWriteItems(XmlWriteStack state, XmlWriteFrame frame) => true;

    public object CreateBuffer() => new List<TElement?>();

    public void AddItem(object buffer, object? item) => ((List<TElement?>)buffer).Add(item is null ? default : (TElement)item);

    public object? CompleteBuffer(object buffer) => CreateCollection((List<TElement?>)buffer);

    public System.Collections.IEnumerable EnumerateItems(object collection) => Enumerate((TCollection)collection);

    /// <summary>
    /// The element for an item. A single choice is used as it is, but the items of non-generic collections are objects, so
    /// one that the choice cannot hold is reported, as System.Xml's XmlSerializer reports an unexpected type.
    /// </summary>
    private static XmlElementChoice SelectChoice(List<XmlElementChoice> choices, TElement item)
    {
        if (choices.Count != 1)
        {
            return XmlItemMapping.Select(choices, item);
        }

        XmlElementChoice only = choices[0];
        if (typeof(TElement) == typeof(object) && item is not null && !only.Type.IsInstanceOfType(item))
        {
            throw new InvalidOperationException($"The type {item.GetType()} was not expected: the items of this collection are written as '{only.Name}' ({only.Type}). Add [XmlArrayItem] or [XmlElement] for the type.");
        }

        return only;
    }

    public virtual bool TryAppend(object existing, object items)
    {
        // The items may come from this converter or be captured content (a List<T> or T[] of the same item type).
        if (existing is not ICollection<TElement> collection || collection.IsReadOnly || items is not IEnumerable<TElement> source)
        {
            return false;
        }

        foreach (TElement item in source)
        {
            collection.Add(item);
        }

        return true;
    }
}

/// <summary>
/// Converts arrays and generic collections (<c>List&lt;T&gt;</c>, <c>IEnumerable&lt;T&gt;</c>, <c>HashSet&lt;T&gt;</c>, ...).
/// </summary>
internal sealed class EnumerableConverter<[DynamicallyAccessedMembers(EnumerableConverter.CollectionMembers)] TCollection, TElement>
    : XmlCollectionConverterBase<TCollection, TElement>
{
    // Built on first read: serialization alone never needs it (startup). Races are harmless.
    private Func<List<TElement?>, TCollection>? _factory;

    public EnumerableConverter() : base(null)
    {
    }

    private EnumerableConverter(XmlItemMapping mapping, Func<List<TElement?>, TCollection>? factory) : base(mapping)
    {
        _factory = factory;
    }

    protected override XmlCollectionConverterBase<TCollection, TElement> CloneWithMapping(XmlItemMapping mapping) =>
        new EnumerableConverter<TCollection, TElement>(mapping, _factory);

    protected override TCollection CreateCollection(List<TElement?> items) => (_factory ??= BuildFactory())(items);

    // default(ImmutableArray<T>) has no items. Only a struct can be one, and the check is in a method of its own, so
    // System.Collections.Immutable is not loaded for other collections.
    protected override IEnumerable<TElement> Enumerate(TCollection collection) =>
        typeof(TCollection).IsValueType && IsDefaultImmutableArray(collection) ? Array.Empty<TElement>() : (IEnumerable<TElement>)collection!;

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static bool IsDefaultImmutableArray(TCollection collection) => collection is ImmutableArray<TElement> { IsDefault: true };

    // Lambdas use typeof(TCollection) rather than a captured Type, so the trim analysis sees the annotation.
    private static Func<List<TElement?>, TCollection> BuildFactory()
    {
        Type type = typeof(TCollection);

        if (type.IsArray)
        {
            return list => (TCollection)(object)list.ToArray();
        }

        // None of the known types below is assigned a List or a HashSet, so these come first.
        if (type.IsAssignableFrom(typeof(List<TElement>)))
        {
            return list => (TCollection)(object)list;
        }

        if (type.IsAssignableFrom(typeof(HashSet<TElement>)))
        {
            return list => (TCollection)(object)new HashSet<TElement?>(list);
        }

        // Types without a usable constructor or Add method: matched exactly, so creating them needs no reflection (AOT).
        // The namespace first, so System.Collections.Immutable is only loaded for its own types.
        if (type.Namespace is "System.Collections.Immutable" or "System.Collections.Concurrent" or "System.Collections.ObjectModel" or "System.Collections.Frozen" &&
            KnownFactory() is { } known)
        {
            return known;
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Stack<>))
        {
            return list =>
            {
                list.Reverse(); // a stack enumerates top-first
                return (TCollection)(object)new Stack<TElement?>(list);
            };
        }

        if (type.IsInterface || type.IsAbstract)
        {
            return _ => throw new NotSupportedException($"The collection type '{typeof(TCollection)}' is abstract or an interface that cannot be instantiated.");
        }

        ConstructorInfo? parameterless = typeof(TCollection).GetConstructor(Type.EmptyTypes);
        if (parameterless is not null && typeof(ICollection<TElement>).IsAssignableFrom(type))
        {
            return list =>
            {
                var collection = (ICollection<TElement?>)Activator.CreateInstance(typeof(TCollection))!;
                foreach (TElement? item in list)
                {
                    collection.Add(item);
                }

                return (TCollection)collection;
            };
        }

        ConstructorInfo? fromEnumerable = typeof(TCollection).GetConstructor(new[] { typeof(IEnumerable<TElement>) });
        if (fromEnumerable is not null)
        {
            return list => (TCollection)fromEnumerable.Invoke(new object[] { list });
        }

        MethodInfo? add = typeof(TCollection).GetMethod("Add", new[] { typeof(TElement) });
        if (parameterless is not null && add is not null)
        {
            return list =>
            {
                object collection = Activator.CreateInstance(typeof(TCollection))!;
                foreach (TElement? item in list)
                {
                    add.Invoke(collection, new object?[] { item });
                }

                return (TCollection)collection;
            };
        }

        return _ => throw new NotSupportedException($"The collection type '{typeof(TCollection)}' is not supported for deserialization.");
    }

    /// <summary>
    /// Immutable collections (System.Collections.Immutable, as System.Text.Json supports them), stacks (items are written
    /// top first, so they are pushed in reverse to round-trip) and read-only wrappers.
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static Func<List<TElement?>, TCollection>? KnownFactory()
    {
        Type type = typeof(TCollection);
        if (type == typeof(ImmutableArray<TElement>))
        {
            return list => (TCollection)(object)ImmutableArray.CreateRange(list);
        }

        if (type == typeof(ImmutableList<TElement>) || type == typeof(IImmutableList<TElement>))
        {
            return list => (TCollection)(object)ImmutableList.CreateRange(list)!;
        }

        if (type == typeof(ImmutableHashSet<TElement>) || type == typeof(IImmutableSet<TElement>))
        {
            return list => (TCollection)(object)ImmutableHashSet.CreateRange(list)!;
        }

        if (type == typeof(ImmutableSortedSet<TElement>))
        {
            return list => (TCollection)(object)ImmutableSortedSet.CreateRange(list)!;
        }

        if (type == typeof(ImmutableQueue<TElement>) || type == typeof(IImmutableQueue<TElement>))
        {
            return list => (TCollection)(object)ImmutableQueue.CreateRange(list)!;
        }

        if (type == typeof(ImmutableStack<TElement>) || type == typeof(IImmutableStack<TElement>))
        {
            return list =>
            {
                list.Reverse();
                return (TCollection)(object)ImmutableStack.CreateRange(list)!;
            };
        }

        if (type == typeof(ConcurrentStack<TElement>))
        {
            return list =>
            {
                list.Reverse();
                return (TCollection)(object)new ConcurrentStack<TElement?>(list);
            };
        }

        if (type == typeof(ConcurrentQueue<TElement>))
        {
            return list => (TCollection)(object)new ConcurrentQueue<TElement?>(list);
        }

        if (type == typeof(ReadOnlyCollection<TElement>))
        {
            return list => (TCollection)(object)new ReadOnlyCollection<TElement?>(list);
        }

        if (type == typeof(FrozenSet<TElement>))
        {
            return list => (TCollection)(object)list.ToFrozenSet()!; // not supported by System.Text.Json; built from the items
        }

        return null;
    }
}

/// <summary>
/// Converts <see cref="Memory{T}"/> as an array of <typeparamref name="TElement"/> (as System.Text.Json does); a
/// <c>Memory&lt;byte&gt;</c> is base64, as <c>byte[]</c> (<see cref="ByteMemoryConverter"/>).
/// </summary>
internal sealed class MemoryConverter<TElement> : XmlCollectionConverterBase<Memory<TElement>, TElement>
{
    public MemoryConverter() : base(null)
    {
    }

    private MemoryConverter(XmlItemMapping mapping) : base(mapping)
    {
    }

    protected override XmlCollectionConverterBase<Memory<TElement>, TElement> CloneWithMapping(XmlItemMapping mapping) => new MemoryConverter<TElement>(mapping);

    protected override Memory<TElement> CreateCollection(List<TElement?> items) => new Memory<TElement>(items.ToArray()!);

    protected override IEnumerable<TElement> Enumerate(Memory<TElement> collection) => collection.ToArray();
}

/// <summary>Converts <see cref="ReadOnlyMemory{T}"/> as an array of <typeparamref name="TElement"/> (see <see cref="MemoryConverter{TElement}"/>).</summary>
internal sealed class ReadOnlyMemoryConverter<TElement> : XmlCollectionConverterBase<ReadOnlyMemory<TElement>, TElement>
{
    public ReadOnlyMemoryConverter() : base(null)
    {
    }

    private ReadOnlyMemoryConverter(XmlItemMapping mapping) : base(mapping)
    {
    }

    protected override XmlCollectionConverterBase<ReadOnlyMemory<TElement>, TElement> CloneWithMapping(XmlItemMapping mapping) => new ReadOnlyMemoryConverter<TElement>(mapping);

    protected override ReadOnlyMemory<TElement> CreateCollection(List<TElement?> items) => new ReadOnlyMemory<TElement>(items.ToArray()!);

    protected override IEnumerable<TElement> Enumerate(ReadOnlyMemory<TElement> collection) => collection.ToArray();
}

/// <summary>Shared constants of <see cref="EnumerableConverter{TCollection, TElement}"/>.</summary>
internal static class EnumerableConverter
{
    /// <summary>
    /// What creating a collection may use: a parameterless constructor, a constructor taking the items, or an Add method.
    /// Statically instantiating the converter (as generated code does) keeps exactly these members.
    /// </summary>
    public const DynamicallyAccessedMemberTypes CollectionMembers =
        DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicMethods;
}

/// <summary>Converts <see cref="KeyValuePair{TKey, TValue}"/> as <c>&lt;Key&gt;...&lt;/Key&gt;&lt;Value&gt;...&lt;/Value&gt;</c>.</summary>
internal sealed class KeyValuePairConverter<TKey, TValue> : XmlConverter<KeyValuePair<TKey, TValue>>
{
    private static readonly XmlEncodedName s_key = XmlEncodedName.Create("Key");
    private static readonly XmlEncodedName s_value = XmlEncodedName.Create("Value");

    public override KeyValuePair<TKey, TValue> Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options)
    {
        var keyConverter = (XmlConverter<TKey>)options.GetConverterInternal(typeof(TKey));
        var valueConverter = (XmlConverter<TValue>)options.GetConverterInternal(typeof(TValue));
        TKey? key = default;
        TValue? value = default;
        bool hasKey = false;
        while (reader.Read())
        {
            switch (reader.TokenType)
            {
                case XmlTokenType.StartElement:
                    if (reader.LocalNameEquals(s_key.EncodedUtf8Bytes))
                    {
                        key = keyConverter.ReadCore(ref reader, typeof(TKey), options);
                        hasKey = true;
                    }
                    else if (reader.LocalNameEquals(s_value.EncodedUtf8Bytes))
                    {
                        value = valueConverter.ReadCore(ref reader, typeof(TValue), options);
                    }
                    else
                    {
                        reader.Skip();
                    }

                    break;
                case XmlTokenType.EndElement:
                    if (!hasKey)
                    {
                        throw new XmlException("A key/value pair is missing its 'Key' element.");
                    }

                    return new KeyValuePair<TKey, TValue>(key!, value!);
            }
        }

        throw new XmlException("Unexpected end of data while reading a key/value pair.");
    }

    public override void Write(Utf8XmlWriter writer, KeyValuePair<TKey, TValue> value, XmlSerializerOptions options)
    {
        var keyConverter = (XmlConverter<TKey>)options.GetConverterInternal(typeof(TKey));
        var valueConverter = (XmlConverter<TValue>)options.GetConverterInternal(typeof(TValue));

        writer.WriteStartElement(s_key, null);
        keyConverter.WriteCore(writer, value.Key, options);
        writer.WriteEndElement();

        writer.WriteStartElement(s_value, null);
        if (value.Value is null && !valueConverter.HandleNull)
        {
            WriteNil(writer);
        }
        else
        {
            valueConverter.WriteCore(writer, value.Value!, options);
        }

        writer.WriteEndElement();
    }
}

/// <summary>
/// Converts dictionaries as <c>&lt;Item&gt;&lt;Key&gt;k&lt;/Key&gt;&lt;Value&gt;v&lt;/Value&gt;&lt;/Item&gt;</c> entries
/// (keys of any type are supported because keys are elements, not names).
/// </summary>
internal sealed class DictionaryConverter<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TDictionary, TKey, TValue>
    : XmlCollectionConverterBase<TDictionary, KeyValuePair<TKey, TValue>>
    where TKey : notnull
{
    private readonly Func<IDictionary<TKey, TValue>> _create;
    private readonly Func<IDictionary<TKey, TValue>, TDictionary> _complete;

    public DictionaryConverter() : this(null)
    {
    }

    private DictionaryConverter(XmlItemMapping? mapping) : base(mapping)
    {
        Type type = typeof(TDictionary);
        if (type.IsAssignableFrom(typeof(Dictionary<TKey, TValue>)))
        {
            _create = () => new Dictionary<TKey, TValue>();
            _complete = d => (TDictionary)d;
        }
        else if (type == typeof(ImmutableDictionary<TKey, TValue>) || type == typeof(IImmutableDictionary<TKey, TValue>))
        {
            // Immutable and read-only dictionaries are built from a Dictionary (no reflection, so AOT-safe).
            _create = () => new Dictionary<TKey, TValue>();
            _complete = d => (TDictionary)(object)ImmutableDictionary.CreateRange(d);
        }
        else if (type == typeof(ImmutableSortedDictionary<TKey, TValue>))
        {
            _create = () => new Dictionary<TKey, TValue>();
            _complete = d => (TDictionary)(object)ImmutableSortedDictionary.CreateRange(d);
        }
        else if (type == typeof(FrozenDictionary<TKey, TValue>))
        {
            _create = () => new Dictionary<TKey, TValue>();
            _complete = d => (TDictionary)(object)d.ToFrozenDictionary();
        }
        else if (type == typeof(ReadOnlyDictionary<TKey, TValue>))
        {
            _create = () => new Dictionary<TKey, TValue>();
            _complete = d => (TDictionary)(object)new ReadOnlyDictionary<TKey, TValue>(d);
        }
        else if (!type.IsAbstract && !type.IsInterface && typeof(IDictionary<TKey, TValue>).IsAssignableFrom(type) &&
                 typeof(TDictionary).GetConstructor(Type.EmptyTypes) is not null)
        {
            _create = () => (IDictionary<TKey, TValue>)Activator.CreateInstance(typeof(TDictionary))!;
            _complete = d => (TDictionary)d;
        }
        else
        {
            ConstructorInfo? fromDictionary = typeof(TDictionary).GetConstructor(new[] { typeof(IDictionary<TKey, TValue>) });
            if (fromDictionary is not null)
            {
                _create = () => new Dictionary<TKey, TValue>();
                _complete = d => (TDictionary)fromDictionary.Invoke(new object[] { d });
            }
            else
            {
                _create = () => throw new NotSupportedException($"The dictionary type '{type}' is not supported for deserialization.");
                _complete = d => (TDictionary)d;
            }
        }
    }

    internal override XmlTypeInfoKind ConverterKind => XmlTypeInfoKind.Dictionary;

    protected override XmlCollectionConverterBase<TDictionary, KeyValuePair<TKey, TValue>> CloneWithMapping(XmlItemMapping mapping) =>
        new DictionaryConverter<TDictionary, TKey, TValue>(mapping);

    protected override string GetDefaultItemName(XmlSerializerOptions options) => "Item";

    protected override TDictionary CreateCollection(List<KeyValuePair<TKey, TValue>> items)
    {
        IDictionary<TKey, TValue> dictionary = _create();
        foreach (KeyValuePair<TKey, TValue> item in items)
        {
            dictionary[item.Key] = item.Value;
        }

        return _complete(dictionary);
    }

    protected override IEnumerable<KeyValuePair<TKey, TValue>> Enumerate(TDictionary collection)
    {
        if (collection is IEnumerable<KeyValuePair<TKey, TValue>> pairs)
        {
            return pairs;
        }

        throw new NotSupportedException($"The dictionary type '{typeof(TDictionary)}' does not enumerate key/value pairs.");
    }

    /// <summary>Entries are set through the indexer: a key read again replaces the existing value, as in System.Text.Json.</summary>
    public override bool TryAppend(object existing, object items)
    {
        if (existing is not IDictionary<TKey, TValue> dictionary || dictionary.IsReadOnly || items is not IEnumerable<KeyValuePair<TKey, TValue>> source)
        {
            return false;
        }

        foreach (KeyValuePair<TKey, TValue> pair in source)
        {
            dictionary[pair.Key] = pair.Value;
        }

        return true;
    }
}

/// <summary>
/// Converts non-generic collections (<see cref="System.Collections.ArrayList"/>, <see cref="System.Collections.IList"/>,
/// <see cref="System.Collections.ICollection"/>, <see cref="System.Collections.IEnumerable"/>, <see cref="System.Collections.Queue"/>,
/// <see cref="System.Collections.Stack"/>, ...) as XmlSerializer does: the items are objects, so each is written with its
/// runtime type (<c>xsi:type</c>) and read by its element name from <c>[XmlArrayItem(typeof(T))]</c> /
/// <c>[XmlElement(typeof(T))]</c>, by a primitive <c>xsi:type</c>, or otherwise as an <see cref="XmlElement"/>.
/// </summary>
internal sealed class NonGenericCollectionConverter<[DynamicallyAccessedMembers(EnumerableConverter.CollectionMembers)] TCollection>
    : XmlCollectionConverterBase<TCollection, object>
{
    private readonly Func<List<object?>, TCollection> _factory;

    public NonGenericCollectionConverter() : base(null)
    {
        _factory = BuildFactory();
    }

    private NonGenericCollectionConverter(XmlItemMapping mapping, Func<List<object?>, TCollection> factory) : base(mapping)
    {
        _factory = factory;
    }

    protected override XmlCollectionConverterBase<TCollection, object> CloneWithMapping(XmlItemMapping mapping) =>
        new NonGenericCollectionConverter<TCollection>(mapping, _factory);

    /// <summary>Items are objects: <c>anyType</c>, as XmlSerializer names them (no contract for object is needed).</summary>
    protected override string GetDefaultItemName(XmlSerializerOptions options) => "anyType";

    /// <summary>Populating a get-only member: lists get the items added, queues enqueued, stacks pushed (in reading order).</summary>
    public override bool TryAppend(object existing, object items)
    {
        if (items is not System.Collections.IEnumerable source)
        {
            return false;
        }

        switch (existing)
        {
            case System.Collections.IList list when !list.IsReadOnly && !list.IsFixedSize:
                foreach (object? item in source)
                {
                    list.Add(item);
                }

                return true;

            case System.Collections.Queue queue:
                foreach (object? item in source)
                {
                    queue.Enqueue(item);
                }

                return true;

            case System.Collections.Stack stack:
                var reversed = new List<object?>();
                foreach (object? item in source)
                {
                    reversed.Add(item);
                }

                reversed.Reverse(); // written top first
                foreach (object? item in reversed)
                {
                    stack.Push(item);
                }

                return true;

            default:
                return false;
        }
    }

    protected override TCollection CreateCollection(List<object?> items) => _factory(items);

    protected override IEnumerable<object> Enumerate(TCollection collection)
    {
        foreach (object? item in (System.Collections.IEnumerable)collection!)
        {
            yield return item!;
        }
    }

    private static Func<List<object?>, TCollection> BuildFactory()
    {
        Type type = typeof(TCollection);
        if (type.IsAssignableFrom(typeof(System.Collections.ArrayList)))
        {
            return list => (TCollection)(object)new System.Collections.ArrayList(list);
        }

        if (type == typeof(System.Collections.Queue))
        {
            return list => (TCollection)(object)new System.Collections.Queue(list);
        }

        if (type == typeof(System.Collections.Stack))
        {
            return list =>
            {
                list.Reverse(); // a stack enumerates top-first
                return (TCollection)(object)new System.Collections.Stack(list);
            };
        }

        if (type.IsInterface || type.IsAbstract || typeof(TCollection).GetConstructor(Type.EmptyTypes) is null)
        {
            return _ => throw new NotSupportedException($"The collection type '{typeof(TCollection)}' is not supported for deserialization.");
        }

        if (typeof(System.Collections.IList).IsAssignableFrom(type))
        {
            return list =>
            {
                var collection = (System.Collections.IList)Activator.CreateInstance(typeof(TCollection))!;
                foreach (object? item in list)
                {
                    collection.Add(item);
                }

                return (TCollection)collection;
            };
        }

        // Other collections need an Add(object) method, as in XmlSerializer.
        MethodInfo? add = typeof(TCollection).GetMethod("Add", new[] { typeof(object) });
        if (add is not null)
        {
            return list =>
            {
                object collection = Activator.CreateInstance(typeof(TCollection))!;
                foreach (object? item in list)
                {
                    add.Invoke(collection, new object?[] { item });
                }

                return (TCollection)collection;
            };
        }

        return _ => throw new NotSupportedException($"The collection type '{typeof(TCollection)}' is not supported for deserialization (it has no Add(object) method).");
    }
}

/// <summary>
/// Converts non-generic dictionaries (<see cref="System.Collections.Hashtable"/>, <see cref="System.Collections.IDictionary"/>,
/// <see cref="System.Collections.SortedList"/>, ...) like generic ones, as <c>&lt;Item&gt;&lt;Key/&gt;&lt;Value/&gt;&lt;/Item&gt;</c>
/// entries whose keys and values are objects (written with <c>xsi:type</c>).
/// </summary>
internal sealed class NonGenericDictionaryConverter<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TDictionary>
    : XmlCollectionConverterBase<TDictionary, KeyValuePair<object, object?>>
{
    public NonGenericDictionaryConverter() : base(null)
    {
    }

    private NonGenericDictionaryConverter(XmlItemMapping mapping) : base(mapping)
    {
    }

    internal override XmlTypeInfoKind ConverterKind => XmlTypeInfoKind.Dictionary;

    protected override XmlCollectionConverterBase<TDictionary, KeyValuePair<object, object?>> CloneWithMapping(XmlItemMapping mapping) =>
        new NonGenericDictionaryConverter<TDictionary>(mapping);

    protected override string GetDefaultItemName(XmlSerializerOptions options) => "Item";

    protected override XmlConverter<KeyValuePair<object, object?>> CreateElementConverter(XmlSerializerOptions options) =>
        new KeyValuePairConverter<object, object?>();

    protected override TDictionary CreateCollection(List<KeyValuePair<object, object?>> items)
    {
        System.Collections.IDictionary dictionary;
        if (typeof(TDictionary).IsAssignableFrom(typeof(System.Collections.Hashtable)))
        {
            dictionary = new System.Collections.Hashtable();
        }
        else if (!typeof(TDictionary).IsAbstract && !typeof(TDictionary).IsInterface && typeof(TDictionary).GetConstructor(Type.EmptyTypes) is not null)
        {
            dictionary = (System.Collections.IDictionary)Activator.CreateInstance(typeof(TDictionary))!;
        }
        else
        {
            throw new NotSupportedException($"The dictionary type '{typeof(TDictionary)}' is not supported for deserialization.");
        }

        foreach (KeyValuePair<object, object?> item in items)
        {
            dictionary[item.Key] = item.Value;
        }

        return (TDictionary)dictionary;
    }

    protected override IEnumerable<KeyValuePair<object, object?>> Enumerate(TDictionary collection)
    {
        foreach (System.Collections.DictionaryEntry entry in (System.Collections.IDictionary)collection!)
        {
            yield return new KeyValuePair<object, object?>(entry.Key, entry.Value);
        }
    }

    public override bool TryAppend(object existing, object items)
    {
        if (existing is not System.Collections.IDictionary dictionary || dictionary.IsReadOnly || items is not System.Collections.IDictionary source)
        {
            return false;
        }

        foreach (System.Collections.DictionaryEntry entry in source)
        {
            dictionary[entry.Key] = entry.Value;
        }

        return true;
    }
}

/// <summary>
/// Converts <see cref="IAsyncEnumerable{T}"/> as System.Text.Json does: asynchronous serialization (<c>SerializeAsync</c>)
/// writes each item as the source produces it, flushing the output written so far while it waits; deserialization reads
/// the items into a buffered sequence. Synchronous serialization is not supported.
/// </summary>
internal sealed class AsyncEnumerableConverter<TAsyncEnumerable, TElement> : XmlCollectionConverterBase<TAsyncEnumerable, TElement>
    where TAsyncEnumerable : IAsyncEnumerable<TElement>
{
    public AsyncEnumerableConverter() : base(null)
    {
    }

    private AsyncEnumerableConverter(XmlItemMapping mapping) : base(mapping)
    {
    }

    protected override XmlCollectionConverterBase<TAsyncEnumerable, TElement> CloneWithMapping(XmlItemMapping mapping) =>
        new AsyncEnumerableConverter<TAsyncEnumerable, TElement>(mapping);

    protected override TAsyncEnumerable CreateCollection(List<TElement?> items)
    {
        IAsyncEnumerable<TElement> buffered = new BufferedAsyncEnumerable<TElement>(items);
        return buffered is TAsyncEnumerable result
            ? result
            : throw new NotSupportedException($"The type '{typeof(TAsyncEnumerable)}' is not supported for deserialization; use IAsyncEnumerable<{typeof(TElement).Name}>.");
    }

    protected override IEnumerable<TElement> Enumerate(TAsyncEnumerable collection) => throw SynchronousNotSupported();

    private static NotSupportedException SynchronousNotSupported() =>
        new($"The type '{typeof(TAsyncEnumerable)}' can only be serialized by the asynchronous methods (SerializeAsync, SerializeAsyncEnumerable).");

    protected override System.Collections.IEnumerator? BeginWriteItems(TAsyncEnumerable value, XmlWriteStack state, XmlWriteFrame frame)
    {
        if (!state.IsAsync)
        {
            throw SynchronousNotSupported();
        }

        frame.Source = value.GetAsyncEnumerator(state.CancellationToken);
        return null;
    }

    protected override NextItem MoveNextItem(XmlWriteStack state, XmlWriteFrame frame, out TElement item)
    {
        var source = (IAsyncEnumerator<TElement>)frame.Source!;
        bool moved;
        if (frame.Pending is Task<bool> awaited)
        {
            frame.Pending = null;
            moved = awaited.GetAwaiter().GetResult(); // completed: the caller awaited it
        }
        else
        {
            ValueTask<bool> move = source.MoveNextAsync();
            if (!move.IsCompleted)
            {
                Task<bool> task = move.AsTask();
                frame.Pending = task;
                state.PendingTask = task;
                item = default!;
                return NextItem.Pending;
            }

            moved = move.GetAwaiter().GetResult();
        }

        if (!moved)
        {
            item = default!;
            return NextItem.End;
        }

        item = source.Current;
        return NextItem.Item;
    }

    protected override bool TryEndWriteItems(XmlWriteStack state, XmlWriteFrame frame)
    {
        if (frame.Pending is Task disposing)
        {
            frame.Pending = null;
            frame.Source = null;
            disposing.GetAwaiter().GetResult();
            return true;
        }

        ValueTask dispose = ((IAsyncEnumerator<TElement>)frame.Source!).DisposeAsync();
        if (!dispose.IsCompleted)
        {
            Task task = dispose.AsTask();
            frame.Pending = task;
            frame.Source = null; // disposing: not to be disposed again after a failure
            state.PendingTask = task;
            return false;
        }

        frame.Source = null;
        dispose.GetAwaiter().GetResult();
        return true;
    }
}

/// <summary>The deserialized items of an <see cref="IAsyncEnumerable{T}"/> (read whole, as System.Text.Json does).</summary>
internal sealed class BufferedAsyncEnumerable<T>(List<T?> items) : IAsyncEnumerable<T>
{
    public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default) => new Enumerator(items, cancellationToken);

    private sealed class Enumerator(List<T?> items, CancellationToken cancellationToken) : IAsyncEnumerator<T>
    {
        private int _index = -1;

        public T Current => items[_index]!;

        public ValueTask<bool> MoveNextAsync()
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new ValueTask<bool>(++_index < items.Count);
        }

        public ValueTask DisposeAsync() => default;
    }
}

/// <summary>Appends deserialized items to an existing collection (get-only members and <see cref="XmlObjectCreationHandling.Populate"/>).</summary>
internal static class CollectionPopulation
{
    /// <summary>
    /// Adds the items of <paramref name="items"/> (read by <paramref name="converter"/>) to <paramref name="existing"/>; false when
    /// it cannot grow (an array, a read-only collection). Non-generic lists are filled directly; other collections through the
    /// member's statically typed collection converter (<c>ICollection&lt;T&gt;.Add</c>, or the indexer for dictionaries).
    /// </summary>
    public static bool TryAppend(XmlConverter converter, object existing, object items)
    {
        if (existing is System.Collections.IList list)
        {
            if (list.IsReadOnly || list.IsFixedSize)
            {
                return false;
            }

            foreach (object? item in (System.Collections.IEnumerable)items)
            {
                list.Add(item);
            }

            return true;
        }

        return converter is IXmlCollectionConverter collectionConverter && collectionConverter.TryAppend(existing, items);
    }
}
