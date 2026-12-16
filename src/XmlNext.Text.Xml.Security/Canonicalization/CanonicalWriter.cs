using System.Collections.Generic;

namespace XmlNext.Text.Xml.Security;

/// <summary>An attribute of an element, as the canonicalizer sees it (namespace declarations are passed separately).</summary>
internal readonly struct CanonicalAttribute
{
    public CanonicalAttribute(string prefix, string localName, string namespaceUri, string value)
    {
        Prefix = prefix;
        LocalName = localName;
        NamespaceUri = namespaceUri;
        Value = value;
    }

    public string Prefix { get; }

    public string LocalName { get; }

    public string NamespaceUri { get; }

    public string Value { get; }

    public string QualifiedName => Prefix.Length == 0 ? LocalName : Prefix + ":" + LocalName;
}

/// <summary>
/// Writes the canonical form of a node set (a document, or an element's subtree minus excluded elements) from the walk
/// of a DOM: namespace rendering (inclusive or exclusive), attribute order, escaping, and the inherited xml:* attributes
/// of a subset's apex. Shared by the DOM walkers, so every input gives the same bytes.
/// </summary>
internal sealed class CanonicalWriter
{
    internal const string XmlNamespace = "http://www.w3.org/XML/1998/namespace";

    private readonly ByteBuffer _output;
    private readonly bool _exclusive;
    private readonly bool _version11;
    private readonly HashSet<string> _inclusivePrefixes;
    private readonly List<Frame> _frames = [];
    private List<CanonicalAttribute>? _apexInherited;
    private bool _rootSeen;

    public CanonicalWriter(ByteBuffer output, XmlCanonicalizationMethod method, IEnumerable<string>? inclusiveNamespacePrefixes)
    {
        _output = output;
        Method = method;
        _exclusive = method is XmlCanonicalizationMethod.Exclusive10 or XmlCanonicalizationMethod.Exclusive10WithComments;
        _version11 = method is XmlCanonicalizationMethod.Canonical11 or XmlCanonicalizationMethod.Canonical11WithComments;
        WithComments = method is XmlCanonicalizationMethod.Canonical10WithComments or XmlCanonicalizationMethod.Canonical11WithComments or XmlCanonicalizationMethod.Exclusive10WithComments;
        _inclusivePrefixes = new HashSet<string>(StringComparer.Ordinal);
        if (inclusiveNamespacePrefixes is not null)
        {
            foreach (string prefix in inclusiveNamespacePrefixes)
            {
                _inclusivePrefixes.Add(prefix == "#default" ? string.Empty : prefix);
            }

            if (_inclusivePrefixes.Count > 0 && !_exclusive)
            {
                throw new ArgumentException("Inclusive namespace prefixes apply to exclusive canonicalization only.", nameof(inclusiveNamespacePrefixes));
            }
        }

        _frames.Add(new Frame(new Dictionary<string, string>(StringComparer.Ordinal), new Dictionary<string, string>(StringComparer.Ordinal) { [string.Empty] = string.Empty }, string.Empty));
    }

    public XmlCanonicalizationMethod Method { get; }

    public bool WithComments { get; }

    private int Depth => _frames.Count - 1;

    /// <summary>
    /// Starts a document subset at an element whose ancestors are not in it: their namespaces are in scope for the apex,
    /// and their xml:* attributes (outermost first) are inherited by it as the method says.
    /// </summary>
    public void BeginSubset(IReadOnlyList<KeyValuePair<string, string>> inScopeNamespaces, IReadOnlyList<CanonicalAttribute> ancestorXmlAttributes)
    {
        Dictionary<string, string> inScope = _frames[0].InScope;
        foreach (KeyValuePair<string, string> ns in inScopeNamespaces)
        {
            if (ns.Key != "xml")
            {
                inScope[ns.Key] = ns.Value;
            }
        }

        _apexInherited = [.. ancestorXmlAttributes];
        _rootSeen = true; // no document-level separators
    }

    public void StartElement(string prefix, string localName, IReadOnlyList<KeyValuePair<string, string>> declarations, IReadOnlyList<CanonicalAttribute> attributes)
    {
        Frame parent = _frames[_frames.Count - 1];
        Dictionary<string, string> inScope = parent.InScope;
        bool inScopeCopied = false;
        foreach (KeyValuePair<string, string> declaration in declarations)
        {
            if (declaration.Key == "xml" || (inScope.TryGetValue(declaration.Key, out string? current) && current == declaration.Value))
            {
                continue;
            }

            if (!inScopeCopied)
            {
                inScope = new Dictionary<string, string>(inScope, StringComparer.Ordinal);
                inScopeCopied = true;
            }

            inScope[declaration.Key] = declaration.Value;
        }

        // The namespace declarations this element renders.
        var rendered = new List<KeyValuePair<string, string>>();
        Dictionary<string, string> parentRendered = parent.Rendered;
        void Consider(string candidate)
        {
            if (candidate == "xml")
            {
                return;
            }

            string uri = inScope.TryGetValue(candidate, out string? value) ? value : string.Empty;
            if (candidate.Length != 0 && uri.Length == 0)
            {
                return; // not in scope
            }

            string? outer = parentRendered.TryGetValue(candidate, out string? renderedValue) ? renderedValue : null;
            if (candidate.Length == 0 ? (outer ?? string.Empty) != uri : outer != uri)
            {
                rendered.Add(new KeyValuePair<string, string>(candidate, uri));
            }
        }

        if (_exclusive)
        {
            var utilized = new HashSet<string>(StringComparer.Ordinal) { prefix };
            foreach (CanonicalAttribute attribute in attributes)
            {
                if (attribute.Prefix.Length > 0)
                {
                    utilized.Add(attribute.Prefix);
                }
            }

            utilized.UnionWith(_inclusivePrefixes);
            foreach (string candidate in utilized)
            {
                Consider(candidate);
            }
        }
        else
        {
            Consider(string.Empty);
            foreach (string candidate in inScope.Keys)
            {
                if (candidate.Length > 0)
                {
                    Consider(candidate);
                }
            }
        }

        Dictionary<string, string> renderedScope = parentRendered;
        if (rendered.Count > 0)
        {
            renderedScope = new Dictionary<string, string>(parentRendered, StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> ns in rendered)
            {
                renderedScope[ns.Key] = ns.Value;
            }

            rendered.Sort(static (a, b) => string.CompareOrdinal(a.Key, b.Key));
        }

        // The attributes, with the xml:* ones an apex inherits.
        var output = new List<CanonicalAttribute>(attributes.Count);
        foreach (CanonicalAttribute attribute in attributes)
        {
            output.Add(attribute);
        }

        if (_apexInherited is { } inherited)
        {
            _apexInherited = null;
            if (!_exclusive)
            {
                AddInherited(output, inherited);
            }
        }

        output.Sort(static (a, b) =>
        {
            int byNamespace = string.CompareOrdinal(a.NamespaceUri, b.NamespaceUri);
            return byNamespace != 0 ? byNamespace : string.CompareOrdinal(a.LocalName, b.LocalName);
        });

        string name = prefix.Length == 0 ? localName : prefix + ":" + localName;
        _output.Write((byte)'<');
        _output.WriteUtf8(name);
        foreach (KeyValuePair<string, string> ns in rendered)
        {
            _output.WriteAscii(ns.Key.Length == 0 ? " xmlns=\"" : " xmlns:");
            if (ns.Key.Length > 0)
            {
                _output.WriteUtf8(ns.Key);
                _output.WriteAscii("=\"");
            }

            WriteAttributeValue(ns.Value);
            _output.Write((byte)'"');
        }

        foreach (CanonicalAttribute attribute in output)
        {
            _output.Write((byte)' ');
            _output.WriteUtf8(attribute.QualifiedName);
            _output.WriteAscii("=\"");
            WriteAttributeValue(attribute.Value);
            _output.Write((byte)'"');
        }

        _output.Write((byte)'>');
        _frames.Add(new Frame(inScope, renderedScope, name));
    }

    public void EndElement()
    {
        Frame frame = _frames[_frames.Count - 1];
        _frames.RemoveAt(_frames.Count - 1);
        _output.WriteAscii("</");
        _output.WriteUtf8(frame.Name);
        _output.Write((byte)'>');
        if (Depth == 0)
        {
            _rootSeen = true;
        }
    }

    /// <summary>Text or CDATA content (text outside the document element is not part of the canonical form).</summary>
    public void Text(string text)
    {
        if (Depth == 0)
        {
            return;
        }

        int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            string? replacement = text[i] switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                '\r' => "&#xD;",
                _ => null,
            };

            if (replacement is not null)
            {
                _output.WriteUtf8(text, start, i - start);
                _output.WriteAscii(replacement);
                start = i + 1;
            }
        }

        _output.WriteUtf8(text, start, text.Length - start);
    }

    public void Comment(string text)
    {
        if (!WithComments)
        {
            return;
        }

        BeforeTopLevel();
        _output.WriteAscii("<!--");
        _output.WriteUtf8(text);
        _output.WriteAscii("-->");
        AfterTopLevel();
    }

    public void ProcessingInstruction(string target, string? data)
    {
        BeforeTopLevel();
        _output.WriteAscii("<?");
        _output.WriteUtf8(target);
        if (!string.IsNullOrEmpty(data))
        {
            _output.Write((byte)' ');
            _output.WriteUtf8(data!);
        }

        _output.WriteAscii("?>");
        AfterTopLevel();
    }

    // Outside the document element, a comment or PI is separated from it by a line feed.
    private void BeforeTopLevel()
    {
        if (Depth == 0 && _rootSeen && _frames.Count == 1)
        {
            _output.Write((byte)'\n');
        }
    }

    private void AfterTopLevel()
    {
        if (Depth == 0 && !_rootSeen)
        {
            _output.Write((byte)'\n');
        }
    }

    private void WriteAttributeValue(string value)
    {
        int start = 0;
        for (int i = 0; i < value.Length; i++)
        {
            string? replacement = value[i] switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '"' => "&quot;",
                '\t' => "&#x9;",
                '\n' => "&#xA;",
                '\r' => "&#xD;",
                _ => null,
            };

            if (replacement is not null)
            {
                _output.WriteUtf8(value, start, i - start);
                _output.WriteAscii(replacement);
                start = i + 1;
            }
        }

        _output.WriteUtf8(value, start, value.Length - start);
    }

    /// <summary>
    /// The xml:* attributes of the apex's ancestors (outermost first) it does not have itself: in 1.0, the nearest of
    /// each; in 1.1, xml:lang and xml:space (not xml:id), and xml:base joined from the outermost to the apex's own.
    /// </summary>
    private void AddInherited(List<CanonicalAttribute> attributes, List<CanonicalAttribute> ancestors)
    {
        bool Has(string localName) => attributes.Exists(a => a.NamespaceUri == XmlNamespace && a.LocalName == localName);
        var nearest = new Dictionary<string, CanonicalAttribute>(StringComparer.Ordinal);
        string? joinedBase = null;
        foreach (CanonicalAttribute attribute in ancestors)
        {
            nearest[attribute.LocalName] = attribute;
            if (attribute.LocalName == "base")
            {
                joinedBase = joinedBase is null ? attribute.Value : JoinUri(joinedBase, attribute.Value);
            }
        }

        foreach (KeyValuePair<string, CanonicalAttribute> entry in nearest)
        {
            string localName = entry.Key;
            if (!_version11)
            {
                if (!Has(localName))
                {
                    attributes.Add(new CanonicalAttribute("xml", localName, XmlNamespace, entry.Value.Value));
                }

                continue;
            }

            switch (localName)
            {
                case "id":
                    break;
                case "base":
                    int own = attributes.FindIndex(a => a.NamespaceUri == XmlNamespace && a.LocalName == "base");
                    string value = own >= 0 ? JoinUri(joinedBase!, attributes[own].Value) : joinedBase!;
                    if (own >= 0)
                    {
                        attributes[own] = new CanonicalAttribute("xml", "base", XmlNamespace, value);
                    }
                    else
                    {
                        attributes.Add(new CanonicalAttribute("xml", "base", XmlNamespace, value));
                    }

                    break;
                case "lang" or "space":
                    if (!Has(localName))
                    {
                        attributes.Add(new CanonicalAttribute("xml", localName, XmlNamespace, entry.Value.Value));
                    }

                    break;
            }
        }
    }

    /// <summary>
    /// Resolves a reference against a base (RFC 3986 section 5.2, as Canonical XML 1.1's xml:base fixup uses it): leading
    /// ".." segments of a relative base are kept.
    /// </summary>
    internal static string JoinUri(string baseUri, string reference)
    {
        if (reference.Length == 0)
        {
            return baseUri;
        }

        if (Scheme(reference) is not null)
        {
            return reference;
        }

        Split(baseUri, out string? scheme, out string? authority, out string path, out string? query);
        string prefix = (scheme is null ? string.Empty : scheme + ":") + (authority is null ? string.Empty : "//" + authority);
        if (reference.StartsWith("//", StringComparison.Ordinal))
        {
            return (scheme is null ? string.Empty : scheme + ":") + reference;
        }

        if (reference[0] == '#')
        {
            return prefix + path + (query is null ? string.Empty : "?" + query) + reference;
        }

        if (reference[0] == '?')
        {
            return prefix + path + reference;
        }

        int end = reference.IndexOfAny(['?', '#']);
        string referencePath = end < 0 ? reference : reference.Substring(0, end);
        string rest = end < 0 ? string.Empty : reference.Substring(end);
        string merged = referencePath[0] == '/'
            ? referencePath
            : authority is not null && path.Length == 0 ? "/" + referencePath : path.Substring(0, path.LastIndexOf('/') + 1) + referencePath;
        return prefix + RemoveDotSegments(merged, keepLeadingParents: scheme is null && authority is null) + rest;
    }

    private static string? Scheme(string uri)
    {
        int colon = uri.IndexOf(':');
        if (colon <= 0 || !char.IsLetter(uri[0]))
        {
            return null;
        }

        int stop = uri.IndexOfAny(['/', '?', '#']);
        return stop >= 0 && stop < colon ? null : uri.Substring(0, colon);
    }

    private static void Split(string uri, out string? scheme, out string? authority, out string path, out string? query)
    {
        scheme = Scheme(uri);
        string rest = scheme is null ? uri : uri.Substring(scheme.Length + 1);
        int fragment = rest.IndexOf('#');
        if (fragment >= 0)
        {
            rest = rest.Substring(0, fragment);
        }

        int question = rest.IndexOf('?');
        query = question < 0 ? null : rest.Substring(question + 1);
        rest = question < 0 ? rest : rest.Substring(0, question);
        authority = null;
        if (rest.StartsWith("//", StringComparison.Ordinal))
        {
            int slash = rest.IndexOf('/', 2);
            authority = slash < 0 ? rest.Substring(2) : rest.Substring(2, slash - 2);
            rest = slash < 0 ? string.Empty : rest.Substring(slash);
        }

        path = rest;
    }

    private static string RemoveDotSegments(string path, bool keepLeadingParents)
    {
        bool absolute = path.StartsWith("/", StringComparison.Ordinal);
        string[] segments = path.Split('/');
        var output = new List<string>();
        for (int i = absolute ? 1 : 0; i < segments.Length; i++)
        {
            string segment = segments[i];
            bool last = i == segments.Length - 1;
            if (segment == ".")
            {
                if (last)
                {
                    output.Add(string.Empty);
                }

                continue;
            }

            if (segment == "..")
            {
                if (output.Count > 0 && output[output.Count - 1] != "..")
                {
                    output.RemoveAt(output.Count - 1);
                }
                else if (keepLeadingParents && !absolute)
                {
                    output.Add("..");
                }

                if (last)
                {
                    output.Add(string.Empty);
                }

                continue;
            }

            output.Add(segment);
        }

        return (absolute ? "/" : string.Empty) + string.Join("/", output);
    }

    private sealed class Frame
    {
        public Frame(Dictionary<string, string> inScope, Dictionary<string, string> rendered, string name)
        {
            InScope = inScope;
            Rendered = rendered;
            Name = name;
        }

        /// <summary>The namespaces in scope (prefix to URI; "" for the default, whose value may be "").</summary>
        public Dictionary<string, string> InScope { get; }

        /// <summary>The namespaces rendered by this element and its output ancestors.</summary>
        public Dictionary<string, string> Rendered { get; }

        public string Name { get; }
    }
}
