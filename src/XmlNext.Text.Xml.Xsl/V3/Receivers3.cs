using System.Collections.Generic;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.XPath;
using XmlNext.Text.Xml.XPath3;
using XmlNext.Text.Xml.Xsl.Runtime;

namespace XmlNext.Text.Xml.Xsl.V3;

/// <summary>
/// Where a sequence constructor writes (XSLT 3.0 section 5.7): tree events for the nodes instructions make, and
/// <see cref="Append"/> for items selected by xsl:sequence and friends.
/// </summary>
internal abstract class Receiver3
{
    public abstract void StartElement(string prefix, string localName, string namespaceUri);

    public abstract void Namespace(string prefix, string namespaceUri);

    public abstract void Attribute(string prefix, string localName, string namespaceUri, string value);

    public abstract void Text(string text, bool disableEscaping = false);

    public abstract void Comment(string text);

    public abstract void ProcessingInstruction(string name, string text);

    public abstract void EndElement();

    public abstract void Append(Item item);

    /// <summary>Whether nothing has been written yet (xsl:on-empty, xsl:where-populated).</summary>
    public abstract bool IsEmpty { get; }
}

/// <summary>Writes into a tree: atomic values become text (adjacent ones separated by a space), nodes are copied.</summary>
internal sealed class TreeReceiver3(TreeBuilder builder, Runtime3 runtime) : Receiver3
{
    private bool _afterAtomic;
    private bool _written;

    public TreeBuilder Builder => builder;

    public override bool IsEmpty => !_written;

    public override void StartElement(string prefix, string localName, string namespaceUri)
    {
        _afterAtomic = false;
        _written = true;
        builder.StartElement(prefix, localName, namespaceUri);
    }

    public override void Namespace(string prefix, string namespaceUri) => builder.Namespace(prefix, namespaceUri);

    public override void Attribute(string prefix, string localName, string namespaceUri, string value)
    {
        _written = true;
        builder.Attribute(prefix, localName, namespaceUri, value);
    }

    public override void Text(string text, bool disableEscaping = false)
    {
        if (text.Length == 0)
        {
            return;
        }

        _afterAtomic = false;
        _written = true;
        builder.Text(text, disableEscaping);
    }

    public override void Comment(string text)
    {
        _afterAtomic = false;
        _written = true;
        builder.Comment(text);
    }

    public override void ProcessingInstruction(string name, string text)
    {
        _afterAtomic = false;
        _written = true;
        builder.ProcessingInstruction(name, text);
    }

    public override void EndElement()
    {
        _afterAtomic = false;
        builder.EndElement();
    }

    public override void Append(Item item)
    {
        switch (item)
        {
            case AtomicValue atomic:
                if (_afterAtomic)
                {
                    builder.Text(" ");
                }

                builder.Text(atomic.Lexical);
                _afterAtomic = true;
                _written = true;
                return;
            case NodeItem node:
                runtime.CopyNode(node.Node, this, copyNamespaces: true);
                _afterAtomic = false;
                return;
            case ArrayItem array:
                foreach (Sequence member in array.Members)
                {
                    foreach (Item inner in member)
                    {
                        Append(inner);
                    }
                }

                return;
            default:
                throw Runtime3.Error("XTDE0450", $"a {(item is MapItem ? "map" : "function")} cannot be added to a tree");
        }
    }
}

/// <summary>
/// Collects a sequence (variables and functions with an 'as' type, xsl:function bodies): items as they are, and nodes
/// made by instructions as new parentless nodes.
/// </summary>
internal sealed class SequenceReceiver3(Runtime3 runtime) : Receiver3
{
    private readonly List<Item> _items = new();
    private TreeReceiver3? _tree;
    private int _depth;

    public override bool IsEmpty => _items.Count == 0 && _tree is null;

    public Sequence ToSequence() => Sequence.From(_items);

    public override void StartElement(string prefix, string localName, string namespaceUri)
    {
        if (_depth++ == 0)
        {
            _tree = new TreeReceiver3(new TreeBuilder(runtime.DisabledEscaping), runtime);
        }

        _tree!.StartElement(prefix, localName, namespaceUri);
    }

    public override void Namespace(string prefix, string namespaceUri)
    {
        if (_depth > 0)
        {
            _tree!.Namespace(prefix, namespaceUri);
        }
    }

    public override void Attribute(string prefix, string localName, string namespaceUri, string value)
    {
        if (_depth > 0)
        {
            _tree!.Attribute(prefix, localName, namespaceUri, value);
        }
        else
        {
            _items.Add(new NodeItem(MutableXPathModel.DetachedAttribute(prefix, localName, namespaceUri, value)));
        }
    }

    public override void Text(string text, bool disableEscaping = false)
    {
        if (_depth > 0)
        {
            _tree!.Text(text, disableEscaping);
        }
        else if (text.Length > 0)
        {
            var node = new XmlTextNode(text);
            if (disableEscaping)
            {
                runtime.DisabledEscaping.Add(node);
            }

            _items.Add(new NodeItem(MutableXPathModel.FromNode(node)));
        }
    }

    public override void Comment(string text)
    {
        if (_depth > 0)
        {
            _tree!.Comment(text);
        }
        else
        {
            _items.Add(new NodeItem(MutableXPathModel.FromNode(new XmlCommentNode(text))));
        }
    }

    public override void ProcessingInstruction(string name, string text)
    {
        if (_depth > 0)
        {
            _tree!.ProcessingInstruction(name, text);
        }
        else
        {
            _items.Add(new NodeItem(MutableXPathModel.FromNode(new XmlProcessingInstructionNode(name, text))));
        }
    }

    public override void EndElement()
    {
        TreeReceiver3 tree = _tree!;
        tree.EndElement();
        if (--_depth == 0)
        {
            XmlDocumentNode document = tree.Builder.Document;
            var element = (XmlElementNode)document.ChildNodes[0];
            document.ChildNodes.Clear(); // a new element has no parent
            _items.Add(new NodeItem(MutableXPathModel.FromNode(element)));
            _tree = null;
        }
    }

    public override void Append(Item item)
    {
        if (_depth > 0)
        {
            _tree!.Append(item);
        }
        else
        {
            _items.Add(item);
        }
    }
}
