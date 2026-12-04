using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace PANiXiDA.Core.Application.SourceGenerators.Querying.Sorting;

public sealed partial class SortingValidatorGenerator
{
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
}
