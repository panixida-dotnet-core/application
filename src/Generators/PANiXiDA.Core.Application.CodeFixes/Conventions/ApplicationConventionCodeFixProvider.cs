using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Composition;
using System.Runtime.CompilerServices;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using PANiXiDA.Core.Application.Analyzers.Architecture;
using PANiXiDA.Core.Application.CodeFixes.Conventions;

namespace PANiXiDA.Core.Application.CodeFixes;

/// <summary>
/// Applies application conventions with solution-wide reference updates where required.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(ApplicationConventionCodeFixProvider)), Shared]
public sealed partial class ApplicationConventionCodeFixProvider : CodeFixProvider
{
    private const string EquivalenceKey = nameof(ApplicationConventionCodeFixProvider);
    private const string Title = "Apply Application convention";

    private static readonly ConditionalWeakTable<Solution, ConcurrentDictionary<(DocumentId, Diagnostic), Solution?>> RegistrationResults = new();

    /// <inheritdoc />
    public override ImmutableArray<string> FixableDiagnosticIds =>
    [
        ApplicationDiagnosticIds.ValidatorVisibility, ApplicationDiagnosticIds.SealHandler, ApplicationDiagnosticIds.RoleSuffix,
        ApplicationDiagnosticIds.ReadModelMarker, ApplicationDiagnosticIds.RecordShape, ApplicationDiagnosticIds.FeatureLayout,
        ApplicationDiagnosticIds.UseCaseParts, ApplicationDiagnosticIds.Abstractions, ApplicationDiagnosticIds.RepositoryLocation,
        ApplicationDiagnosticIds.RepositoryName, ApplicationDiagnosticIds.InjectedRepositoryName, ApplicationDiagnosticIds.SealValidator
    ];

    /// <inheritdoc />
    public override FixAllProvider GetFixAllProvider()
    {
        return ConventionFixAll.Instance;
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
            if (GetCandidate(root, diagnostic) is not { } candidate)
            {
                continue;
            }

            var solutions = RegistrationResults.GetOrCreateValue(context.Document.Project.Solution);
            var key = (context.Document.Id, diagnostic);
            if (!solutions.TryGetValue(key, out var updated))
            {
                updated = await ConventionEdits.ApplyAsync(context.Document, candidate.Node, candidate.Edit, context.CancellationToken)
                    .ConfigureAwait(false);
                solutions.TryAdd(key, updated);
            }
            if (updated is not null)
            {
                context.RegisterCodeFix(CodeAction.Create(Title, _ => Task.FromResult(updated), EquivalenceKey), diagnostic);
            }
        }
    }

    private static Candidate? GetCandidate(SyntaxNode root, Diagnostic diagnostic)
    {
        if (!ConventionEdit.TryCreate(diagnostic, out var edit) || diagnostic.Location.SourceTree != root.SyntaxTree
            || !root.FullSpan.Contains(diagnostic.Location.SourceSpan))
        {
            return null;
        }

        var token = root.FindToken(diagnostic.Location.SourceSpan.Start);
        var node = token.Parent!.AncestorsAndSelf()
            .FirstOrDefault(candidate => candidate is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax or ParameterSyntax);
        return node is null ? null : new Candidate(node, edit);
    }

    private sealed class Candidate(SyntaxNode node, ConventionEdit edit)
    {
        internal SyntaxNode Node { get; } = node;
        internal ConventionEdit Edit { get; } = edit;
    }
}
