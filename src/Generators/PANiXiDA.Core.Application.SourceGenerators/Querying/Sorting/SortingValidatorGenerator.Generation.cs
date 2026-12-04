using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

using PANiXiDA.Core.Application.Shared.Querying.Sorting;
using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.SourceGenerators.Querying.Sorting;

public sealed partial class SortingValidatorGenerator
{
    private const string NamespaceDeclarationPrefix = "namespace ";
    private const string ValidatorSummary = "/// <summary>Validates sorting against the read model's public scalar property paths.</summary>";
    private const string PublicModifier = "public";
    private const string InternalModifier = "internal";
    private const string ValidatorDeclaration = " sealed class ";
    private const string ValidatorBase = " : " + ApplicationMetadataNames.GlobalNamespacePrefix + ApplicationMetadataNames.SortingParametersValidator;
    private const string OpenBrace = "{";
    private const string CloseBrace = "}";
    private const string Indent = "    ";
    private const string SupportedFieldsDeclaration = Indent + "private static readonly "
        + ApplicationMetadataNames.GlobalNamespacePrefix + "System.Collections.Generic.IReadOnlySet<string> SupportedFields =";
    private const string SupportedFieldsInitializer = Indent + Indent
        + ApplicationMetadataNames.GlobalNamespacePrefix + "System.Collections.Frozen.FrozenSet.ToFrozenSet(new string[]";
    private const string SupportedFieldsEnd = Indent + Indent + "}, "
        + ApplicationMetadataNames.GlobalNamespacePrefix + "System.StringComparer.OrdinalIgnoreCase);";
    private const string ConstructorSummary = Indent + "/// <summary>Creates a sorting validator for this read model.</summary>";
    private const string ConstructorPrefix = Indent + PublicModifier + " ";
    private const string ConstructorParameters = "()";
    private const string ConstructorInitializer = Indent + Indent + ": base(SupportedFields)";
    private const string EscapedIdentifierPrefix = "@";
    private const string GeneratedFileSuffix = ".g.cs";

    private static void Generate(SourceProductionContext context, ImmutableArray<INamedTypeSymbol?> symbols)
    {
        var models = symbols.OfType<INamedTypeSymbol>().Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default).ToArray();
        var names = models.GroupBy(SortingValidatorNames.GetQualifiedValidatorName).ToDictionary(group => group.Key, group => group.Count());

        foreach (var model in models)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var containingTypes = SortingValidatorNames.GetContainingTypes(model).ToArray();
            if (containingTypes.Any(type => type.IsGenericType))
            {
                context.ReportDiagnostic(Diagnostic.Create(GenericModel, model.Locations[0], model.ToDisplayString()));
                continue;
            }

            var name = SortingValidatorNames.GetValidatorName(model);
            if (names[SortingValidatorNames.GetQualifiedValidatorName(model)] > 1 || model.ContainingNamespace.GetTypeMembers(name).Length > 0)
            {
                context.ReportDiagnostic(Diagnostic.Create(ValidatorCollision, model.Locations[0], model.ToDisplayString(), name));
                continue;
            }

            var paths = SortingPropertyPaths.GetPaths(model, context.CancellationToken);
            var collision = paths.GroupBy(path => path, StringComparer.OrdinalIgnoreCase).FirstOrDefault(group => group.Count() > 1);
            if (collision is not null)
            {
                context.ReportDiagnostic(Diagnostic.Create(FieldCollision, model.Locations[0], model.ToDisplayString(),
                    string.Join(ApplicationConventions.CommaSeparator, collision)));
                continue;
            }

            var source = new StringBuilder();
            if (!model.ContainingNamespace.IsGlobalNamespace)
            {
                source.Append(NamespaceDeclarationPrefix).Append(model.ContainingNamespace.ToDisplayString()).Append(';').AppendLine().AppendLine();
            }

            source.AppendLine(ValidatorSummary);
            var publicValidator = ApplicationConventions.IsApplication(model.ContainingAssembly) || ApplicationConventions.IsPublic(model);
            source.Append(publicValidator ? PublicModifier : InternalModifier)
                .Append(ValidatorDeclaration).Append(name)
                .AppendLine(ValidatorBase)
                .AppendLine(OpenBrace)
                .AppendLine(SupportedFieldsDeclaration)
                .AppendLine(SupportedFieldsInitializer)
                .AppendLine(Indent + Indent + OpenBrace);

            foreach (var path in paths.OrderBy(path => path, StringComparer.Ordinal))
            {
                source.Append(Indent + Indent + Indent).Append(SymbolDisplay.FormatLiteral(path, true)).Append(',').AppendLine();
            }

            source.AppendLine(SupportedFieldsEnd)
                .AppendLine()
                .AppendLine(ConstructorSummary)
                .Append(ConstructorPrefix).Append(name).AppendLine(ConstructorParameters)
                .AppendLine(ConstructorInitializer)
                .AppendLine(Indent + OpenBrace)
                .AppendLine(Indent + CloseBrace)
                .AppendLine(CloseBrace);

            context.AddSource(SortingValidatorNames.GetQualifiedValidatorName(model).Replace(EscapedIdentifierPrefix, string.Empty) + GeneratedFileSuffix,
                SourceText.From(source.ToString(), Encoding.UTF8));
        }
    }
}
