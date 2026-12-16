using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace XmlNext.Text.Xml.Tools;

/// <summary>
/// Updates existing models in place from freshly generated code, rather than replacing them.
/// </summary>
/// <remarks>
/// <para>Types and members are matched by what they map to in XML, not by their C# names (<see cref="ModelIdentity"/>), so
/// renames survive. For a matched type or member only what the generator owns is replaced: its mapping attributes
/// (<c>[XmlElement]</c>, <c>[XmlType]</c>, <c>[SoapOperationContract]</c>, ...), its base class and <c>abstract</c>, and its
/// .NET type when the schema changed it (the state file says what was generated last time, so a type changed in the code is
/// kept). Names, other attributes, comments, accessors, member order and members that map to nothing are left alone.</para>
/// <para>New types and members are inserted after their neighbours in the generated order; types and members the schema no
/// longer has are marked <c>[Obsolete]</c> (and members <c>[XmlIgnore]</c>, without their mapping attributes).</para>
/// </remarks>
internal sealed class ModelMerger
{
    internal const string ObsoleteMessage = "Removed from the schema; kept by dotnet-xmlgen (delete it when it is no longer used).";

    private static readonly HashSet<string> s_ownedTypeAttributes = new(StringComparer.Ordinal)
    {
        "GeneratedCode", "XmlType", "XmlRoot", "XmlInclude", "SoapMessageContract", "SoapServiceContract",
        "MessageContract", "ServiceContract", "XmlSerializerFormat", // --wcf
        "DataContract", "CollectionDataContract", "KnownType", "Flags", "SoapDataContractFormat", "DataContractFormat", // --data-contract
    };

    private static readonly HashSet<string> s_ownedMemberAttributes = new(StringComparer.Ordinal)
    {
        "XmlElement", "XmlAttribute", "XmlText", "XmlAnyElement", "XmlAnyAttribute", "XmlChoiceIdentifier", "DefaultValue",
        "SoapHeader", "SoapBody", "SoapOperationContract", "SoapFaultContract",
        "MessageHeader", "MessageBodyMember", "OperationContract", "FaultContract", "XmlSerializerFormat", "MessageParameter", // --wcf
        "DataMember", "SoapDataContractFormat", "DataContractFormat", "SoapMessageParameter", // --data-contract
    };

    private readonly XmlCodeGeneratorOptions _options;
    private readonly IReadOnlyList<string> _sources;
    private readonly bool _soap;
    private readonly ModelState? _previous;
    private readonly List<string> _changes;
    private readonly List<string> _warnings;
    private HashSet<string> _ownedNames = new(StringComparer.Ordinal);
    private readonly bool _adopting;
    private bool _oblivious;
    private HashSet<string> _valueTypes = new(StringComparer.Ordinal);

    /// <summary>A type as compared: in a file without nullable annotations, <c>string?</c> is <c>string</c>.</summary>
    private string Comparable(TypeSyntax type) => (_oblivious ? WithoutReferenceNullability(type, _valueTypes) : type).ToString();

    /// <summary>Gets how many members kept a .NET type of the code that differs from the schema's (adoption counts, rather than warns).</summary>
    public int KeptCodeTypes { get; private set; }

    public ModelMerger(XmlCodeGeneratorOptions options, IReadOnlyList<string> sources, bool soap, ModelState? previous, List<string> changes, List<string> warnings, bool adopting = false)
    {
        _adopting = adopting;
        _options = options;
        _sources = sources;
        _soap = soap;
        _previous = previous;
        _changes = changes;
        _warnings = warnings;
    }

    /// <summary>
    /// Merges <paramref name="generatedCode"/> into <paramref name="existing"/> (path → text). New types go into
    /// <paramref name="newTypeFile"/> (single-file layout) or a file of their own in <paramref name="directory"/>.
    /// Returns the files whose text changed or that are new, and the state to save (what was generated, after renaming).
    /// </summary>
    public (Dictionary<string, string> Files, ModelState State) Merge(string generatedCode, IReadOnlyDictionary<string, string> existing, string? newTypeFile, string directory)
    {
        var trees = existing.ToDictionary(e => e.Key, e => CSharpSyntaxTree.ParseText(e.Value, path: e.Key).GetCompilationUnitRoot(), StringComparer.Ordinal);
        var existingTypes = trees.SelectMany(t => TopLevelTypes(t.Value).Select(d => (Path: t.Key, Declaration: d))).ToList();
        Dictionary<BaseTypeDeclarationSyntax, string> existingKeys = ModelIdentity.TypeKeys(existingTypes.Select(t => t.Declaration).ToList());

        // Hand-written types (no [GeneratedCode("dotnet-xmlgen")]) are not the generator's to update; one that maps to
        // the same XML as a generated type takes its place (the generated one is left out, and references use its name).
        var handWritten = new Dictionary<string, BaseTypeDeclarationSyntax>(StringComparer.Ordinal);
        foreach (BaseTypeDeclarationSyntax type in existingKeys.Keys.ToList())
        {
            if (!ModelIdentity.IsGenerated(type))
            {
                handWritten.TryAdd(existingKeys[type], type);
                existingKeys.Remove(type);
            }
        }

        CompilationUnitSyntax generated = CSharpSyntaxTree.ParseText(generatedCode).GetCompilationUnitRoot();
        List<BaseTypeDeclarationSyntax> generatedTypes = TopLevelTypes(generated).ToList();
        Dictionary<BaseTypeDeclarationSyntax, string> generatedKeys = ModelIdentity.TypeKeys(generatedTypes);

        // Generated names → the names in the code (matched types keep theirs; new ones must not take an existing name).
        var byKey = new Dictionary<string, (string Path, BaseTypeDeclarationSyntax Declaration)>(StringComparer.Ordinal);
        foreach ((string path, BaseTypeDeclarationSyntax declaration) in existingTypes)
        {
            if (existingKeys.TryGetValue(declaration, out string? key))
            {
                byKey.TryAdd(key, (path, declaration));
            }
        }

        var taken = new HashSet<string>(existingTypes.Select(t => t.Declaration.Identifier.Text), StringComparer.Ordinal);
        var rename = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (BaseTypeDeclarationSyntax type in generatedTypes)
        {
            string name = type.Identifier.Text;
            rename[name] = !generatedKeys.TryGetValue(type, out string? key) ? Naming.Unique(name, taken)
                : byKey.TryGetValue(key, out var match) ? match.Declaration.Identifier.Text
                : handWritten.TryGetValue(key, out BaseTypeDeclarationSyntax? own) ? own.Identifier.Text
                : Naming.Unique(name, taken);
        }

        generated = (CompilationUnitSyntax)new TypeRenamer(rename).Visit(generated)!;
        generatedTypes = TopLevelTypes(generated).ToList();
        generatedKeys = ModelIdentity.TypeKeys(generatedTypes);
        HashSet<string> skipped = LeftOut(generatedTypes, generatedKeys, handWritten, byKey);
        generated = WithoutContextEntries(generated, generatedTypes, generatedKeys, skipped, existingTypes.Select(t => t.Declaration.Identifier.Text));
        generatedTypes = TopLevelTypes(generated).ToList();
        generatedKeys = ModelIdentity.TypeKeys(generatedTypes);
        _ownedNames = new HashSet<string>(rename.Values, StringComparer.Ordinal);
        _ownedNames.UnionWith(existingKeys.Keys.Select(t => t.Identifier.Text));
        ModelState state = CaptureState(generatedTypes, generatedKeys);
        var oblivious = new HashSet<string>(trees.Where(t => !HasNullableAnnotations(t.Value)).Select(t => t.Key), StringComparer.Ordinal);
        var valueTypes = ValueTypeNames(existingTypes.Select(t => t.Declaration).Concat(generatedTypes));

        // Matched types are merged; the others are new, or gone from the schema.
        var replacements = trees.Keys.ToDictionary(p => p, _ => new Dictionary<SyntaxNode, SyntaxNode>(), StringComparer.Ordinal);
        var newTypes = new List<(BaseTypeDeclarationSyntax Type, string? After)>();
        var matchedKeys = new HashSet<string>(StringComparer.Ordinal);
        string? previousKey = null;
        foreach (BaseTypeDeclarationSyntax type in generatedTypes)
        {
            string? key = generatedKeys.GetValueOrDefault(type);
            if (skipped.Contains(type.Identifier.Text))
            {
                continue; // (new types do not go next to the code's own ones)
            }

            if (key is not null && byKey.TryGetValue(key, out var match))
            {
                matchedKeys.Add(key);
                int changes = _changes.Count;
                _oblivious = oblivious.Contains(match.Path);
                _valueTypes = valueTypes;
                SyntaxNode merged = MergeType(match.Declaration, type, key);
                if (oblivious.Contains(match.Path))
                {
                    merged = WithoutReferenceNullability(merged, valueTypes);
                }

                if (merged.ToFullString() != match.Declaration.ToFullString())
                {
                    replacements[match.Path][match.Declaration] = merged;
                    if (_changes.Count == changes)
                    {
                        _changes.Add($"Updated {match.Declaration.Identifier.Text}.");
                    }
                }
            }
            else
            {
                newTypes.Add((type, previousKey));
                _changes.Add($"Added {Kind(type)} {type.Identifier.Text}.");
            }

            previousKey = key ?? previousKey;
        }

        foreach ((string path, BaseTypeDeclarationSyntax declaration) in existingTypes)
        {
            // (The context stays when it is no longer generated: --no-context leaves it to the code.)
            if (existingKeys.TryGetValue(declaration, out string? key) && !matchedKeys.Contains(key) && key != ModelIdentity.ContextKey && !IsObsolete(declaration))
            {
                replacements[path][declaration] = MarkObsolete(declaration, isMember: false);
                _changes.Add($"Marked {Kind(declaration)} {declaration.Identifier.Text} [Obsolete] (removed from the schema).");
            }
        }

        var changedTrees = new Dictionary<string, CompilationUnitSyntax>(StringComparer.Ordinal);
        foreach ((string path, CompilationUnitSyntax root) in trees)
        {
            Dictionary<SyntaxNode, SyntaxNode> map = replacements[path];
            if (map.Count > 0)
            {
                changedTrees[path] = root.ReplaceNodes(map.Keys, (original, _) => map[original]);
            }
        }

        // New types: into the single file, after the type that precedes them in the generated order; or files of their own.
        var results = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach ((BaseTypeDeclarationSyntax type, string? after) in newTypes)
        {
            if (newTypeFile is null)
            {
                string file = Path.Combine(directory, type.Identifier.Text + ".cs");
                if (existing.ContainsKey(file) || results.ContainsKey(file))
                {
                    file = Path.Combine(directory, type.Identifier.Text + ".xmlgen.cs");
                }

                results[file] = TypeFile(_options, _sources, _soap, type);
                continue;
            }

            CompilationUnitSyntax root = changedTrees.TryGetValue(newTypeFile, out CompilationUnitSyntax? changed)
                ? changed
                : trees.TryGetValue(newTypeFile, out CompilationUnitSyntax? original) ? original
                : ParseCompilationUnit(CSharpEmitter.FileStart(_options, _sources, _soap, _options.ActiveNamespaces.Count > 0 ? null : _options.Namespace));
            changedTrees[newTypeFile] = InsertType(root, oblivious.Contains(newTypeFile) ? WithoutReferenceNullability(type, valueTypes) : type, after, byNamespace: _options.ActiveNamespaces.Count > 0);
        }

        // The namespaces the code declares after the merge: a mapped namespace no file declares is not imported.
        var declared = new HashSet<string>(StringComparer.Ordinal);
        foreach ((string path, CompilationUnitSyntax tree) in trees)
        {
            declared.UnionWith(TopLevelTypes(changedTrees.TryGetValue(path, out CompilationUnitSyntax? now) ? now : tree).Select(NamespaceOf).OfType<string>());
        }

        foreach (CompilationUnitSyntax tree in changedTrees.Values)
        {
            declared.UnionWith(TopLevelTypes(tree).Select(NamespaceOf).OfType<string>());
        }

        if (newTypeFile is null)
        {
            declared.UnionWith(newTypes.Select(n => NamespaceOf(n.Item1)).OfType<string>());
        }

        foreach ((string path, CompilationUnitSyntax root) in changedTrees)
        {
            string text = EnsureUsings(root, declared).ToFullString();
            if (!existing.TryGetValue(path, out string? before) || before != text)
            {
                results[path] = text;
            }
        }

        return (results, state);
    }

    /// <summary>
    /// The generated types that are left out: those a hand-written type replaces, the message contracts of a hand-written
    /// service contract, and new types that only those use (as an adopted dotnet-svcutil contract and its wrappers).
    /// </summary>
    private HashSet<string> LeftOut(List<BaseTypeDeclarationSyntax> types, Dictionary<BaseTypeDeclarationSyntax, string> keys,
        Dictionary<string, BaseTypeDeclarationSyntax> handWritten, Dictionary<string, (string Path, BaseTypeDeclarationSyntax Declaration)> matched)
    {
        var skipped = new HashSet<string>(StringComparer.Ordinal);
        var skippedKeys = new List<string>();
        foreach (BaseTypeDeclarationSyntax type in types)
        {
            if (keys.TryGetValue(type, out string? key) && handWritten.ContainsKey(key) && key != ModelIdentity.ContextKey)
            {
                skipped.Add(type.Identifier.Text);
                skippedKeys.Add(key);
                if (_adopting)
                {
                    _changes.Add($"Kept the code's own {Kind(type)} {type.Identifier.Text} (not generated).");
                }
            }
        }

        foreach (BaseTypeDeclarationSyntax type in types)
        {
            if (keys.TryGetValue(type, out string? key) && skippedKeys.Any(k => key.StartsWith("M|" + k + "|", StringComparison.Ordinal)))
            {
                skipped.Add(type.Identifier.Text);
            }
        }

        if (skipped.Count == 0)
        {
            return skipped;
        }

        // Who uses whom (the context does not count: it lists everything).
        var users = types.ToDictionary(t => t.Identifier.Text, _ => new HashSet<string>(StringComparer.Ordinal), StringComparer.Ordinal);
        foreach (BaseTypeDeclarationSyntax type in types)
        {
            if (keys.GetValueOrDefault(type) == ModelIdentity.ContextKey)
            {
                continue;
            }

            foreach (IdentifierNameSyntax name in type.DescendantNodes().OfType<IdentifierNameSyntax>())
            {
                if (name.Identifier.Text != type.Identifier.Text && users.TryGetValue(name.Identifier.Text, out HashSet<string>? used))
                {
                    used.Add(type.Identifier.Text);
                }
            }
        }

        for (bool more = true; more;)
        {
            more = false;
            foreach (BaseTypeDeclarationSyntax type in types)
            {
                string name = type.Identifier.Text;
                string? key = keys.GetValueOrDefault(type);
                if (!skipped.Contains(name) && key != ModelIdentity.ContextKey && (key is null || !matched.ContainsKey(key)) &&
                    users[name].Count > 0 && users[name].All(skipped.Contains))
                {
                    skipped.Add(name);
                    more = true;
                }
            }
        }

        return skipped;
    }

    /// <summary>The generated context without the [XmlSerializable] entries of types that are left out (and not in the code).</summary>
    private static CompilationUnitSyntax WithoutContextEntries(CompilationUnitSyntax root, List<BaseTypeDeclarationSyntax> types,
        Dictionary<BaseTypeDeclarationSyntax, string> keys, HashSet<string> skipped, IEnumerable<string> existingNames)
    {
        BaseTypeDeclarationSyntax? context = types.FirstOrDefault(t => keys.GetValueOrDefault(t) == ModelIdentity.ContextKey);
        if (context is null || skipped.Count == 0)
        {
            return root;
        }

        var existing = new HashSet<string>(existingNames, StringComparer.Ordinal);
        var remove = context.AttributeLists.SelectMany(l => l.Attributes)
            .Where(a => ModelIdentity.AttributeName(a) == "XmlSerializable" && ModelIdentity.TypeOfArgument(a) is { } t && skipped.Contains(t) && !existing.Contains(t))
            .ToList();
        if (remove.Count == 0)
        {
            return root;
        }

        var lists = context.AttributeLists
            .Select(l => l.WithAttributes(SeparatedList(l.Attributes.Where(a => !remove.Contains(a)))))
            .Where(l => l.Attributes.Count > 0);
        return root.ReplaceNode(context, context.WithAttributeLists(List(lists)).WithLeadingTrivia(context.GetLeadingTrivia()));
    }

    /// <summary>Whether a file turns nullable annotations on (<c>#nullable enable</c> or <c>enable annotations</c>).</summary>
    private static bool HasNullableAnnotations(CompilationUnitSyntax root) =>
        root.DescendantTrivia().Any(t => t.GetStructure() is NullableDirectiveTriviaSyntax directive &&
            directive.SettingToken.IsKind(SyntaxKind.EnableKeyword) && !directive.TargetToken.IsKind(SyntaxKind.WarningsKeyword));

    private static readonly HashSet<string> s_valueTypes = new(StringComparer.Ordinal)
    {
        "DateTime", "DateOnly", "TimeOnly", "TimeSpan", "DateTimeOffset", "Guid", "Decimal", "BigInteger",
        "Int16", "Int32", "Int64", "UInt16", "UInt32", "UInt64", "Byte", "SByte", "Boolean", "Single", "Double", "Char",
    };

    /// <summary>The value types the code can name: the framework's above, and the enums and structs of the models.</summary>
    private static HashSet<string> ValueTypeNames(IEnumerable<BaseTypeDeclarationSyntax> types)
    {
        var names = new HashSet<string>(s_valueTypes, StringComparer.Ordinal);
        names.UnionWith(types.Where(t => t is EnumDeclarationSyntax or StructDeclarationSyntax).Select(t => t.Identifier.Text));
        return names;
    }

    /// <summary>
    /// <c>T?</c> as <c>T</c> for reference types: for a file without nullable annotations (xsd.exe and dotnet-svcutil code),
    /// where <c>string?</c> is a warning. Nullable value types stay.
    /// </summary>
    private static T WithoutReferenceNullability<T>(T node, HashSet<string> valueTypes)
        where T : SyntaxNode
    {
        var nullable = node.DescendantNodes().OfType<NullableTypeSyntax>().Where(n => n.ElementType switch
        {
            PredefinedTypeSyntax predefined => predefined.Keyword.Kind() is SyntaxKind.StringKeyword or SyntaxKind.ObjectKeyword,
            ArrayTypeSyntax => true,
            var other => !valueTypes.Contains(ModelIdentity.SimpleName(other)),
        }).ToList();
        return nullable.Count == 0 ? node : node.ReplaceNodes(nullable, (original, rewritten) => rewritten.ElementType.WithTriviaFrom(original));
    }

    /// <summary>A file of its own for a generated type: the file start and the type.</summary>
    internal static string TypeFile(XmlCodeGeneratorOptions options, IReadOnlyList<string> sources, bool soap, BaseTypeDeclarationSyntax type)
    {
        // In the type's own namespace (a generated block namespace, with namespace mappings), unindented.
        string ns = NamespaceOf(type) ?? options.Namespace;
        BaseTypeDeclarationSyntax plain = Adapt(type, Indentation(type), string.Empty, "\n");
        return CSharpEmitter.FileStart(options, sources, soap, ns) + "\n" + TrimLeadingBlankLines(plain.ToFullString()).TrimEnd() + "\n";
    }

    /// <summary>The namespace a type is declared in (file-scoped or block), or null at the top level.</summary>
    internal static string? NamespaceOf(SyntaxNode node) => node.Parent is BaseNamespaceDeclarationSyntax ns ? ns.Name.ToString() : null;

    /// <summary>The state of freshly generated code (what the next update compares the code with).</summary>
    public static ModelState CaptureState(string generatedCode)
    {
        List<BaseTypeDeclarationSyntax> types = TopLevelTypes(CSharpSyntaxTree.ParseText(generatedCode).GetCompilationUnitRoot()).ToList();
        return CaptureState(types, ModelIdentity.TypeKeys(types));
    }

    private static ModelState CaptureState(List<BaseTypeDeclarationSyntax> types, Dictionary<BaseTypeDeclarationSyntax, string> keys)
    {
        var state = new ModelState();
        foreach (BaseTypeDeclarationSyntax type in types)
        {
            if (!keys.TryGetValue(type, out string? key) || type is not TypeDeclarationSyntax declaration)
            {
                continue;
            }

            var members = new Dictionary<string, MemberState>(StringComparer.Ordinal);
            foreach ((string memberKey, MemberDeclarationSyntax member) in ModelIdentity.MemberKeys(declaration))
            {
                if (TypeOf(member) is { } memberType)
                {
                    members[memberKey] = new MemberState(memberType.ToString(), InitializerOf(member)?.Value.ToString());
                }
            }

            if (members.Count > 0)
            {
                state.Types[key] = members;
            }
        }

        return state;
    }

    // ------------------------------------------------------------------ types

    internal static IEnumerable<BaseTypeDeclarationSyntax> TopLevelTypes(CompilationUnitSyntax root) =>
        root.DescendantNodes(n => n is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax)
            .OfType<BaseTypeDeclarationSyntax>()
            .Where(t => t.Parent is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax);

    private static string Kind(BaseTypeDeclarationSyntax type) => type switch
    {
        EnumDeclarationSyntax => "enum",
        InterfaceDeclarationSyntax => "interface",
        _ => "class",
    };

    private SyntaxNode MergeType(BaseTypeDeclarationSyntax existing, BaseTypeDeclarationSyntax generated, string key)
    {
        string eol = EndOfLineOf(existing);
        string indent = Indentation(existing);
        if (existing.GetType() != generated.GetType())
        {
            _warnings.Add($"{existing.Identifier.Text} is now a{(generated is EnumDeclarationSyntax or InterfaceDeclarationSyntax ? "n" : string.Empty)} {Kind(generated)} in the schema; it was replaced.");
            return Adapt(generated, Indentation(generated), indent, eol).WithLeadingTrivia(existing.GetLeadingTrivia());
        }

        bool isContext = key == ModelIdentity.ContextKey;

        // Type attributes: the generator's replace their previous versions (and an [Obsolete] it added, now the type is back).
        bool Owned(AttributeSyntax a)
        {
            string name = ModelIdentity.AttributeName(a);
            return s_ownedTypeAttributes.Contains(name) || IsOwnObsolete(a) ||
                (isContext && name == "XmlSerializable" && ModelIdentity.TypeOfArgument(a) is { } t && _ownedNames.Contains(t));
        }

        BaseTypeDeclarationSyntax merged = WithOwnedAttributes(existing, Owned, generated.AttributeLists, indent, eol);
        switch (merged)
        {
            case EnumDeclarationSyntax enumType:
                return MergeEnum(enumType, (EnumDeclarationSyntax)generated, indent, eol);
            case TypeDeclarationSyntax type:
                var generatedType = (TypeDeclarationSyntax)generated;
                type = MergeModifiersAndBase(type, generatedType);
                return MergeMembers(type, generatedType, key, eol);
            default:
                return merged;
        }
    }

    private TypeDeclarationSyntax MergeModifiersAndBase(TypeDeclarationSyntax existing, TypeDeclarationSyntax generated)
    {
        // abstract follows the schema.
        bool shouldBeAbstract = generated.Modifiers.Any(SyntaxKind.AbstractKeyword);
        int abstractIndex = existing.Modifiers.IndexOf(SyntaxKind.AbstractKeyword);
        if (shouldBeAbstract && abstractIndex < 0)
        {
            int at = existing.Modifiers.IndexOf(SyntaxKind.PartialKeyword);
            at = at < 0 ? existing.Modifiers.Count : at;
            SyntaxToken token = Token(SyntaxKind.AbstractKeyword).WithTrailingTrivia(Space);
            SyntaxTokenList modifiers = existing.Modifiers;
            if (at == 0 && modifiers.Count > 0)
            {
                token = token.WithLeadingTrivia(modifiers[0].LeadingTrivia);
                modifiers = modifiers.Replace(modifiers[0], modifiers[0].WithLeadingTrivia());
            }

            existing = existing.WithModifiers(modifiers.Insert(at, token));
        }
        else if (!shouldBeAbstract && abstractIndex >= 0)
        {
            SyntaxTokenList modifiers = existing.Modifiers;
            SyntaxTriviaList leading = modifiers[abstractIndex].LeadingTrivia;
            modifiers = modifiers.RemoveAt(abstractIndex);
            if (abstractIndex < modifiers.Count && leading.Count > 0)
            {
                modifiers = modifiers.Replace(modifiers[abstractIndex], modifiers[abstractIndex].WithLeadingTrivia(leading));
            }

            existing = existing.WithModifiers(modifiers);
        }

        // The base class the schema says (xs:extension): replaces a generated base, before the interfaces of the code. A
        // collection data contract's base is its collection (List<T>, Dictionary<TKey, TValue>).
        BaseTypeSyntax? generatedBase = generated.BaseList?.Types.FirstOrDefault();
        var types = existing.BaseList?.Types.ToList() ?? [];
        bool collectionContract = existing.AttributeLists.SelectMany(l => l.Attributes).Any(a => ModelIdentity.AttributeName(a) == "CollectionDataContract");
        if (types.Count > 0 && (_ownedNames.Contains(ModelIdentity.SimpleName(types[0].Type)) || ModelIdentity.SimpleName(types[0].Type) == "XmlSerializerContext" ||
            (collectionContract && ModelIdentity.SimpleName(types[0].Type) is "List" or "Dictionary") ||
            (generatedBase is not null && types[0].Type.ToString() == generatedBase.Type.ToString())))
        {
            types.RemoveAt(0);
        }

        if (generatedBase is not null)
        {
            types.Insert(0, generatedBase);
        }

        if (types.Count == 0)
        {
            return existing.BaseList is { } removed
                ? existing.WithBaseList(null).WithIdentifier(existing.Identifier.WithTrailingTrivia(removed.GetTrailingTrivia()))
                : existing;
        }

        SyntaxTriviaList trailing = existing.BaseList?.GetTrailingTrivia() ?? existing.Identifier.TrailingTrivia;
        BaseListSyntax list = BaseList(
                Token(SyntaxKind.ColonToken).WithTrailingTrivia(Space),
                SeparatedList(types.Select(t => t.WithoutTrivia()), types.Skip(1).Select(_ => Token(SyntaxKind.CommaToken).WithTrailingTrivia(Space))))
            .WithTrailingTrivia(trailing);
        if (existing.BaseList is { } current && current.WithoutTrivia().ToString() == list.WithoutTrivia().ToString())
        {
            return existing;
        }

        return existing.WithIdentifier(existing.Identifier.WithTrailingTrivia(Space)).WithBaseList(list);
    }

    // ------------------------------------------------------------------ members

    private TypeDeclarationSyntax MergeMembers(TypeDeclarationSyntax existing, TypeDeclarationSyntax generated, string typeKey, string eol)
    {
        List<(string Key, MemberDeclarationSyntax Member)> existingMembers = ModelIdentity.MemberKeys(existing);
        List<(string Key, MemberDeclarationSyntax Member)> generatedMembers = ModelIdentity.MemberKeys(generated);
        var existingByKey = new Dictionary<string, MemberDeclarationSyntax>(StringComparer.Ordinal);
        foreach ((string key, MemberDeclarationSyntax member) in existingMembers)
        {
            existingByKey.TryAdd(key, member);
        }

        var generatedKeys = new HashSet<string>(generatedMembers.Select(m => m.Key), StringComparer.Ordinal);
        string memberIndent = existing.Members.Count > 0 ? Indentation(existing.Members[0]) : Indentation(existing) + "    ";
        string generatedIndent = generated.Members.Count > 0 ? Indentation(generated.Members[0]) : "    ";
        string typeName = existing.Identifier.Text;

        // Member names: matched members keep the code's names; new ones must not take an existing name. Choice identifiers
        // ([XmlChoiceIdentifier("name")]) refer to members by name.
        var taken = new HashSet<string>(StringComparer.Ordinal) { typeName };
        foreach (MemberDeclarationSyntax member in existing.Members)
        {
            if (MemberName(member) is { } name)
            {
                taken.Add(name);
            }
        }

        var memberNames = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach ((string key, MemberDeclarationSyntax member) in generatedMembers)
        {
            if (MemberName(member) is not { } name)
            {
                continue;
            }

            memberNames[name] = existingByKey.TryGetValue(key, out MemberDeclarationSyntax? match) && MemberName(match) is { } existingName
                ? existingName
                : member is MethodDeclarationSyntax ? name : Naming.Unique(name, taken);
        }

        var replaced = new Dictionary<MemberDeclarationSyntax, MemberDeclarationSyntax>();
        foreach ((string key, MemberDeclarationSyntax member) in generatedMembers)
        {
            if (existingByKey.TryGetValue(key, out MemberDeclarationSyntax? match))
            {
                MemberDeclarationSyntax merged = MergeMember(match, RenameChoiceIdentifier(member, memberNames), typeKey, key, $"{typeName}.{MemberName(match)}", eol);
                if (merged.ToFullString() != match.ToFullString())
                {
                    replaced[match] = merged;
                    _changes.Add($"Updated {typeName}.{MemberName(match)}.");
                }
            }
        }

        foreach ((string key, MemberDeclarationSyntax member) in existingMembers)
        {
            if (!generatedKeys.Contains(key) && !replaced.ContainsKey(member))
            {
                replaced[member] = MarkObsolete(member, isMember: true);
                _changes.Add($"Marked {typeName}.{MemberName(member)} [Obsolete] (removed from the schema).");
            }
        }

        var list = existing.Members.Select(m => replaced.TryGetValue(m, out MemberDeclarationSyntax? r) ? r : m).ToList();
        for (int g = 0; g < generatedMembers.Count; g++)
        {
            (string key, MemberDeclarationSyntax member) = generatedMembers[g];
            if (existingByKey.ContainsKey(key))
            {
                continue;
            }

            MemberDeclarationSyntax added = RenameMember(RenameChoiceIdentifier(member, memberNames), memberNames);
            added = Adapt(added, generatedIndent, memberIndent, eol);

            // After the member that precedes it in the generated order, else before the one that follows it.
            string?[] keys = ModelIdentity.MemberKeyArray(list);
            int position = -1;
            for (int p = g - 1; p >= 0 && position < 0; p--)
            {
                int at = Array.IndexOf(keys, generatedMembers[p].Key);
                position = at < 0 ? -1 : at + 1;
            }

            for (int n = g + 1; n < generatedMembers.Count && position < 0; n++)
            {
                position = Array.IndexOf(keys, generatedMembers[n].Key);
            }

            list.Insert(position < 0 ? list.Count : position, added);
            _changes.Add($"Added {typeName}.{MemberName(added)}.");
        }

        return existing.WithMembers(List(list));
    }

    private MemberDeclarationSyntax MergeMember(MemberDeclarationSyntax existing, MemberDeclarationSyntax generated, string typeKey, string memberKey, string what, string eol)
    {
        string indent = Indentation(existing);
        bool generatedIgnores = generated.AttributeLists.SelectMany(l => l.Attributes).Any(a => ModelIdentity.AttributeName(a) == "XmlIgnore");
        bool Owned(AttributeSyntax a)
        {
            string name = ModelIdentity.AttributeName(a);
            return s_ownedMemberAttributes.Contains(name) || (generatedIgnores && name == "XmlIgnore");
        }

        MemberDeclarationSyntax merged = WithOwnedAttributes(existing, Owned, generated.AttributeLists, indent, eol);

        switch (merged)
        {
            case MethodDeclarationSyntax method when generated is MethodDeclarationSyntax generatedMethod:
                return method
                    .WithReturnType(generatedMethod.ReturnType.WithTriviaFrom(method.ReturnType))
                    .WithParameterList(generatedMethod.ParameterList.WithTriviaFrom(method.ParameterList));
            case FieldDeclarationSyntax field when field.Modifiers.Any(SyntaxKind.ConstKeyword):
                if (generated is not FieldDeclarationSyntax generatedField || generatedField.Declaration.Variables[0].Initializer is not { } value)
                {
                    return field;
                }

                VariableDeclaratorSyntax variable = field.Declaration.Variables[0];
                EqualsValueClauseSyntax updated = variable.Initializer is { } old ? old.WithValue(value.Value.WithTriviaFrom(old.Value)) : value;
                return field.WithDeclaration(field.Declaration.WithVariables(SingletonSeparatedList(variable.WithInitializer(updated))));
        }

        if (TypeOf(merged) is not { } existingType || TypeOf(generated) is not { } generatedType)
        {
            return merged;
        }

        // The type: the schema's, unless the code changed it and the schema did not (the state says what was generated).
        string code = Comparable(existingType);
        string schema = Comparable(generatedType);
        MemberState? last = _previous?.Find(typeKey, memberKey);
        if (last is not null && _oblivious)
        {
            last = last with { Type = Comparable(ParseTypeName(last.Type)) };
        }

        bool takeSchema;
        if (code == schema)
        {
            takeSchema = true;
        }
        else if (last is null)
        {
            takeSchema = false;
            if (_adopting)
            {
                KeptCodeTypes++; // adopted code: its types (arrays, ...) are kept, and recorded as the code's from now on
            }
            else
            {
                _warnings.Add($"{what}: kept the type '{code}' of the code (the schema gives '{schema}'; there is no record of the last generation).");
            }
        }
        else if (code == last.Type)
        {
            takeSchema = true; // the schema changed it
        }
        else if (schema == last.Type)
        {
            takeSchema = false; // the code changed it
        }
        else
        {
            takeSchema = true;
            _warnings.Add($"{what}: the schema changed the type to '{schema}'; the type '{code}' of the code was replaced.");
        }

        if (!takeSchema)
        {
            return merged;
        }

        merged = WithType(merged, generatedType.WithTriviaFrom(existingType));

        // The initializer: the schema's (a new default value), unless the code changed it.
        string? codeInitializer = InitializerOf(merged)?.Value.ToString();
        string? schemaInitializer = InitializerOf(generated)?.Value.ToString();
        bool keepCode = code == schema && codeInitializer != schemaInitializer && (last is null || codeInitializer != last.Initializer);
        return keepCode ? merged : WithInitializer(merged, InitializerOf(generated), eol);
    }

    private static string? MemberName(MemberDeclarationSyntax member) => member switch
    {
        PropertyDeclarationSyntax property => property.Identifier.Text,
        FieldDeclarationSyntax field => field.Declaration.Variables[0].Identifier.Text,
        MethodDeclarationSyntax method => method.Identifier.Text,
        EnumMemberDeclarationSyntax value => value.Identifier.Text,
        _ => null,
    };

    internal static TypeSyntax? TypeOf(MemberDeclarationSyntax member) => member switch
    {
        PropertyDeclarationSyntax property => property.Type,
        FieldDeclarationSyntax field when !field.Modifiers.Any(SyntaxKind.ConstKeyword) => field.Declaration.Type,
        _ => null,
    };

    internal static EqualsValueClauseSyntax? InitializerOf(MemberDeclarationSyntax member) => member switch
    {
        PropertyDeclarationSyntax property => property.Initializer,
        FieldDeclarationSyntax field => field.Declaration.Variables[0].Initializer,
        _ => null,
    };

    private static MemberDeclarationSyntax WithType(MemberDeclarationSyntax member, TypeSyntax type) => member switch
    {
        PropertyDeclarationSyntax property => property.WithType(type),
        FieldDeclarationSyntax field => field.WithDeclaration(field.Declaration.WithType(type)),
        _ => member,
    };

    private static MemberDeclarationSyntax WithInitializer(MemberDeclarationSyntax member, EqualsValueClauseSyntax? initializer, string eol)
    {
        switch (member)
        {
            case PropertyDeclarationSyntax property:
                if (property.AccessorList is not { } accessors || accessors.Accessors.Any(a => a.Body is not null || a.ExpressionBody is not null))
                {
                    return property; // not an auto-property: no initializer
                }

                if (initializer is null)
                {
                    return property.Initializer is null
                        ? property
                        : property.WithInitializer(null).WithSemicolonToken(default).WithAccessorList(accessors.WithTrailingTrivia(property.SemicolonToken.TrailingTrivia));
                }

                if (property.Initializer is { } old)
                {
                    return old.Value.ToString() == initializer.Value.ToString()
                        ? property
                        : property.WithInitializer(old.WithValue(initializer.Value.WithTriviaFrom(old.Value)));
                }

                SyntaxTriviaList trailing = accessors.GetTrailingTrivia();
                return property
                    .WithAccessorList(accessors.WithTrailingTrivia(Space))
                    .WithInitializer(EqualsValueClause(Token(SyntaxKind.EqualsToken).WithTrailingTrivia(Space), initializer.Value.WithoutTrivia()))
                    .WithSemicolonToken(Token(SyntaxKind.SemicolonToken).WithTrailingTrivia(trailing.Count > 0 ? trailing : TriviaList(EndOfLine(eol))));
            case FieldDeclarationSyntax field:
                VariableDeclaratorSyntax variable = field.Declaration.Variables[0];
                if (variable.Initializer?.Value.ToString() == initializer?.Value.ToString())
                {
                    return field;
                }

                VariableDeclaratorSyntax updated = initializer is null
                    ? variable.WithInitializer(null).WithIdentifier(variable.Identifier.WithTrailingTrivia())
                    : variable.WithIdentifier(variable.Identifier.WithTrailingTrivia(Space))
                        .WithInitializer(EqualsValueClause(Token(SyntaxKind.EqualsToken).WithTrailingTrivia(Space), initializer.Value.WithoutTrivia()));
                return field.WithDeclaration(field.Declaration.WithVariables(SingletonSeparatedList(updated)));
            default:
                return member;
        }
    }

    /// <summary>The generated [XmlChoiceIdentifier("name")] with the member name the code uses.</summary>
    private static MemberDeclarationSyntax RenameChoiceIdentifier(MemberDeclarationSyntax member, Dictionary<string, string> names)
    {
        var rewrites = new Dictionary<SyntaxNode, SyntaxNode>();
        foreach (AttributeSyntax attribute in member.AttributeLists.SelectMany(l => l.Attributes))
        {
            if (ModelIdentity.AttributeName(attribute) == "XmlChoiceIdentifier" &&
                attribute.ArgumentList?.Arguments.FirstOrDefault()?.Expression is LiteralExpressionSyntax literal &&
                names.TryGetValue(literal.Token.ValueText, out string? name) && name != literal.Token.ValueText)
            {
                rewrites[literal] = LiteralExpression(SyntaxKind.StringLiteralExpression, Literal(name)).WithTriviaFrom(literal);
            }
        }

        return rewrites.Count == 0 ? member : member.ReplaceNodes(rewrites.Keys, (original, _) => rewrites[original]);
    }

    private static MemberDeclarationSyntax RenameMember(MemberDeclarationSyntax member, Dictionary<string, string> names)
    {
        if (MemberName(member) is not { } name || !names.TryGetValue(name, out string? newName) || newName == name)
        {
            return member;
        }

        return member switch
        {
            PropertyDeclarationSyntax property => property.WithIdentifier(Identifier(newName).WithTriviaFrom(property.Identifier)),
            FieldDeclarationSyntax field => field.WithDeclaration(field.Declaration.WithVariables(SingletonSeparatedList(
                field.Declaration.Variables[0].WithIdentifier(Identifier(newName).WithTriviaFrom(field.Declaration.Variables[0].Identifier))))),
            _ => member,
        };
    }

    // ------------------------------------------------------------------ enums

    private EnumDeclarationSyntax MergeEnum(EnumDeclarationSyntax existing, EnumDeclarationSyntax generated, string typeIndent, string eol)
    {
        var existingKeys = new HashSet<string>(existing.Members.Select(ModelIdentity.EnumMemberKey), StringComparer.Ordinal);
        var generatedKeys = new HashSet<string>(generated.Members.Select(ModelIdentity.EnumMemberKey), StringComparer.Ordinal);
        string valueIndent = existing.Members.Count > 0 ? Indentation(existing.Members[0]) : typeIndent + "    ";
        string generatedIndent = generated.Members.Count > 0 ? Indentation(generated.Members[0]) : "    ";
        var taken = new HashSet<string>(existing.Members.Select(m => m.Identifier.Text), StringComparer.Ordinal);
        bool changed = false;

        var list = new List<EnumMemberDeclarationSyntax>();
        foreach (EnumMemberDeclarationSyntax value in existing.Members)
        {
            if (!generatedKeys.Contains(ModelIdentity.EnumMemberKey(value)) && !IsObsolete(value))
            {
                list.Add((EnumMemberDeclarationSyntax)MarkObsolete(value, isMember: false));
                _changes.Add($"Marked {existing.Identifier.Text}.{value.Identifier.Text} [Obsolete] (removed from the schema).");
                changed = true;
            }
            else
            {
                list.Add(value);
            }
        }

        // The code's values stay as they are (the key is the XML value); the schema's new ones go after their predecessors.
        EnumMemberDeclarationSyntax[] generatedValues = generated.Members.ToArray();
        for (int g = 0; g < generatedValues.Length; g++)
        {
            if (existingKeys.Contains(ModelIdentity.EnumMemberKey(generatedValues[g])))
            {
                continue;
            }

            EnumMemberDeclarationSyntax added = generatedValues[g];
            string name = Naming.Unique(added.Identifier.Text, taken);
            if (name != added.Identifier.Text)
            {
                added = added.WithIdentifier(Identifier(name).WithTriviaFrom(added.Identifier));
            }

            added = Adapt(added, generatedIndent, valueIndent, eol);
            int position = list.Count;
            for (int p = g - 1; p >= 0; p--)
            {
                string previous = ModelIdentity.EnumMemberKey(generatedValues[p]);
                int at = list.FindIndex(v => ModelIdentity.EnumMemberKey(v) == previous);
                if (at >= 0)
                {
                    position = at + 1;
                    break;
                }
            }

            list.Insert(position, added);
            _changes.Add($"Added {existing.Identifier.Text}.{added.Identifier.Text}.");
            changed = true;
        }

        if (!changed)
        {
            return existing;
        }

        var separators = list.Select(_ => Token(SyntaxKind.CommaToken).WithTrailingTrivia(EndOfLine(eol)));
        return existing.WithMembers(SeparatedList(list.Select(v => v.WithTrailingTrivia()), separators));
    }

    // ------------------------------------------------------------------ obsolete, attributes and trivia

    private static bool IsOwnObsolete(AttributeSyntax attribute) =>
        ModelIdentity.AttributeName(attribute) == "Obsolete" &&
        attribute.ArgumentList?.Arguments.FirstOrDefault()?.Expression is LiteralExpressionSyntax { Token.ValueText: var text } &&
        text.StartsWith("Removed from the schema", StringComparison.Ordinal);

    private static bool IsObsolete(MemberDeclarationSyntax member) =>
        member.AttributeLists.SelectMany(l => l.Attributes).Any(a => ModelIdentity.AttributeName(a) == "Obsolete");

    /// <summary>[Obsolete] (and, for a member, [XmlIgnore] in place of its mapping attributes): it maps to nothing any more.</summary>
    private static MemberDeclarationSyntax MarkObsolete(MemberDeclarationSyntax member, bool isMember)
    {
        string eol = EndOfLineOf(member);
        string indent = Indentation(member);
        var lists = new List<AttributeListSyntax> { AttributeList(SingletonSeparatedList(ParseAttribute($"Obsolete({Naming.Literal(ObsoleteMessage)})"))) };
        Func<AttributeSyntax, bool> owned = _ => false;
        if (isMember)
        {
            if (member is not MethodDeclarationSyntax) // [XmlIgnore] is for properties and fields, not contract methods
            {
                lists.Add(AttributeList(SingletonSeparatedList(ParseAttribute("XmlIgnore"))));
            }

            owned = a => s_ownedMemberAttributes.Contains(ModelIdentity.AttributeName(a)) || ModelIdentity.AttributeName(a) == "XmlIgnore";
        }

        return WithOwnedAttributes(member, owned, List(lists), indent, eol);
    }

    private static AttributeSyntax ParseAttribute(string text) =>
        ParseCompilationUnit($"[{text}] class C {{ }}").Members[0].AttributeLists[0].Attributes[0];

    /// <summary>
    /// The member with its owned attributes (those <paramref name="owned"/> says) replaced by <paramref name="replacement"/>,
    /// at the place of the first one removed (else first); the other attributes and the leading comments are kept.
    /// </summary>
    private static T WithOwnedAttributes<T>(T member, Func<AttributeSyntax, bool> owned, SyntaxList<AttributeListSyntax> replacement, string indent, string eol)
        where T : MemberDeclarationSyntax
    {
        var lists = new List<AttributeListSyntax>();
        int insertAt = -1;
        foreach (AttributeListSyntax list in member.AttributeLists)
        {
            var kept = list.Attributes.Where(a => !owned(a)).ToList();
            if (kept.Count < list.Attributes.Count && insertAt < 0)
            {
                insertAt = lists.Count;
            }

            if (kept.Count > 0)
            {
                lists.Add(kept.Count == list.Attributes.Count ? list : list.WithAttributes(SeparatedList(kept)));
            }
        }

        lists.InsertRange(insertAt < 0 ? 0 : insertAt, replacement);
        string before = string.Concat(member.AttributeLists.Select(l => l.WithoutTrivia().ToString() + "\n"));
        string after = string.Concat(lists.Select(l => l.WithoutTrivia().ToString() + "\n"));
        if (before == after)
        {
            return member;
        }

        // Each list on a line of its own; the member's leading comments before the first one.
        SyntaxTriviaList leading = member.GetLeadingTrivia();
        SyntaxTriviaList indentation = indent.Length == 0 ? default : TriviaList(Whitespace(indent));
        var normalized = lists.Select(l => l.WithoutTrivia().WithLeadingTrivia(indentation).WithTrailingTrivia(EndOfLine(eol))).ToList();
        SyntaxToken first = FirstTokenAfterAttributes(member);
        T result = member.ReplaceToken(first, first.WithLeadingTrivia(indentation));
        result = (T)result.WithAttributeLists(List(normalized));
        return result.WithLeadingTrivia(leading);
    }

    private static SyntaxToken FirstTokenAfterAttributes(MemberDeclarationSyntax member)
    {
        foreach (SyntaxToken token in member.DescendantTokens())
        {
            if (!token.Parent!.AncestorsAndSelf().OfType<AttributeListSyntax>().Any())
            {
                return token;
            }
        }

        return member.GetFirstToken();
    }

    /// <summary>The indentation of a node: the whitespace before it on its line.</summary>
    private static string Indentation(SyntaxNode node)
    {
        SyntaxTriviaList trivia = node.GetLeadingTrivia();
        for (int i = trivia.Count - 1; i >= 0; i--)
        {
            if (trivia[i].IsKind(SyntaxKind.WhitespaceTrivia))
            {
                return trivia[i].ToString();
            }

            if (trivia[i].IsKind(SyntaxKind.EndOfLineTrivia) || trivia[i].HasStructure)
            {
                break;
            }
        }

        return string.Empty;
    }

    private static string EndOfLineOf(SyntaxNode node)
    {
        SyntaxNode root = node.SyntaxTree?.GetRoot() ?? node;
        return root.ToFullString().Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
    }

    /// <summary>
    /// A generated node for another place: re-indented from <paramref name="from"/> to <paramref name="to"/> (generated code
    /// indents with 4 spaces per level) and with the line ends of the file.
    /// </summary>
    private static T Adapt<T>(T node, string from, string to, string eol)
        where T : SyntaxNode
    {
        if (from == to && eol == "\n")
        {
            return node;
        }

        int delta = to.Length - from.Length;
        string[] lines = node.ToFullString().Replace("\r\n", "\n").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            if (line.Trim().Length == 0)
            {
                lines[i] = string.Empty;
            }
            else if (delta > 0)
            {
                lines[i] = new string(' ', delta) + line;
            }
            else if (delta < 0)
            {
                int remove = 0;
                while (remove < -delta && remove < line.Length && line[remove] == ' ')
                {
                    remove++;
                }

                lines[i] = line.Substring(remove);
            }
        }

        string text = string.Join(eol, lines);
        SyntaxNode parsed = node switch
        {
            EnumMemberDeclarationSyntax => ParseCompilationUnit("enum E" + eol + "{" + eol + text + eol + "}").DescendantNodes().OfType<EnumMemberDeclarationSyntax>().First(),
            BaseTypeDeclarationSyntax => ParseCompilationUnit(text).Members[0],
            MemberDeclarationSyntax => ParseCompilationUnit("class C" + eol + "{" + eol + text + eol + "}").DescendantNodes().OfType<TypeDeclarationSyntax>().First().Members[0],
            _ => node,
        };

        return (T)parsed;
    }

    private static string TrimLeadingBlankLines(string text)
    {
        int start = 0;
        while (true)
        {
            int newline = text.IndexOf('\n', start);
            if (newline < 0 || text.Substring(start, newline - start).Trim().Length > 0)
            {
                return text.Substring(start);
            }

            start = newline + 1;
        }
    }

    /// <summary>Inserts a new type after the type <paramref name="afterKey"/> of the file (else before its first type).</summary>
    private static CompilationUnitSyntax InsertType(CompilationUnitSyntax root, BaseTypeDeclarationSyntax type, string? afterKey, bool byNamespace = false)
    {
        // With namespace mappings, among the types of its own namespace (without, wherever the file's types are).
        string? ns = byNamespace ? NamespaceOf(type) : null;
        List<BaseTypeDeclarationSyntax> all = TopLevelTypes(root).ToList();
        Dictionary<BaseTypeDeclarationSyntax, string> keys = ModelIdentity.TypeKeys(all);
        List<BaseTypeDeclarationSyntax> types = ns is null ? all : all.Where(t => NamespaceOf(t) == ns).ToList();
        BaseTypeDeclarationSyntax? anchor = afterKey is null ? null : types.FirstOrDefault(t => keys.GetValueOrDefault(t) == afterKey);
        string eol = EndOfLineOf(root);
        string from = Indentation(type);
        if (types.Count == 0 && ns is not null)
        {
            return InsertIntoNamespace(root, type, ns, from, eol);
        }

        string indent = types.Count > 0 ? Indentation(types[0]) : string.Empty;
        BaseTypeDeclarationSyntax member = Adapt(type, from, indent, eol);

        if (anchor?.Parent is BaseNamespaceDeclarationSyntax anchorNamespace)
        {
            return root.ReplaceNode(anchorNamespace, anchorNamespace.WithMembers(anchorNamespace.Members.Insert(anchorNamespace.Members.IndexOf(anchor) + 1, member)));
        }

        if (anchor is not null)
        {
            return root.WithMembers(root.Members.Insert(root.Members.IndexOf(anchor) + 1, member));
        }

        // First (it precedes every existing type in the generated order).
        BaseTypeDeclarationSyntax? firstType = types.FirstOrDefault();
        if (firstType?.Parent is BaseNamespaceDeclarationSyntax firstNamespace)
        {
            return root.ReplaceNode(firstNamespace, firstNamespace.WithMembers(firstNamespace.Members.Insert(firstNamespace.Members.IndexOf(firstType), member)));
        }

        if (firstType is not null)
        {
            return root.WithMembers(root.Members.Insert(root.Members.IndexOf(firstType), member));
        }

        return root.Members.FirstOrDefault() is BaseNamespaceDeclarationSyntax only
            ? root.ReplaceNode(only, only.WithMembers(only.Members.Add(member)))
            : root.WithMembers(root.Members.Add(member));
    }

    /// <summary>
    /// Inserts a type of a namespace the file has no types of: into that namespace's declaration, else into a new block
    /// namespace. A file with a file-scoped namespace cannot hold a second one.
    /// </summary>
    private static CompilationUnitSyntax InsertIntoNamespace(CompilationUnitSyntax root, BaseTypeDeclarationSyntax type, string ns, string from, string eol)
    {
        BaseNamespaceDeclarationSyntax? declaration = root.Members.OfType<BaseNamespaceDeclarationSyntax>().FirstOrDefault(n => n.Name.ToString() == ns);
        if (declaration is not null)
        {
            string indent = declaration is NamespaceDeclarationSyntax ? Indentation(declaration) + "    " : string.Empty;
            return root.ReplaceNode(declaration, declaration.WithMembers(declaration.Members.Add(Adapt(type, from, indent, eol))));
        }

        if (root.Members.OfType<FileScopedNamespaceDeclarationSyntax>().Any())
        {
            throw new XmlCodeGenerationException(
                $"The type '{type.Identifier.Text}' is generated in the C# namespace '{ns}', which this file (with a file-scoped namespace) cannot hold: " +
                "regenerate with --overwrite, or use one file per type (--layout per-type).");
        }

        BaseTypeDeclarationSyntax member = Adapt(type, from, "    ", eol);
        var block = (NamespaceDeclarationSyntax)ParseCompilationUnit($"{eol}namespace {ns}{eol}{{{eol}}}{eol}").Members[0];
        return root.WithMembers(root.Members.Add(block.WithMembers(block.Members.Add(member))));
    }

    /// <summary>Adds the usings generated code needs that the file does not have.</summary>
    private CompilationUnitSyntax EnsureUsings(CompilationUnitSyntax root, HashSet<string> declared)
    {
        var present = new HashSet<string>(root.Usings.Select(u => u.Name?.ToString() ?? string.Empty), StringComparer.Ordinal);
        foreach (BaseNamespaceDeclarationSyntax ns in root.Members.OfType<BaseNamespaceDeclarationSyntax>())
        {
            present.UnionWith(ns.Usings.Select(u => u.Name?.ToString() ?? string.Empty));
        }

        var fileNamespaces = new HashSet<string>(root.Members.OfType<FileScopedNamespaceDeclarationSyntax>().Select(n => n.Name.ToString()), StringComparer.Ordinal);
        var missing = CSharpEmitter.Usings(_options, _soap)
            .Where(u => !present.Contains(u) && !fileNamespaces.Contains(u) && (!_options.ActiveNamespaces.Contains(u) || declared.Contains(u)))
            .ToList();
        if (missing.Count == 0)
        {
            return root;
        }

        string eol = EndOfLineOf(root);
        return root.AddUsings(missing.Select(u => UsingDirective(ParseName(u))
            .WithUsingKeyword(Token(SyntaxKind.UsingKeyword).WithTrailingTrivia(Space))
            .WithTrailingTrivia(EndOfLine(eol))).ToArray());
    }

    /// <summary>Renames the generated types (declarations and references, also in documentation) to the names the code uses.</summary>
    private sealed class TypeRenamer(Dictionary<string, string> names) : CSharpSyntaxRewriter(visitIntoStructuredTrivia: true)
    {
        public override SyntaxNode? VisitIdentifierName(IdentifierNameSyntax node)
        {
            // Not the member of a member access or of a qualified name (Kind.Book is the value Book, not the type Book).
            bool isMemberPart = node.Parent switch
            {
                MemberAccessExpressionSyntax access => access.Name == node,
                QualifiedNameSyntax qualified => qualified.Right == node,
                NameMemberCrefSyntax { Parent: QualifiedCrefSyntax } => true, // <see cref="Type.Member"/>
                _ => false,
            };

            return !isMemberPart && names.TryGetValue(node.Identifier.Text, out string? name) && name != node.Identifier.Text
                ? node.WithIdentifier(Identifier(node.Identifier.LeadingTrivia, name, node.Identifier.TrailingTrivia))
                : base.VisitIdentifierName(node);
        }

        public override SyntaxNode? VisitClassDeclaration(ClassDeclarationSyntax node) =>
            Rename((ClassDeclarationSyntax)base.VisitClassDeclaration(node)!, node.Identifier.Text);

        public override SyntaxNode? VisitInterfaceDeclaration(InterfaceDeclarationSyntax node) =>
            Rename((InterfaceDeclarationSyntax)base.VisitInterfaceDeclaration(node)!, node.Identifier.Text);

        public override SyntaxNode? VisitEnumDeclaration(EnumDeclarationSyntax node)
        {
            var visited = (EnumDeclarationSyntax)base.VisitEnumDeclaration(node)!;
            return names.TryGetValue(node.Identifier.Text, out string? name) && name != node.Identifier.Text
                ? visited.WithIdentifier(Identifier(visited.Identifier.LeadingTrivia, name, visited.Identifier.TrailingTrivia))
                : visited;
        }

        private T Rename<T>(T node, string original)
            where T : TypeDeclarationSyntax =>
            names.TryGetValue(original, out string? name) && name != original
                ? (T)node.WithIdentifier(Identifier(node.Identifier.LeadingTrivia, name, node.Identifier.TrailingTrivia))
                : node;
    }
}

/// <summary>What was generated last time: per type key, per member key, the member's type and initializer.</summary>
internal sealed class ModelState
{
    private static readonly JsonSerializerOptions s_json = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // List<T> as written
    };

    public Dictionary<string, Dictionary<string, MemberState>> Types { get; set; } = new(StringComparer.Ordinal);

    public MemberState? Find(string typeKey, string memberKey) =>
        Types.TryGetValue(typeKey, out var members) && members.TryGetValue(memberKey, out MemberState? state) ? state : null;

    public string Serialize() => JsonSerializer.Serialize(this, s_json) + "\n";

    public static ModelState? Deserialize(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<ModelState>(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

internal sealed record MemberState(string Type, string? Initializer);
