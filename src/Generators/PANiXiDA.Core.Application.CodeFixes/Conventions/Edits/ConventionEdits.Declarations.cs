using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Formatting;

using PANiXiDA.Core.Application.CodeFixes.Conventions;
using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.CodeFixes;

internal static partial class ConventionEdits
{
    private static async Task<Solution?> EditDeclarationAsync(Document document, TypeDeclarationSyntax declaration,
        INamedTypeSymbol type, Compilation compilation, ConventionEdit edit, CancellationToken cancellationToken)
    {
        if (type.TypeKind != TypeKind.Class || type.IsAbstract || type.IsStatic || (edit.RecordOnly && !type.IsRecord)
            || type.DeclaringSyntaxReferences.Length != 1 || declaration.Modifiers.Any(token => token.IsKind(SyntaxKind.FileKeyword)))
        {
            return null;
        }

        var updated = declaration.WithoutLeadingTrivia();
        if (edit.Seal)
        {
            var sealedDeclaration = await SealDeclarationAsync(document, updated, type, cancellationToken).ConfigureAwait(false);
            if (sealedDeclaration is null)
            {
                return null;
            }

            updated = sealedDeclaration;
        }

        if (edit.Publish)
        {
            var publicDeclaration = PublishDeclaration(updated, type);
            if (publicDeclaration is null)
            {
                return null;
            }

            updated = publicDeclaration;
        }

        if (edit.MarkReadModel)
        {
            if (!await CanMarkReadModelAsync(document, type, compilation, cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            updated = (TypeDeclarationSyntax)updated.AddBaseListTypes(SyntaxFactory.SimpleBaseType(
                SyntaxFactory.ParseTypeName(ApplicationMetadataNames.GlobalNamespacePrefix + ApplicationMetadataNames.ReadModel)));
        }

        var root = await declaration.SyntaxTree.GetRootAsync(cancellationToken).ConfigureAwait(false);
        return document.WithSyntaxRoot(root.ReplaceNode(declaration, updated
            .WithLeadingTrivia(declaration.GetLeadingTrivia()).WithAdditionalAnnotations(Formatter.Annotation))).Project.Solution;
    }

    private static async Task<TypeDeclarationSyntax?> SealDeclarationAsync(Document document, TypeDeclarationSyntax declaration,
        INamedTypeSymbol type, CancellationToken cancellationToken)
    {
        if (type.IsSealed || type.GetMembers().Any(member => !member.IsImplicitlyDeclared && !member.IsOverride
            && (member.IsVirtual || member.DeclaredAccessibility is Accessibility.Protected or Accessibility.ProtectedAndInternal or Accessibility.ProtectedOrInternal))
            || await HasDerivedClassAsync(document, type, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var index = declaration.Modifiers.IndexOf(SyntaxKind.PartialKeyword);
        return declaration.WithModifiers(declaration.Modifiers.Insert(index >= 0 ? index : declaration.Modifiers.Count,
            SyntaxFactory.Token(SyntaxKind.SealedKeyword)));
    }

    private static TypeDeclarationSyntax? PublishDeclaration(TypeDeclarationSyntax declaration, INamedTypeSymbol type)
    {
        if (type.DeclaredAccessibility == Accessibility.Public || type.ContainingType is { } containing && !ApplicationConventions.IsPublic(containing))
        {
            return null;
        }

        var accessibility = declaration.Modifiers.Where(IsAccessibility).ToArray();
        if (accessibility.SelectMany(token => token.LeadingTrivia.Concat(token.TrailingTrivia))
            .Any(trivia => trivia.Kind() is not (SyntaxKind.WhitespaceTrivia or SyntaxKind.EndOfLineTrivia)))
        {
            return null;
        }

        var modifiers = declaration.Modifiers.Where(token => !IsAccessibility(token));
        var publicKeyword = SyntaxFactory.Token(SyntaxKind.PublicKeyword);
        return declaration.WithModifiers(SyntaxFactory.TokenList(new[] { publicKeyword }.Concat(modifiers)));
    }

    private static async Task<bool> CanMarkReadModelAsync(Document document, INamedTypeSymbol type, Compilation compilation,
        CancellationToken cancellationToken)
    {
        var marker = compilation.GetTypeByMetadataName(ApplicationMetadataNames.ReadModel);
        return marker is not null && type.IsRecord && !ApplicationSymbolFacts.Implements(type, marker)
            && CanGenerateValidator(type, marker, cancellationToken)
            && (type.IsSealed || !await HasDerivedClassAsync(document, type, cancellationToken).ConfigureAwait(false));
    }

    private static async Task<bool> HasDerivedClassAsync(Document document, INamedTypeSymbol type, CancellationToken cancellationToken)
    {
        return (await SymbolFinder.FindDerivedClassesAsync(type, document.Project.Solution, cancellationToken: cancellationToken)
            .ConfigureAwait(false)).Any();
    }

    private static bool IsAccessibility(SyntaxToken token)
    {
        return token.Kind() is SyntaxKind.PublicKeyword or SyntaxKind.InternalKeyword or SyntaxKind.PrivateKeyword or SyntaxKind.ProtectedKeyword;
    }
}
