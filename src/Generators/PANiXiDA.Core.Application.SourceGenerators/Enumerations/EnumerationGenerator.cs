using System.Globalization;
using System.Text;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.SourceGenerators.Enumerations;

internal static class EnumerationGenerator
{
    private const string EnumerationType = "PANiXiDA.Core.Domain.Enumerations.Enumeration`1";
    private const string ValueAttributeType = "PANiXiDA.Core.Domain.Enumerations.EnumerationValueAttribute";

    private static readonly DiagnosticDescriptor NameCollision = new(
        "PAPPLICATION104", "Application enum name is ambiguous",
        "Cannot generate '{0}' for '{1}' because the enum name is already in use",
        ApplicationConventions.DiagnosticCategory, DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor InvalidValues = new(
        "PAPPLICATION105", "Domain enumeration values cannot be represented as enum members",
        "Enumeration '{0}' contains an invalid or ambiguous enum member name '{1}'",
        ApplicationConventions.DiagnosticCategory, DiagnosticSeverity.Error, true);

    internal static Compilation Generate(SourceProductionContext context, Compilation compilation, string? rootNamespace,
        CSharpParseOptions options)
    {
        if (ApplicationConventions.FindDomain(compilation) is not { } domain
            || compilation.GetTypeByMetadataName(EnumerationType) is not { } enumeration)
        {
            return compilation;
        }

        var target = (string.IsNullOrWhiteSpace(rootNamespace) ? compilation.Assembly.Name : rootNamespace) + ".Enumerations";
        if (!target.Split('.').All(SyntaxFacts.IsValidIdentifier))
        {
            return compilation;
        }

        var valueAttribute = enumeration.ContainingAssembly.GetTypeByMetadataName(ValueAttributeType);
        var types = ApplicationSymbolFacts.Types(domain.GlobalNamespace, context.CancellationToken)
            .Where(type => IsEnumeration(type, enumeration))
            .Select(type => (Type: type, Values: GetValues(type)))
            .Where(item => item.Values.Length > 0)
            .OrderBy(item => item.Type.ToDisplayString(), StringComparer.Ordinal)
            .GroupBy(item => item.Type.Name, StringComparer.OrdinalIgnoreCase);

        List<SyntaxTree> trees = [];
        foreach (var group in types)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var name = target + "." + group.Key;
            if (group.Count() > 1 || compilation.Assembly.GetTypeByMetadataName(name) is not null)
            {
                context.ReportDiagnostic(Diagnostic.Create(NameCollision, Location.None, name,
                    string.Join(ApplicationConventions.CommaSeparator, group.Select(item => item.Type.ToDisplayString()))));
                continue;
            }

            var (type, values) = group.Single();
            if (GenerateEnum(context, target, type, values, valueAttribute) is { } source)
            {
                context.AddSource(type.Name + ".g.cs", source);
                trees.Add(CSharpSyntaxTree.ParseText(source, options, cancellationToken: context.CancellationToken));
            }
        }

        return compilation.AddSyntaxTrees(trees);
    }

    private static bool IsEnumeration(INamedTypeSymbol type, INamedTypeSymbol enumeration)
    {
        return type is { TypeKind: TypeKind.Class, IsAbstract: false, IsGenericType: false }
            && ApplicationConventions.IsPublic(type)
            && ApplicationSymbolFacts.BaseTypes(type).Any(parent =>
                ApplicationSymbolFacts.Same(parent.OriginalDefinition, enumeration)
                && ApplicationSymbolFacts.Same(parent.TypeArguments[0], type));
    }

    private static string[] GetValues(INamedTypeSymbol type)
    {
        return
        [
            .. type.GetMembers().OfType<IFieldSymbol>()
                .Where(field => field is { IsStatic: true, IsReadOnly: true, DeclaredAccessibility: Accessibility.Public }
                    && ApplicationSymbolFacts.Same(field.Type, type))
                .Select(field => field.Name)
                .OrderBy(name => name, StringComparer.Ordinal)
        ];
    }

    private static Dictionary<string, string> GetDisplayAttributes(INamedTypeSymbol type, INamedTypeSymbol? valueAttribute)
    {
        var attributes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var attribute in type.GetAttributes())
        {
            if (!ApplicationSymbolFacts.Same(attribute.AttributeClass, valueAttribute))
            {
                continue;
            }

            var args = attribute.ConstructorArguments;
            if (args[0].Value is not string memberName)
            {
                continue;
            }

            var properties = new List<string>();
            if (args[1].Value is string displayName)
            {
                properties.Add("Name = " + SymbolDisplay.FormatLiteral(displayName, quote: true));
            }

            if (args.ElementAtOrDefault(2).Value is int rank)
            {
                properties.Add("Order = " + rank.ToString(CultureInfo.InvariantCulture));
            }

            if (properties.Count > 0)
            {
                attributes[memberName] = string.Join(ApplicationConventions.CommaSeparator, properties);
            }
        }

        return attributes;
    }

    private static string? GenerateEnum(SourceProductionContext context, string target, INamedTypeSymbol type,
        string[] values, INamedTypeSymbol? valueAttribute)
    {
        var displayAttributes = GetDisplayAttributes(type, valueAttribute);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var members = new StringBuilder();
        foreach (var value in values)
        {
            if (value == "value__" || !SyntaxFacts.IsValidIdentifier(value) || !names.Add(value))
            {
                context.ReportDiagnostic(Diagnostic.Create(InvalidValues, Location.None, type.ToDisplayString(), value));
                return null;
            }

            members.Append("    /// <summary>").Append(value).AppendLine(".</summary>");
            if (displayAttributes.TryGetValue(value, out var properties))
            {
                members.Append("    [global::System.ComponentModel.DataAnnotations.DisplayAttribute(")
                    .Append(properties).AppendLine(")]");
            }

            members.Append("    ").Append(Identifier(value)).AppendLine(names.Count == 1 ? " = 1," : ",");
        }

        var name = Identifier(type.Name);
        return $$"""
            // <auto-generated/>
            #nullable enable
            namespace {{string.Join(".", target.Split('.').Select(Identifier))}};

            /// <summary>Names of the domain enumeration {{type.Name}}.</summary>
            [global::System.Text.Json.Serialization.JsonConverter(typeof(global::PANiXiDA.Core.Application.Enumerations.EnumerationJsonConverter<{{name}}>))]
            public enum {{name}}
            {
            {{members.ToString().TrimEnd()}}
            }
            """;
    }

    private static string Identifier(string name)
    {
        return SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None ? name : "@" + name;
    }
}
