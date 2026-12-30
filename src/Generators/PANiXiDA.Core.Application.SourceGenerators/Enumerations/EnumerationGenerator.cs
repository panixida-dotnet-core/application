using System.Text;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.SourceGenerators.Enumerations;

/// <summary>Generates public string-serialized enums from the module's domain enumerations.</summary>
[Generator(LanguageNames.CSharp)]
public sealed class EnumerationGenerator : IIncrementalGenerator
{
    private const string EnumerationType = "PANiXiDA.Core.Domain.Enumerations.Enumeration`1";

    private static readonly DiagnosticDescriptor NameCollision = new(
        "PAPPLICATION104", "Application enum name is ambiguous",
        "Cannot generate '{0}' for '{1}' because the enum name is already in use",
        ApplicationConventions.DiagnosticCategory, DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor InvalidValues = new(
        "PAPPLICATION105", "Domain enumeration values cannot be represented as enum members",
        "Enumeration '{0}' contains an invalid or ambiguous enum member name '{1}'",
        ApplicationConventions.DiagnosticCategory, DiagnosticSeverity.Error, true);

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var rootNamespace = context.AnalyzerConfigOptionsProvider.Select(static (options, _) =>
            options.GlobalOptions.TryGetValue("build_property.RootNamespace", out var name) ? name : null);
        context.RegisterSourceOutput(context.CompilationProvider.Combine(rootNamespace),
            static (output, input) => Generate(output, input.Left, input.Right));
    }

    private static void Generate(SourceProductionContext context, Compilation compilation, string? rootNamespace)
    {
        if (ApplicationConventions.FindDomain(compilation) is not { } domain
            || compilation.GetTypeByMetadataName(EnumerationType) is not { } enumeration)
        {
            return;
        }

        var target = (string.IsNullOrWhiteSpace(rootNamespace) ? compilation.Assembly.Name : rootNamespace) + ".Enumerations";
        if (!target.Split('.').All(SyntaxFacts.IsValidIdentifier))
        {
            return;
        }

        var types = ApplicationSymbolFacts.Types(domain.GlobalNamespace, context.CancellationToken)
            .Where(type => IsEnumeration(type, enumeration))
            .Select(type => (Type: type, Values: GetValues(type)))
            .Where(item => item.Values.Length > 0)
            .OrderBy(item => item.Type.ToDisplayString(), StringComparer.Ordinal)
            .GroupBy(item => item.Type.Name, StringComparer.OrdinalIgnoreCase);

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
            GenerateEnum(context, target, type, values);
        }
    }

    private static bool IsEnumeration(INamedTypeSymbol type, INamedTypeSymbol enumeration)
    {
        return type is { TypeKind: TypeKind.Class, IsAbstract: false, IsGenericType: false }
            && ApplicationConventions.IsPublic(type)
            && ApplicationSymbolFacts.BaseTypes(type).Any(parent =>
                ApplicationSymbolFacts.Same(parent.OriginalDefinition, enumeration)
                && ApplicationSymbolFacts.Same(parent.TypeArguments[0], type));
    }

    private static IFieldSymbol[] GetValues(INamedTypeSymbol type)
    {
        return type.GetMembers().OfType<IFieldSymbol>()
            .Where(field => field is { IsStatic: true, IsReadOnly: true, DeclaredAccessibility: Accessibility.Public }
                && ApplicationSymbolFacts.Same(field.Type, type))
            .OrderBy(field => field.Name, StringComparer.Ordinal)
            .ToArray();
    }

    private static void GenerateEnum(SourceProductionContext context, string target, INamedTypeSymbol type, IFieldSymbol[] values)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var members = new StringBuilder();
        foreach (var value in values)
        {
            if (value.Name == "value__" || !SyntaxFacts.IsValidIdentifier(value.Name) || !names.Add(value.Name))
            {
                context.ReportDiagnostic(Diagnostic.Create(InvalidValues, Location.None, type.ToDisplayString(), value.Name));
                return;
            }

            members.Append("    /// <summary>").Append(value.Name).AppendLine(".</summary>")
                .Append("    ").Append(Identifier(value.Name)).AppendLine(names.Count == 1 ? " = 1," : ",");
        }

        var name = Identifier(type.Name);
        context.AddSource(type.Name + ".g.cs", $$"""
            // <auto-generated/>
            #nullable enable
            namespace {{string.Join(".", target.Split('.').Select(Identifier))}};

            /// <summary>Names of the domain enumeration {{type.Name}}.</summary>
            [global::System.Text.Json.Serialization.JsonConverter(typeof(global::PANiXiDA.Core.Application.Enumerations.EnumerationJsonConverter<{{name}}>))]
            public enum {{name}}
            {
            {{members.ToString().TrimEnd()}}
            }
            """);
    }

    private static string Identifier(string name)
    {
        return SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None ? name : "@" + name;
    }
}
