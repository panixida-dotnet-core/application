using System.Collections.Immutable;
using System.Composition;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;

using PANiXiDA.Core.Application.Analyzers.Architecture;

namespace PANiXiDA.Core.Application.CodeFixes;

/// <summary>
/// Removes an explicit class keyword from record class declarations.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(RecordKeywordCodeFixProvider)), Shared]
public sealed partial class RecordKeywordCodeFixProvider : CodeFixProvider
{
    private const string EquivalenceKey = nameof(RecordKeywordCodeFixProvider);
    private const string Title = "Use record without class";

    /// <inheritdoc />
    public override ImmutableArray<string> FixableDiagnosticIds => [ApplicationDiagnosticIds.RecordKeyword];

    /// <inheritdoc />
    public override FixAllProvider GetFixAllProvider()
    {
        return RecordKeywordFixAll.Instance;
    }

    /// <inheritdoc />
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await ConventionEdits.GetEditableRootAsync(context.Document, context.CancellationToken).ConfigureAwait(false);
        if (root is null)
        {
            return;
        }

        foreach (var diagnostic in context.Diagnostics)
        {
            if (diagnostic.Location.SourceTree != root.SyntaxTree || !root.FullSpan.Contains(diagnostic.Location.SourceSpan))
            {
                continue;
            }

            var keyword = root.FindToken(diagnostic.Location.SourceSpan.Start);
            if (!keyword.IsKind(SyntaxKind.ClassKeyword) || keyword.Parent is not RecordDeclarationSyntax record
                || keyword.LeadingTrivia.Concat(keyword.TrailingTrivia).Any(trivia => trivia.IsDirective))
            {
                continue;
            }

            context.RegisterCodeFix(CodeAction.Create(Title, _ =>
            {
                var recordKeyword = record.Keyword.WithTrailingTrivia(record.Keyword.TrailingTrivia
                    .AddRange(keyword.LeadingTrivia).AddRange(keyword.TrailingTrivia));
                var replacement = record.WithKeyword(recordKeyword).WithClassOrStructKeyword(default)
                    .WithAdditionalAnnotations(Formatter.Annotation);
                return Task.FromResult(context.Document.WithSyntaxRoot(root.ReplaceNode(record, replacement)));
            }, EquivalenceKey), diagnostic);
        }
    }
}
