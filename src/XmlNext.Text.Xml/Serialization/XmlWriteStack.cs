using System.Buffers;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipelines;
using XmlNext.Text.Xml.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;

namespace XmlNext.Text.Xml.Serialization;

/// <summary>
/// The progress of a streaming serialization (counterpart of STJ's <c>WriteStack</c>): one frame per object or collection
/// being written. When the pending output reaches the flush threshold, the converters return false at the next element
/// boundary, the caller flushes, and the same call path is entered again: each converter takes its frame back with
/// <see cref="Push"/> and continues where it stopped.
/// </summary>
internal sealed class XmlWriteStack
{
    private readonly List<XmlWriteFrame> _frames = new(); // reused: only the first _count are in use
    private readonly XmlStreamingOutput _output;
    private readonly int _flushThreshold;
    private int _count;
    private int _index = -1;

    public XmlWriteStack(XmlStreamingOutput output, int bufferSize)
    {
        _output = output;
        _flushThreshold = Math.Max(1, (int)(bufferSize * 0.9)); // as System.Text.Json
    }

    /// <summary>Gets or sets whether the root start tag has been written.</summary>
    public bool RootStarted { get; set; }

    /// <summary>Gets or sets the contract of the root value.</summary>
    public XmlTypeInfo? RootTypeInfo { get; set; }

    /// <summary>
    /// Gets or sets whether the XML declaration is left out whatever the options say: the output goes into a document
    /// another writer owns (System.Xml's <c>XmlWriter</c>, which writes the declaration itself).
    /// </summary>
    public bool OmitDeclaration { get; set; }

    /// <summary>Gets or sets whether the write is asynchronous, so asynchronous sources (<see cref="IAsyncEnumerable{T}"/>) can be awaited.</summary>
    public bool IsAsync { get; set; }

    /// <summary>Gets or sets the token passed to asynchronous sources.</summary>
    public CancellationToken CancellationToken { get; set; }

    /// <summary>
    /// Set by a converter that stopped because an asynchronous source has not produced its next item (or finished disposing):
    /// the caller writes the pending output, awaits the task, and starts the next pass.
    /// </summary>
    public Task? PendingTask { get; set; }

    /// <summary>Disposes the asynchronous sources of frames still in use (after a failure).</summary>
    public async ValueTask DisposeSourcesAsync()
    {
        foreach (XmlWriteFrame frame in _frames)
        {
            if (frame.Source is IAsyncDisposable source)
            {
                frame.Source = null;
                try
                {
                    await source.DisposeAsync().ConfigureAwait(false);
                }
                catch
                {
                    // The original failure is the one to report.
                }
            }
        }
    }

    /// <summary>Whether enough output is pending that the writing should stop for a flush.</summary>
    public bool ShouldFlush => _output.Pending >= _flushThreshold;

    /// <summary>Starts a pass (the first one, or the continuation after a flush).</summary>
    public void BeginPass() => _index = -1;

    /// <summary>The frame of the converter being entered: its saved frame when continuing, otherwise a new one.</summary>
    public XmlWriteFrame Push()
    {
        _index++;
        if (_index == _count)
        {
            if (_count == _frames.Count)
            {
                _frames.Add(new XmlWriteFrame());
            }

            _count++;
        }

        return _frames[_index];
    }

    /// <summary>The converter has finished: its frame (the innermost) is cleared for reuse.</summary>
    public void Pop()
    {
        _frames[_index].Reset();
        _count--;
        _index--;
    }

    /// <summary>The converter stopped for a flush: its frame is kept for the next pass.</summary>
    public void Suspend() => _index--;
}

/// <summary>The saved progress of one object or collection converter.</summary>
internal sealed class XmlWriteFrame
{
    /// <summary>The start of the value (references, polymorphism, attributes) has been written.</summary>
    public bool Started;

    /// <summary>The value was pushed for <see cref="XmlReferenceHandler.IgnoreCycles"/> and must be popped at the end.</summary>
    public bool Pushed;

    /// <summary>The value being written.</summary>
    public object? Value;

    /// <summary>Objects: the contract written (the runtime type's, for a polymorphic value).</summary>
    public XmlTypeInfo? TypeInfo;

    /// <summary>Objects: the index of the element member being written.</summary>
    public int Index;

    /// <summary>Collections and inline collections: the items not yet written.</summary>
    public IEnumerator? Enumerator;

    /// <summary>Asynchronous collections: the source enumerator (<see cref="IAsyncEnumerator{T}"/>).</summary>
    public object? Source;

    /// <summary>Asynchronous collections: the move or dispose being awaited by the caller.</summary>
    public Task? Pending;

    /// <summary>Collections: all items are written (only finishing, such as disposing an asynchronous source, is left).</summary>
    public bool ItemsDone;

    /// <summary>Inline collections: the choice identifiers, and the index of the next item.</summary>
    public IList? Identifiers;

    public int ItemIndex;

    /// <summary>A child element is open and its (suspendable) converter has not finished.</summary>
    public bool ChildOpen;

    public object? ChildValue;

    public XmlConverter? ChildConverter;

    public void ClearChild()
    {
        ChildOpen = false;
        ChildValue = null;
        ChildConverter = null;
    }

    public void Reset()
    {
        Started = false;
        Pushed = false;
        Value = null;
        TypeInfo = null;
        Index = 0;
        ClearItems();
        ClearChild();
    }

    public void ClearItems()
    {
        (Enumerator as IDisposable)?.Dispose();
        Enumerator = null;
        Source = null;
        Pending = null;
        ItemsDone = false;
        Identifiers = null;
        ItemIndex = 0;
    }
}

/// <summary>
/// Where a streaming serialization's output goes other than a <see cref="Stream"/> or a <see cref="PipeWriter"/>: each flush
/// hands it the bytes written since the previous one (System.Xml's <c>XmlWriter</c>, which gets the nodes replayed).
/// </summary>
/// <remarks>
/// Defined here, without System.Xml types, so that <see cref="XmlStreamingOutput"/> never makes the runtime load
/// System.Private.Xml.
/// </remarks>
internal abstract class XmlOutputSink
{
    /// <summary>
    /// Takes the bytes written since the previous call. <paramref name="final"/> marks the end of the output. With
    /// <paramref name="async"/> false the returned task has completed.
    /// </summary>
    public abstract ValueTask WriteAsync(ReadOnlyMemory<byte> utf8Xml, bool final, bool async, CancellationToken cancellationToken);
}

/// <summary>
/// The output of a streaming serialization: a pooled buffer drained into a <see cref="Stream"/> or an
/// <see cref="XmlOutputSink"/>, or a <see cref="PipeWriter"/>. Counts the bytes written since the last flush.
/// </summary>
internal sealed class XmlStreamingOutput : IBufferWriter<byte>, IDisposable
{
    private readonly Stream? _stream;
    private readonly XmlOutputSink? _sink;
    private readonly PooledByteBufferWriter? _buffer;
    private readonly PipeWriter? _pipe;

    public XmlStreamingOutput(Stream stream, int bufferSize)
    {
        _stream = stream;
        _buffer = new PooledByteBufferWriter(bufferSize);
    }

    public XmlStreamingOutput(XmlOutputSink sink, int bufferSize)
    {
        _sink = sink;
        _buffer = new PooledByteBufferWriter(bufferSize);
    }

    public XmlStreamingOutput(PipeWriter pipe)
    {
        _pipe = pipe;
    }

    private int _advanced;

    /// <summary>
    /// The writer over this output (set by its constructor): its pending bytes count as written, and are committed before
    /// each flush, while its buffer (taken from this output) is still valid.
    /// </summary>
    public Utf8XmlWriter? Writer { get; set; }

    /// <summary>Gets the number of bytes written since the last flush, including those still pending in the writer.</summary>
    public int Pending => _advanced + (Writer?.BytesPending ?? 0);

    public void Advance(int count)
    {
        if (_buffer is not null)
        {
            _buffer.Advance(count);
        }
        else
        {
            _pipe!.Advance(count);
        }

        _advanced += count;
    }

    public Memory<byte> GetMemory(int sizeHint = 0) => _buffer is not null ? _buffer.GetMemory(sizeHint) : _pipe!.GetMemory(sizeHint);

    public Span<byte> GetSpan(int sizeHint = 0) => _buffer is not null ? _buffer.GetSpan(sizeHint) : _pipe!.GetSpan(sizeHint);

    /// <summary>Sends the pending bytes on: written to the stream (and the stream flushed when <paramref name="final"/>), or the pipe flushed.</summary>
    public async ValueTask FlushAsync(bool final, CancellationToken cancellationToken)
    {
        Writer?.CommitPending();
        if (_sink is not null)
        {
            await _sink.WriteAsync(_buffer!.WrittenMemory, final, async: true, cancellationToken).ConfigureAwait(false);
            _buffer.Clear();
        }
        else if (_buffer is not null)
        {
            if (_buffer.WrittenCount > 0)
            {
                await _buffer.WriteToStreamAsync(_stream!, cancellationToken).ConfigureAwait(false);
                _buffer.Clear();
            }

            if (final)
            {
                await _stream!.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        else
        {
            FlushResult result = await _pipe!.FlushAsync(cancellationToken).ConfigureAwait(false);
            if (result.IsCanceled)
            {
                throw new OperationCanceledException("The PipeWriter flush was canceled.");
            }
        }

        _advanced = 0;
    }

    /// <summary>Writes the pending bytes to the stream or sink (synchronous serialization; not for a <see cref="PipeWriter"/>).</summary>
    public void Flush(bool final)
    {
        Writer?.CommitPending();
        if (_sink is not null)
        {
            ValueTask written = _sink.WriteAsync(_buffer!.WrittenMemory, final, async: false, CancellationToken.None);
            written.GetAwaiter().GetResult(); // completed: the sink wrote synchronously
            _buffer.Clear();
            _advanced = 0;
            return;
        }

        if (_buffer!.WrittenCount > 0)
        {
            _buffer.WriteToStream(_stream!);
            _buffer.Clear();
        }

        if (final)
        {
            _stream!.Flush();
        }

        _advanced = 0;
    }

    public void Dispose() => _buffer?.Dispose();
}
