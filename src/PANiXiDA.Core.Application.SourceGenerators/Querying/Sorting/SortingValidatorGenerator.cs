using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace PANiXiDA.Core.Application.SourceGenerators.Querying.Sorting;

/// <summary>
/// Generates sorting validators from concrete read model properties at compile time.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class SortingValidatorGenerator : IIncrementalGenerator
{
    private static readonly DiagnosticDescriptor GenericModel = new(
        "PAPPLICATION101", "Sorting requires a concrete read model",
        "Read model '{0}' cannot generate a sorting validator because it or a containing type is generic",
        ApplicationConventions.DiagnosticCategory, DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor ValidatorCollision = new(
        "PAPPLICATION102", "Sorting validator name is ambiguous",
        "Read model '{0}' generates a sorting validator name '{1}' that is already in use",
        ApplicationConventions.DiagnosticCategory, DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor FieldCollision = new(
        "PAPPLICATION103", "Sorting field names are ambiguous",
        "Read model '{0}' contains sorting paths that differ only by case: '{1}'",
        ApplicationConventions.DiagnosticCategory, DiagnosticSeverity.Error, true);

    /// <summary>
    /// Registers generation for source types implementing the application read model contract.
    /// </summary>
    /// <param name="context">The incremental generator initialization context.</param>
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var readModel = context.CompilationProvider.Select(static (compilation, _) =>
            compilation.GetTypeByMetadataName(ApplicationConventions.ReadModelName));

        var models = context.SyntaxProvider.CreateSyntaxProvider(
            static (node, _) => node is TypeDeclarationSyntax,
            static (syntax, cancellationToken) => syntax.SemanticModel.GetDeclaredSymbol(syntax.Node, cancellationToken) as INamedTypeSymbol)
            .Combine(readModel)
            .Where(static pair => pair.Left is { IsAbstract: false } && pair.Right is not null
                && pair.Left.AllInterfaces.Any(contract => SymbolEqualityComparer.Default.Equals(contract, pair.Right)))
            .Select(static (pair, _) => pair.Left);

        var publicValidators = context.AnalyzerConfigOptionsProvider.Select(static (options, _) =>
            ApplicationConventions.Enabled(options.GlobalOptions, ApplicationConventions.PublicValidatorsOption));
        context.RegisterSourceOutput(models.Collect().Combine(publicValidators),
            static (output, input) => Generate(output, input.Left, input.Right));
    }

    private static void Generate(SourceProductionContext context, ImmutableArray<INamedTypeSymbol?> symbols, bool publicValidators)
    {
        var models = symbols.OfType<INamedTypeSymbol>().Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default).ToArray();
        var names = models.GroupBy(GetQualifiedValidatorName).ToDictionary(group => group.Key, group => group.Count());

        foreach (var model in models)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var containingTypes = GetContainingTypes(model).ToArray();
            if (containingTypes.Any(type => type.IsGenericType))
            {
                context.ReportDiagnostic(Diagnostic.Create(GenericModel, model.Locations[0], model.ToDisplayString()));
                continue;
            }

            var name = GetValidatorName(model);
            if (names[GetQualifiedValidatorName(model)] > 1 || model.ContainingNamespace.GetTypeMembers(name).Length > 0)
            {
                context.ReportDiagnostic(Diagnostic.Create(ValidatorCollision, model.Locations[0], model.ToDisplayString(), name));
                continue;
            }

            var paths = GetPaths(model, context.CancellationToken);
            var collision = paths.GroupBy(path => path, StringComparer.OrdinalIgnoreCase).FirstOrDefault(group => group.Count() > 1);
            if (collision is not null)
            {
                context.ReportDiagnostic(Diagnostic.Create(FieldCollision, model.Locations[0], model.ToDisplayString(), string.Join(", ", collision)));
                continue;
            }

            var source = new StringBuilder();
            if (!model.ContainingNamespace.IsGlobalNamespace)
            {
                source.Append("namespace ").Append(model.ContainingNamespace.ToDisplayString()).AppendLine(";").AppendLine();
            }

            source.AppendLine("/// <summary>Validates sorting against the read model's public scalar property paths.</summary>");
            source.Append(publicValidators || ApplicationConventions.IsPublic(model) ? "public" : "internal")
                .Append(" sealed class ").Append(name)
                .AppendLine(" : global::PANiXiDA.Core.Application.Querying.Sorting.SortingParametersValidator")
                .AppendLine("{")
                .AppendLine("    private static readonly global::System.Collections.Generic.IReadOnlySet<string> SupportedFields =")
                .AppendLine("        global::System.Collections.Frozen.FrozenSet.ToFrozenSet(new string[]")
                .AppendLine("        {");

            foreach (var path in paths.OrderBy(path => path, StringComparer.Ordinal))
            {
                source.Append("            ").Append(SymbolDisplay.FormatLiteral(path, true)).AppendLine(",");
            }

            source.AppendLine("        }, global::System.StringComparer.OrdinalIgnoreCase);")
                .AppendLine()
                .AppendLine("    /// <summary>Creates a sorting validator for this read model.</summary>")
                .Append("    public ").Append(name).AppendLine("()")
                .AppendLine("        : base(SupportedFields)")
                .AppendLine("    {")
                .AppendLine("    }")
                .AppendLine("}");

            context.AddSource(GetQualifiedValidatorName(model).Replace("@", "") + ".g.cs", SourceText.From(source.ToString(), Encoding.UTF8));
        }
    }

    internal static IReadOnlyList<string> GetPaths(INamedTypeSymbol model, CancellationToken cancellationToken)
    {
        var paths = new List<string>();
        CollectPaths(model, "", new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default), paths, cancellationToken);
        return paths;
    }

    private static void CollectPaths(INamedTypeSymbol model, string prefix, HashSet<INamedTypeSymbol> ancestors,
        List<string> paths, CancellationToken cancellationToken)
    {
        var canDescend = ancestors.Add(model.OriginalDefinition);

        foreach (var property in GetProperties(model))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (property.IsStatic || property.IsIndexer || property.GetMethod?.DeclaredAccessibility != Accessibility.Public)
            {
                continue;
            }

            var type = property.Type;
            if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
            {
                type = nullable.TypeArguments[0];
            }

            var path = prefix + property.Name;
            if (IsScalar(type))
            {
                paths.Add(path);
            }
            else if (type is INamedTypeSymbol nested)
            {
                var ns = nested.ContainingNamespace.ToDisplayString();
                if (canDescend && nested.SpecialType != SpecialType.System_Collections_IEnumerable
                    && !nested.AllInterfaces.Any(contract => contract.SpecialType == SpecialType.System_Collections_IEnumerable)
                    && ns != "System" && !ns.StartsWith("System.", StringComparison.Ordinal))
                {
                    CollectPaths(nested, path + ".", ancestors, paths, cancellationToken);
                }
            }
        }

        if (canDescend)
        {
            ancestors.Remove(model.OriginalDefinition);
        }
    }

    private static IEnumerable<IPropertySymbol> GetProperties(INamedTypeSymbol model)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var types = model.TypeKind == TypeKind.Interface ? new[] { model }.Concat(model.AllInterfaces) : GetBaseTypes(model);
        foreach (var type in types)
        {
            foreach (var member in type.GetMembers())
            {
                if (seen.Add(member.Name) && member is IPropertySymbol property)
                {
                    yield return property;
                }
            }
        }
    }

    private static IEnumerable<INamedTypeSymbol> GetBaseTypes(INamedTypeSymbol model)
    {
        for (var type = model; type is not null; type = type.BaseType)
        {
            yield return type;
        }
    }

    private static bool IsScalar(ITypeSymbol type)
    {
        return type.TypeKind == TypeKind.Enum
            || type.SpecialType is >= SpecialType.System_Boolean and <= SpecialType.System_Double
                or SpecialType.System_String or SpecialType.System_DateTime
            || type.ToDisplayString() is "System.Guid" or "System.DateTimeOffset" or "System.DateOnly" or "System.TimeOnly" or "System.TimeSpan";
    }

    private static IEnumerable<INamedTypeSymbol> GetContainingTypes(INamedTypeSymbol model)
    {
        for (var type = model; type is not null; type = type.ContainingType)
        {
            yield return type;
        }
    }

    internal static string GetValidatorName(INamedTypeSymbol model, Func<INamedTypeSymbol, string>? getName = null)
    {
        return string.Join("_", GetContainingTypes(model).Reverse().Select(getName ?? (type => type.Name))) + "SortingValidator";
    }

    internal static string GetQualifiedValidatorName(INamedTypeSymbol model)
    {
        return model.ContainingNamespace.IsGlobalNamespace
            ? GetValidatorName(model)
            : model.ContainingNamespace.ToDisplayString() + "." + GetValidatorName(model);
    }
}
