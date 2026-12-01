using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Formatting;

namespace PANiXiDA.Core.Application.CodeFixes;

internal sealed class NamespaceReferenceEdits(Solution solution, IReadOnlyDictionary<DocumentId, SyntaxAnnotation> tracked)
{
    internal Solution Solution { get; } = solution;

    internal static async Task<NamespaceReferenceEdits> TrackAsync(Solution solution, INamedTypeSymbol type,
        CancellationToken cancellationToken)
    {
        var groups = (await SymbolFinder.FindReferencesAsync(type, solution, cancellationToken).ConfigureAwait(false))
            .SelectMany(symbol => symbol.Locations).Where(reference => !reference.IsImplicit)
            .GroupBy(reference => reference.Document.Id);
        var tracked = new Dictionary<DocumentId, SyntaxAnnotation>();
        foreach (var group in groups)
        {
            var document = solution.GetDocument(group.Key);
            if (document is null
                || await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false) is not { } root)
            {
                continue;
            }

            var names = group.Select(reference => root.FindToken(reference.Location.SourceSpan.Start, findInsideTrivia: true).Parent)
                .OfType<SimpleNameSyntax>().Where(name => Qualifier(name) is not null).Distinct().ToArray();
            if (names.Length == 0)
            {
                continue;
            }

            var annotation = new SyntaxAnnotation();
            tracked.Add(document.Id, annotation);
            solution = solution.WithDocumentSyntaxRoot(document.Id, root.ReplaceNodes(names,
                (_, updated) => updated.WithAdditionalAnnotations(annotation)));
        }

        return new NamespaceReferenceEdits(solution, tracked);
    }

    internal async Task<Solution> UpdateQualifiedReferencesAsync(Solution solution, INamedTypeSymbol target,
        CancellationToken cancellationToken)
    {
        var qualifierText = "global::" + target.ContainingNamespace.ToDisplayString();
        foreach (var entry in tracked)
        {
            var document = solution.GetDocument(entry.Key)!;
            var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
            var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
            if (root is null || model is null)
            {
                continue;
            }

            var qualifiedNames = root.GetAnnotatedNodes(entry.Value).OfType<SimpleNameSyntax>()
                .Select(name => Qualifier(name)).OfType<SyntaxNode>().Distinct().ToArray();
            var unresolved = qualifiedNames.Where(node => !RefersTo(model.GetSymbolInfo(node, cancellationToken).Symbol, target));
            var updated = root.ReplaceNodes(unresolved, (_, node) =>
            {
                var replacement = node switch
                {
                    QualifiedNameSyntax name => name.WithLeft(SyntaxFactory.ParseName(qualifierText)),
                    MemberAccessExpressionSyntax access => access.WithExpression(SyntaxFactory.ParseExpression(qualifierText)),
                    _ => node
                };
                return replacement.WithTriviaFrom(node).WithAdditionalAnnotations(Formatter.Annotation);
            });
            solution = solution.WithDocumentSyntaxRoot(document.Id, updated);
        }

        return solution;
    }

    private static SyntaxNode? Qualifier(SimpleNameSyntax name)
    {
        return name.Parent switch
        {
            QualifiedNameSyntax qualified when qualified.Right == name => qualified,
            MemberAccessExpressionSyntax access when access.Name == name => access,
            _ => null
        };
    }

    private static bool RefersTo(ISymbol? symbol, INamedTypeSymbol target)
    {
        return symbol is INamedTypeSymbol type
            && type.ContainingAssembly.Identity.Equals(target.ContainingAssembly.Identity)
            && type.OriginalDefinition.ToDisplayString() == target.OriginalDefinition.ToDisplayString();
    }
}
