using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using PANiXiDA.Core.Application.Shared;
using PANiXiDA.Core.Application.SourceGenerators.Enumerations;

namespace PANiXiDA.Core.Application.SourceGenerators.Querying.Sorting;

/// <summary>
/// Generates application enums and sorting validators for concrete read models.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed partial class SortingValidatorGenerator : IIncrementalGenerator
{
    private const string GenericModelId = "PAPPLICATION101";
    private const string GenericModelTitle = "Sorting requires a concrete read model";
    private const string GenericModelMessage = "Read model '{0}' cannot generate a sorting validator because it or a containing type is generic";

    private const string ValidatorCollisionId = "PAPPLICATION102";
    private const string ValidatorCollisionTitle = "Sorting validator name is ambiguous";
    private const string ValidatorCollisionMessage = "Read model '{0}' generates a sorting validator name '{1}' that is already in use";

    private const string FieldCollisionId = "PAPPLICATION103";
    private const string FieldCollisionTitle = "Sorting field names are ambiguous";
    private const string FieldCollisionMessage = "Read model '{0}' contains sorting paths that differ only by case: '{1}'";

    private static readonly DiagnosticDescriptor GenericModel = new(
        GenericModelId, GenericModelTitle, GenericModelMessage,
        ApplicationConventions.DiagnosticCategory, DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor ValidatorCollision = new(
        ValidatorCollisionId, ValidatorCollisionTitle, ValidatorCollisionMessage,
        ApplicationConventions.DiagnosticCategory, DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor FieldCollision = new(
        FieldCollisionId, FieldCollisionTitle, FieldCollisionMessage,
        ApplicationConventions.DiagnosticCategory, DiagnosticSeverity.Error, true);

    /// <summary>
    /// Registers enum generation and binds read models against the generated declarations before collecting sort paths.
    /// </summary>
    /// <param name="context">The incremental generator initialization context.</param>
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var rootNamespace = context.AnalyzerConfigOptionsProvider.Select(static (options, _) =>
            options.GlobalOptions.TryGetValue("build_property.RootNamespace", out var name) ? name : null);
        var declarations = context.SyntaxProvider.CreateSyntaxProvider(
            static (node, _) => node is TypeDeclarationSyntax,
            static (syntax, _) => (TypeDeclarationSyntax)syntax.Node);
        var inputs = context.CompilationProvider.Combine(rootNamespace).Combine(context.ParseOptionsProvider);

        context.RegisterSourceOutput(inputs.Combine(declarations.Collect()), static (output, input) =>
        {
            var (((compilation, root), options), types) = input;
            var updated = EnumerationGenerator.Generate(output, compilation, root, (CSharpParseOptions)options);
            var readModel = updated.GetTypeByMetadataName(ApplicationMetadataNames.ReadModel);
            var models = types.Select(type => updated.GetSemanticModel(type.SyntaxTree)
                    .GetDeclaredSymbol(type, output.CancellationToken))
                .Where(model => model is { IsAbstract: false } && readModel is not null
                    && model.AllInterfaces.Any(contract => ApplicationSymbolFacts.Same(contract, readModel)));
            Generate(output, models);
        });
    }
}
