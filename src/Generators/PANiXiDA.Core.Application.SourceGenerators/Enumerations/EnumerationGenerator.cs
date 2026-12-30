using System.Globalization;
using System.Text;

using Humanizer;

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

    private static readonly DiagnosticDescriptor InvalidId = new(
        "PAPPLICATION106", "Domain enumeration member ID is missing or ambiguous",
        "Member '{0}.{1}' requires a unique constant ID. Rebuild the domain with PANiXiDA.Core.Domain 5.0.14 or later.",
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
            .GroupBy(item => item.Type.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var enumNames = new HashSet<string>(types.Select(group => group.Key), StringComparer.OrdinalIgnoreCase);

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
            var baseName = type.Name + "Extensions";
            var extensions = baseName;
            var suffix = 0;
            while (enumNames.Contains(extensions)
                || compilation.Assembly.GetTypeByMetadataName(target + "." + extensions) is not null)
            {
                suffix++;
                extensions = baseName + suffix.ToString(CultureInfo.InvariantCulture);
            }

            if (GenerateEnum(context, target, type, values, valueAttribute, extensions) is { } source)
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

    private static Dictionary<string, (int? Id, string Display)> GetMetadata(
        INamedTypeSymbol type, INamedTypeSymbol? valueAttribute)
    {
        var attributes = new Dictionary<string, (int? Id, string Display)>(StringComparer.Ordinal);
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

            var id = attribute.NamedArguments.FirstOrDefault(pair => pair.Key == "Id").Value.Value as int?;
            attributes[memberName] = (attributes.ContainsKey(memberName) ? null : id,
                string.Join(ApplicationConventions.CommaSeparator, properties));
        }

        return attributes;
    }

    private static string? GenerateEnum(SourceProductionContext context, string target, INamedTypeSymbol type,
        string[] values, INamedTypeSymbol? valueAttribute, string extensions)
    {
        var metadata = GetMetadata(type, valueAttribute);
        var ids = new HashSet<int>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var members = new StringBuilder();
        foreach (var value in values)
        {
            if (value == "value__" || !SyntaxFacts.IsValidIdentifier(value) || !names.Add(value))
            {
                context.ReportDiagnostic(Diagnostic.Create(InvalidValues, Location.None, type.ToDisplayString(), value));
                return null;
            }

            if (!metadata.TryGetValue(value, out var member) || member.Id is not int id || !ids.Add(id))
            {
                context.ReportDiagnostic(Diagnostic.Create(InvalidId, Location.None, type.ToDisplayString(), value));
                return null;
            }

            members.Append("    /// <summary>").Append(value).AppendLine(".</summary>");
            if (member.Display.Length > 0)
            {
                members.Append("    [global::System.ComponentModel.DataAnnotations.DisplayAttribute(")
                    .Append(member.Display).AppendLine(")]");
            }

            members.Append("    ").Append(Identifier(value)).Append(" = ")
                .Append(id.ToString(CultureInfo.InvariantCulture)).AppendLine(",");
        }

        var name = Identifier(type.Name);
        var domain = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        return $$"""
            // <auto-generated/>
            #nullable enable
            namespace {{string.Join(".", target.Split('.').Select(Identifier))}};

            /// <summary>Names and IDs of the domain enumeration {{type.Name}}.</summary>
            [global::System.Text.Json.Serialization.JsonConverter(typeof(global::PANiXiDA.Core.Application.Enumerations.EnumerationJsonConverter<{{name}}>))]
            public enum {{name}}
            {
            {{members.ToString().TrimEnd()}}
            }

            /// <summary>Converts between {{type.Name}} and its domain enumeration.</summary>
            public static class {{extensions}}
            {
                /// <summary>Gets the declared domain value for this ID.</summary>
                /// <exception cref="global::System.InvalidOperationException">The ID is not declared.</exception>
                public static {{domain}} ToDomain(this {{name}} value) => {{domain}}.FromId((int)value);

                /// <summary>Returns the declared domain value or a validation error for an unknown ID.</summary>
                public static global::PANiXiDA.Core.ResultPattern.Result<{{domain}}> ToDomainResult(this {{name}} value)
                {
                    return {{domain}}.TryFromId((int)value, out var item) && item is not null
                        ? global::PANiXiDA.Core.ResultPattern.Result.Success(item)
                        : global::PANiXiDA.Core.ResultPattern.Result.Failure<{{domain}}>(
                            global::PANiXiDA.Core.ResultPattern.Error.Validation($"{{type.Name.Humanize()}} '{value}' is invalid.")
                                .WithField(nameof({{name}})));
                }

                /// <summary>Gets the application enum with the same ID.</summary>
                /// <exception cref="global::System.ArgumentNullException">The domain value is null.</exception>
                /// <exception cref="global::System.InvalidOperationException">The ID is not declared.</exception>
                public static {{name}} ToEnum(this {{domain}} value)
                {
                    global::System.ArgumentNullException.ThrowIfNull(value);
                    var result = ({{name}})value.Id;
                    return global::System.Enum.IsDefined(result)
                        ? result
                        : throw new global::System.InvalidOperationException($"'{value.Id}' is not a valid id in {{type.Name}}");
                }
            }
            """;
    }

    private static string Identifier(string name)
    {
        return SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None ? name : "@" + name;
    }
}
