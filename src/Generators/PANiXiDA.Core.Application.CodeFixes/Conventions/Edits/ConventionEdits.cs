using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using PANiXiDA.Core.Application.CodeFixes.Conventions;

namespace PANiXiDA.Core.Application.CodeFixes;

internal static partial class ConventionEdits
{
    internal static async Task<SyntaxNode?> GetEditableRootAsync(Document document, CancellationToken cancellationToken)
    {
        return document is SourceGeneratedDocument
            ? null
            : await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
    }

    internal static async Task<Solution?> ApplyAsync(Document document, SyntaxNode node, ConventionEdit edit,
        CancellationToken cancellationToken)
    {
        var model = (await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false))!;
        var original = document.Project.Solution;
        if (model.GetDeclaredSymbol(node, cancellationToken) is not { } symbol)
        {
            return null;
        }

        Solution? updated;
        if (edit.Seal || edit.Publish || edit.MarkReadModel)
        {
            updated = symbol is INamedTypeSymbol type && node is TypeDeclarationSyntax declaration
                ? await EditDeclarationAsync(document, declaration, type, model.Compilation, edit, cancellationToken).ConfigureAwait(false)
                : null;
        }
        else
        {
            updated = await EditNameAsync(document, node, symbol, model.Compilation, edit, cancellationToken).ConfigureAwait(false);
        }

        if (updated is null)
        {
            return null;
        }

        var sourceEdits = await KeepSourceEditsAsync(original, updated, cancellationToken).ConfigureAwait(false);
        return await IsValidAsync(original, sourceEdits, cancellationToken).ConfigureAwait(false) ? sourceEdits : null;
    }
}
