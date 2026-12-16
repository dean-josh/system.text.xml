using System.Collections.Generic;
using XmlNext.Text.Xml.Serialization.Metadata;

namespace XmlNext.Text.Xml.Serialization;

/// <summary>
/// The progress of a streaming deserialization (counterpart of STJ's <c>ReadStack</c>): one frame per object or collection
/// being read. When the buffered input ends inside one of them, the converters return false at the last complete token,
/// the caller reads more input, and the same call path is entered again: each converter takes its frame back with
/// <see cref="Push"/> and continues where it stopped.
/// </summary>
/// <remarks>
/// A child element whose bytes are all buffered is read whole by the normal (non-resumable) code. Only incomplete objects
/// and collections are read resumably; any other incomplete value is read once it is complete.
/// </remarks>
internal sealed class XmlReadStack
{
    private readonly List<XmlReadFrame> _frames = new(); // reused: only the first _count are in use
    private int _count;
    private int _index = -1;

    /// <summary>Starts a pass (the first one, or the continuation with more input).</summary>
    public void BeginPass() => _index = -1;

    /// <summary>Gets whether no converter has a saved frame (nothing has started, or everything has finished).</summary>
    public bool IsEmpty => _count == 0;

    /// <summary>
    /// Gets whether the converter just called from the current frame stopped part-way and kept its frame (as opposed to
    /// returning false before it started, in which case the caller must read the element again once it is complete).
    /// </summary>
    public bool ChildSuspended => _count > _index + 1;

    /// <summary>The frame of the converter being entered: its saved frame when continuing, otherwise a new one.</summary>
    public XmlReadFrame Push()
    {
        _index++;
        if (_index == _count)
        {
            if (_count == _frames.Count)
            {
                _frames.Add(new XmlReadFrame());
            }

            _count++;
        }

        return _frames[_index];
    }

    /// <summary>The converter has finished, or did not start: its frame (the innermost) is cleared for reuse.</summary>
    public void Pop()
    {
        _frames[_index].Reset();
        _count--;
        _index--;
    }

    /// <summary>The converter stopped for more input: its frame is kept for the next pass.</summary>
    public void Suspend() => _index--;
}

/// <summary>The saved progress of one object or collection converter.</summary>
internal sealed class XmlReadFrame
{
    /// <summary>The start of the element (references, <c>xsi:type</c>, attributes) has been processed.</summary>
    public bool Started;

    /// <summary>Objects: the contract read (the derived type's for <c>xsi:type</c>).</summary>
    public XmlTypeInfo? TypeInfo;

    /// <summary>Objects: the per-object read state; collections: the items read so far.</summary>
    public object? Scratch;

    /// <summary>Objects: the instance created up front (parameterless constructor), or null.</summary>
    public object? Instance;

    /// <summary>The <c>z:Id</c> to register once the value exists (<see cref="XmlReferenceHandler.Preserve"/>).</summary>
    public string? ReferenceId;

    /// <summary>The element's namespace (inherited by members without an explicit namespace; the collection wrapper's).</summary>
    public string? Namespace;

    public XmlUnmappedMemberHandling Unmapped;

    /// <summary>Objects: a child element has been seen (indentation between children is not text content).</summary>
    public bool SawElement;

    /// <summary>Fast-path objects: the members (by index) whose element has been read, to find duplicates.</summary>
    public ulong SeenElements;

    /// <summary>A child element is being read by a converter that stopped part-way.</summary>
    public XmlConverter? ChildConverter;

    public Type? ChildType;

    /// <summary>Objects: the member and choice the child element is read for.</summary>
    public XmlPropertyInfo? ChildProperty;

    public XmlElementChoice? ChildChoice;

    /// <summary>Collections: the path segment of the item (for error messages).</summary>
    public string? ChildSegment;

    public void ClearChild()
    {
        ChildConverter = null;
        ChildType = null;
        ChildProperty = null;
        ChildChoice = null;
        ChildSegment = null;
    }

    public void Reset()
    {
        Started = false;
        TypeInfo = null;
        Scratch = null;
        Instance = null;
        ReferenceId = null;
        Namespace = null;
        Unmapped = default;
        SawElement = false;
        SeenElements = 0;
        ClearChild();
    }
}
