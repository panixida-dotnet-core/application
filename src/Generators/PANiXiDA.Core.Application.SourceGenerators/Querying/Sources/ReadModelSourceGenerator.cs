using System.Collections.Immutable;
using System.Text;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.SourceGenerators.Querying.Sources;

/// <summary>
/// Records project-relative read model locations in Application assembly metadata for downstream analyzers.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class ReadModelSourceGenerator : IIncrementalGenerator
{
    private const string ProjectDirectory = "build_property.ProjectDir";
    private const string KeyPrefix = ApplicationMetadataNames.ApplicationNamespace + ".ReadModelSource.v1:";
    private const string Conflict = "!";
    private const string HintName = "ReadModelSources.g.cs";

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var project = context.AnalyzerConfigOptionsProvider.Select(static (options, _) =>
            options.GlobalOptions.TryGetValue(ProjectDirectory, out var directory) ? directory : null);
        var sources = context.SyntaxProvider.CreateSyntaxProvider(
                static (node, _) => node is TypeDeclarationSyntax type
                    && (type.BaseList is not null || type.Modifiers.Any(SyntaxKind.PartialKeyword)),
                static (syntax, token) => GetSource(syntax, token))
            .Where(static source => source.HasValue)
            .Select(static (source, _) => source!.Value)
            .Combine(project)
            .Select(static (pair, _) => (pair.Left.Key, Slice: ReadModelSourcePath.Slice(pair.Left.Path, pair.Right)))
            .Where(static source => source.Slice is not null)
            .Select(static (source, _) => (source.Key, Slice: source.Slice!));

        context.RegisterSourceOutput(sources.Collect(), Generate);
    }

    private static (string Key, string Path)? GetSource(GeneratorSyntaxContext syntax, CancellationToken token)
    {
        var compilation = syntax.SemanticModel.Compilation;
        if (!ApplicationConventions.IsApplication(compilation.Assembly))
        {
            return null;
        }

        var contract = compilation.GetTypeByMetadataName(ApplicationMetadataNames.ReadModel);
        if (contract?.ContainingAssembly.Name != ApplicationMetadataNames.ApplicationNamespace
            || syntax.SemanticModel.GetDeclaredSymbol(syntax.Node, token) is not INamedTypeSymbol type
            || !type.AllInterfaces.Any(candidate => ApplicationSymbolFacts.Same(candidate, contract)))
        {
            return null;
        }

        return (KeyPrefix + type.GetDocumentationCommentId(), ApplicationFilePaths.Normalize(syntax.Node.SyntaxTree.FilePath));
    }

    private static void Generate(SourceProductionContext context, ImmutableArray<(string Key, string Slice)> sources)
    {
        if (sources.IsEmpty)
        {
            return;
        }

        var text = new StringBuilder();
        foreach (var group in sources.GroupBy(source => source.Key, StringComparer.Ordinal).OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var first = group.First().Slice;
            var value = group.All(source => source.Slice == first) ? first : Conflict;
            text.Append("[assembly: global::System.Reflection.AssemblyMetadataAttribute(")
                .Append(SymbolDisplay.FormatLiteral(group.Key, quote: true)).Append(ApplicationConventions.CommaSeparator)
                .Append(SymbolDisplay.FormatLiteral(value, quote: true)).AppendLine(")]");
        }

        context.AddSource(HintName, SourceText.From(text.ToString(), Encoding.UTF8));
    }
}
