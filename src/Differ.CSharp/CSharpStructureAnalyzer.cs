using Differ.Core;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Differ.CSharp;

public sealed class CSharpStructureAnalyzer : IStructureAnalyzer
{
    public IReadOnlyList<CodeSymbol> Analyze(string path, string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source, path: path);
        var root = tree.GetCompilationUnitRoot();
        var symbols = new List<CodeSymbol>();

        foreach (var type in root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
        {
            var typeName = GetTypeName(type);
            var typeId = string.Join(".", GetContainerNames(type).Append(type.Identifier.ValueText));
            symbols.Add(CreateSymbol(type, GetSymbolKind(type), typeId, typeName, path, tree));

            if (type is not TypeDeclarationSyntax typeWithMembers)
            {
                continue;
            }

            foreach (var member in typeWithMembers.Members)
            {
                switch (member)
                {
                    case MethodDeclarationSyntax method:
                        AddMethod(symbols, method, typeId, path, tree);
                        break;
                    case ConstructorDeclarationSyntax constructor:
                        AddConstructor(symbols, constructor, typeId, path, tree);
                        break;
                    case PropertyDeclarationSyntax property:
                        AddProperty(symbols, property, typeId, path, tree);
                        break;
                    case FieldDeclarationSyntax field:
                        AddFields(symbols, field, typeId, path, tree);
                        break;
                }
            }
        }

        return symbols
            .GroupBy(symbol => symbol.Id, StringComparer.Ordinal)
            .Select(group => group.First())
            .OrderBy(symbol => symbol.Id, StringComparer.Ordinal)
            .ToArray();
    }

    private static void AddMethod(
        List<CodeSymbol> symbols,
        MethodDeclarationSyntax method,
        string typeId,
        string path,
        SyntaxTree tree)
    {
        var parameters = GetParameters(method.ParameterList);
        var id = $"{typeId}.{method.Identifier.ValueText}({parameters})";
        var displayName = $"{typeId}.{method.Identifier.ValueText}({parameters})";
        symbols.Add(CreateSymbol(method, CodeSymbolKind.Method, id, displayName, path, tree));
    }

    private static void AddConstructor(
        List<CodeSymbol> symbols,
        ConstructorDeclarationSyntax constructor,
        string typeId,
        string path,
        SyntaxTree tree)
    {
        var parameters = GetParameters(constructor.ParameterList);
        var id = $"{typeId}.ctor({parameters})";
        var displayName = $"{typeId}.ctor({parameters})";
        symbols.Add(CreateSymbol(constructor, CodeSymbolKind.Constructor, id, displayName, path, tree));
    }

    private static void AddProperty(
        List<CodeSymbol> symbols,
        PropertyDeclarationSyntax property,
        string typeId,
        string path,
        SyntaxTree tree)
    {
        var id = $"{typeId}.{property.Identifier.ValueText}";
        var displayName = $"{typeId}.{property.Identifier.ValueText}";
        symbols.Add(CreateSymbol(property, CodeSymbolKind.Property, id, displayName, path, tree));
    }

    private static void AddFields(
        List<CodeSymbol> symbols,
        FieldDeclarationSyntax field,
        string typeId,
        string path,
        SyntaxTree tree)
    {
        foreach (var variable in field.Declaration.Variables)
        {
            var id = $"{typeId}.{variable.Identifier.ValueText}";
            var displayName = $"{typeId}.{variable.Identifier.ValueText}";
            symbols.Add(CreateSymbol(field, CodeSymbolKind.Field, id, displayName, path, tree));
        }
    }

    private static CodeSymbol CreateSymbol(
        SyntaxNode node,
        CodeSymbolKind kind,
        string id,
        string displayName,
        string path,
        SyntaxTree tree)
    {
        var lineSpan = tree.GetLineSpan(node.Span);
        var source = Dedent(node.ToFullString());
        return new CodeSymbol(
            id,
            kind,
            displayName,
            path,
            lineSpan.StartLinePosition.Line + 1,
            source,
            Normalize(node));
    }

    private static string GetParameters(BaseParameterListSyntax parameterList)
    {
        return string.Join(
            ",",
            parameterList.Parameters.Select(parameter =>
                parameter.Type?.ToString().Trim() ?? "var"));
    }

    private static IEnumerable<string> GetContainerNames(SyntaxNode node)
    {
        var names = new Stack<string>();

        for (var current = node.Parent; current is not null; current = current.Parent)
        {
            switch (current)
            {
                case BaseTypeDeclarationSyntax type:
                    names.Push(type.Identifier.ValueText);
                    break;
                case NamespaceDeclarationSyntax namespaceDeclaration:
                    names.Push(namespaceDeclaration.Name.ToString());
                    break;
                case FileScopedNamespaceDeclarationSyntax fileScopedNamespace:
                    names.Push(fileScopedNamespace.Name.ToString());
                    break;
            }
        }

        return names;
    }

    private static string GetTypeName(BaseTypeDeclarationSyntax type)
    {
        var prefix = type switch
        {
            ClassDeclarationSyntax => "class",
            InterfaceDeclarationSyntax => "interface",
            RecordDeclarationSyntax => "record",
            StructDeclarationSyntax => "struct",
            EnumDeclarationSyntax => "enum",
            _ => "type"
        };

        return $"{prefix} {string.Join(".", GetContainerNames(type).Append(type.Identifier.ValueText))}";
    }

    private static CodeSymbolKind GetSymbolKind(BaseTypeDeclarationSyntax type) => type switch
    {
        ClassDeclarationSyntax => CodeSymbolKind.Class,
        InterfaceDeclarationSyntax => CodeSymbolKind.Interface,
        RecordDeclarationSyntax => CodeSymbolKind.Record,
        StructDeclarationSyntax => CodeSymbolKind.Struct,
        EnumDeclarationSyntax => CodeSymbolKind.Enum,
        _ => CodeSymbolKind.Class
    };

    private static string Normalize(SyntaxNode node)
    {
        // Canonical reformatting makes the comparison ignore blank lines, indentation,
        // and line-break placement, while whitespace inside string literals is token
        // text and still counts as a real change.
        return node.NormalizeWhitespace().ToFullString();
    }

    private static string Dedent(string source)
    {
        var lines = source
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Trim('\n', '\r')
            .Split('\n');
        var minIndent = lines
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .Select(CountIndent)
            .DefaultIfEmpty(0)
            .Min();

        return string.Join(
            "\n",
            lines.Select(line => line.Length >= minIndent ? line[minIndent..].TrimEnd() : line.TrimEnd()))
            .Trim();
    }

    private static int CountIndent(string line)
    {
        var count = 0;
        foreach (var character in line)
        {
            if (character == ' ')
            {
                count++;
            }
            else if (character == '\t')
            {
                count += 4;
            }
            else
            {
                break;
            }
        }

        return count;
    }
}
