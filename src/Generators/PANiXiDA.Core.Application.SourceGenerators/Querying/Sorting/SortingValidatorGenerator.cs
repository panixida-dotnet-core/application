using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace PANiXiDA.Core.Application.SourceGenerators.Querying.Sorting;

/// <summary>
/// Generates sorting validators from concrete read model properties at compile time.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed partial class SortingValidatorGenerator : IIncrementalGenerator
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
}
