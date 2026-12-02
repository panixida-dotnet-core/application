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
public sealed class RecordKeywordCodeFixProvider : CodeFixProvider
{
    private const string EquivalenceKey = nameof(RecordKeywordCodeFixProvider);

    /// <inheritdoc />
    public override ImmutableArray<string> FixableDiagnosticIds => [ApplicationRules.RecordKeyword.Id];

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

            context.RegisterCodeFix(CodeAction.Create("Use record without class", _ =>
            {
                var recordKeyword = record.Keyword.WithTrailingTrivia(record.Keyword.TrailingTrivia
                    .AddRange(keyword.LeadingTrivia).AddRange(keyword.TrailingTrivia));
                var replacement = record.WithKeyword(recordKeyword).WithClassOrStructKeyword(default)
                    .WithAdditionalAnnotations(Formatter.Annotation);
                return Task.FromResult(context.Document.WithSyntaxRoot(root.ReplaceNode(record, replacement)));
            }, EquivalenceKey), diagnostic);
        }
    }

    private sealed class RecordKeywordFixAll : FixAllProvider
    {
        internal static RecordKeywordFixAll Instance { get; } = new();

        public override IEnumerable<FixAllScope> GetSupportedFixAllScopes()
        {
            return WellKnownFixAllProviders.BatchFixer.GetSupportedFixAllScopes();
        }

        public override Task<CodeAction?> GetFixAsync(FixAllContext fixAllContext)
        {
            if (fixAllContext.CodeActionEquivalenceKey is not null)
            {
                return WellKnownFixAllProviders.BatchFixer.GetFixAsync(fixAllContext);
            }

            var diagnostics = new ContextDiagnostics(fixAllContext);
            var batchContext = fixAllContext.Document is { } document
                ? new FixAllContext(document, fixAllContext.CodeFixProvider, fixAllContext.Scope, EquivalenceKey, fixAllContext.DiagnosticIds,
                    diagnostics, fixAllContext.CancellationToken)
                : new FixAllContext(fixAllContext.Project, fixAllContext.CodeFixProvider, fixAllContext.Scope, EquivalenceKey, fixAllContext.DiagnosticIds,
                    diagnostics, fixAllContext.CancellationToken);
            return WellKnownFixAllProviders.BatchFixer.GetFixAsync(batchContext);
        }
    }

    internal sealed class ContextDiagnostics(FixAllContext context) : FixAllContext.DiagnosticProvider
    {
        public override async Task<IEnumerable<Diagnostic>> GetDocumentDiagnosticsAsync(Document document, CancellationToken cancellationToken)
        {
            return await context.GetDocumentDiagnosticsAsync(document).ConfigureAwait(false);
        }

        public override async Task<IEnumerable<Diagnostic>> GetProjectDiagnosticsAsync(Project project, CancellationToken cancellationToken)
        {
            return await context.GetProjectDiagnosticsAsync(project).ConfigureAwait(false);
        }

        public override async Task<IEnumerable<Diagnostic>> GetAllDiagnosticsAsync(Project project, CancellationToken cancellationToken)
        {
            return await context.GetAllDiagnosticsAsync(project).ConfigureAwait(false);
        }
    }
}
