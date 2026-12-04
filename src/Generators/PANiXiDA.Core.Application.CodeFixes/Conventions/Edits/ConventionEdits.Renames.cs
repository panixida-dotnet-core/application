using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Rename;

using PANiXiDA.Core.Application.Analyzers.Architecture;
using PANiXiDA.Core.Application.Analyzers.Architecture.Layout;
using PANiXiDA.Core.Application.CodeFixes.Conventions;

namespace PANiXiDA.Core.Application.CodeFixes;

internal static partial class ConventionEdits
{
    private static async Task<Solution?> EditNameAsync(Document document, SyntaxNode node, ISymbol symbol, Compilation compilation, ConventionEdit edit,
        CancellationToken cancellationToken)
    {
        var readRepository = compilation.GetTypeByMetadataName(ApplicationSymbols.ReadRepositoryName);
        if (symbol is IParameterSymbol parameter)
        {
            return await EditParameterAsync(document.Project.Solution, parameter, readRepository, edit, cancellationToken).ConfigureAwait(false);
        }

        return symbol is INamedTypeSymbol { IsFileLocal: false } type
            ? await EditTypeNameAsync(document, node, type, compilation, readRepository, edit, cancellationToken).ConfigureAwait(false)
            : null;
    }

    private static async Task<Solution?> EditTypeNameAsync(Document document, SyntaxNode node, INamedTypeSymbol type,
        Compilation compilation, INamedTypeSymbol? readRepository, ConventionEdit edit, CancellationToken cancellationToken)
    {
        var rename = edit.Name is { } expectedName && expectedName != type.Name;
        var moveNamespace = edit.Namespace is { } expectedNamespace
            && expectedNamespace != type.ContainingNamespace.ToDisplayString();
        if (!rename && !moveNamespace)
        {
            return null;
        }

        var name = edit.Name ?? type.Name;
        if (rename && (!SyntaxFacts.IsValidIdentifier(name)
            || !type.DeclaringSyntaxReferences.Any(reference => ApplicationLayout.FileName(reference.SyntaxTree) == name)
            || HasTypeConflict(type.ContainingType ?? (INamespaceOrTypeSymbol)type.ContainingNamespace, name, type.Arity)))
        {
            return null;
        }

        if (!await CanChangeSortingNamesAsync(document, type, compilation, name, edit.Namespace, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var annotation = new SyntaxAnnotation();
        var root = await node.SyntaxTree.GetRootAsync(cancellationToken).ConfigureAwait(false);
        document = document.WithSyntaxRoot(root.ReplaceNode(node, node.WithAdditionalAnnotations(annotation)));
        if (moveNamespace)
        {
            var moved = await MoveNamespaceAsync(document, annotation, compilation, edit.Namespace!, type.Name, cancellationToken).ConfigureAwait(false);
            if (moved is null)
            {
                return null;
            }

            document = moved;
        }

        if (rename)
        {
            var annotatedType = await GetAnnotatedTypeAsync(document, annotation, cancellationToken).ConfigureAwait(false);
            var solution = await Renamer.RenameSymbolAsync(document.Project.Solution, annotatedType!, default, name, cancellationToken)
                .ConfigureAwait(false);
            document = solution.GetDocument(document.Id)!;
        }

        if (rename && ApplicationSymbols.Implements(type, readRepository)
            && type.TypeKind == TypeKind.Interface
            && ApplicationSymbols.RepositoryParameterName(type) is { } oldParameterName)
        {
            return await RenameRepositoryParametersAsync(document, annotation, oldParameterName, cancellationToken).ConfigureAwait(false);
        }

        return document.Project.Solution;
    }

    private static async Task<Solution?> EditParameterAsync(Solution solution, IParameterSymbol parameter,
        INamedTypeSymbol? repository, ConventionEdit edit, CancellationToken cancellationToken)
    {
        return edit.Name is not null && edit.Namespace is null
            && ApplicationSymbols.Implements(parameter.Type, repository)
            && ApplicationSymbols.RepositoryParameterName(parameter.Type) is { } parameterName
            && CanRenameParameter(parameter, parameterName)
            ? await Renamer.RenameSymbolAsync(solution, parameter, default, parameterName, cancellationToken).ConfigureAwait(false)
            : null;
    }

    private static bool HasTypeConflict(INamespaceOrTypeSymbol container, string name, int arity)
    {
        return container.GetMembers(name).Any(member => member is not INamedTypeSymbol type || type.Arity == arity);
    }

    private static async Task<INamedTypeSymbol?> GetAnnotatedTypeAsync(Document document, SyntaxAnnotation annotation,
        CancellationToken cancellationToken)
    {
        var root = (await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false))!;
        if (root.GetAnnotatedNodes(annotation).SingleOrDefault() is not { } syntax)
        {
            return null;
        }

        var model = (await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false))!;
        return model.GetDeclaredSymbol(syntax, cancellationToken) as INamedTypeSymbol;
    }
}
