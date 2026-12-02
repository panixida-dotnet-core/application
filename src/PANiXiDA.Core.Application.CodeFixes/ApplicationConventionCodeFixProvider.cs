using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Composition;
using System.Runtime.CompilerServices;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using PANiXiDA.Core.Application.Analyzers.Architecture;

namespace PANiXiDA.Core.Application.CodeFixes;

/// <summary>
/// Applies application conventions with solution-wide reference updates where required.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(ApplicationConventionCodeFixProvider)), Shared]
public sealed class ApplicationConventionCodeFixProvider : CodeFixProvider
{
    private const string EquivalenceKey = nameof(ApplicationConventionCodeFixProvider);
    private const string Title = "Apply Application convention";

    private static readonly ConditionalWeakTable<Solution, ConcurrentDictionary<(DocumentId, Diagnostic), Solution?>> RegistrationResults = new();

    /// <inheritdoc />
    public override ImmutableArray<string> FixableDiagnosticIds =>
    [
        ApplicationRules.ValidatorVisibility.Id, ApplicationRules.SealHandler.Id, ApplicationRules.RoleSuffix.Id,
        ApplicationRules.ReadModelMarker.Id, ApplicationRules.RecordShape.Id, ApplicationRules.FeatureLayout.Id,
        ApplicationRules.UseCaseParts.Id, ApplicationRules.Abstractions.Id, ApplicationRules.RepositoryLocation.Id,
        ApplicationRules.RepositoryName.Id, ApplicationRules.InjectedRepositoryName.Id, ApplicationRules.SealValidator.Id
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

    internal sealed class TrackedEdit(DocumentId documentId, SyntaxAnnotation annotation, ConventionEdit edit)
    {
        internal DocumentId DocumentId { get; } = documentId;
        internal SyntaxAnnotation Annotation { get; } = annotation;
        internal ConventionEdit Edit { get; } = edit;
    }

    internal static async Task<Solution?> ApplyEditsAsync(Solution solution, List<TrackedEdit> edits, CancellationToken cancellationToken)
    {
        var changed = false;
        foreach (var item in edits.OrderBy(item => item.Edit.Order))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var document = solution.GetDocument(item.DocumentId)!;
            var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
            if (root!.GetAnnotatedNodes(item.Annotation).SingleOrDefault() is not { } node)
            {
                continue;
            }

            if (await ConventionEdits.ApplyAsync(document, node, item.Edit, cancellationToken).ConfigureAwait(false) is { } updated)
            {
                solution = updated;
                changed = true;
            }
        }

        return changed ? solution : null;
    }

    private sealed class ConventionFixAll : FixAllProvider
    {
        internal static ConventionFixAll Instance { get; } = new();

        public override async Task<CodeAction?> GetFixAsync(FixAllContext fixAllContext)
        {
            if (fixAllContext.CodeActionEquivalenceKey is not (null or EquivalenceKey))
            {
                return null;
            }

            var diagnostics = await GetDiagnosticsAsync(fixAllContext).ConfigureAwait(false);
            var solution = fixAllContext.Solution;
            var edits = new List<TrackedEdit>();
            foreach (var group in diagnostics.Where(diagnostic => diagnostic.Location.SourceTree is not null)
                .GroupBy(diagnostic => diagnostic.Location.SourceTree))
            {
                if (fixAllContext.Solution.GetDocument(group.Key) is not { } document
                    || await ConventionEdits.GetEditableRootAsync(document, fixAllContext.CancellationToken).ConfigureAwait(false) is not { } root)
                {
                    continue;
                }

                var annotations = TrackEdits(root, document.Id, group, edits);
                if (annotations.Count > 0)
                {
                    var annotated = root.ReplaceNodes(annotations.Keys,
                        (original, updated) => updated.WithAdditionalAnnotations(annotations[original]));
                    solution = solution.WithDocumentSyntaxRoot(document.Id, annotated);
                }
            }

            if (edits.Count == 0)
            {
                return null;
            }

            var updatedSolution = await ApplyEditsAsync(solution, edits, fixAllContext.CancellationToken).ConfigureAwait(false);
            return updatedSolution is null ? null : CodeAction.Create(Title, _ => Task.FromResult(updatedSolution), EquivalenceKey);
        }

        private static Dictionary<SyntaxNode, SyntaxAnnotation> TrackEdits(SyntaxNode root, DocumentId documentId,
            IEnumerable<Diagnostic> diagnostics, List<TrackedEdit> edits)
        {
            var annotations = new Dictionary<SyntaxNode, SyntaxAnnotation>();
            foreach (var diagnostic in diagnostics.OrderBy(diagnostic => diagnostic.Location.SourceSpan.Start))
            {
                if (GetCandidate(root, diagnostic) is not { } candidate)
                {
                    continue;
                }

                if (!annotations.TryGetValue(candidate.Node, out var annotation))
                {
                    annotation = new SyntaxAnnotation();
                    annotations.Add(candidate.Node, annotation);
                }

                edits.Add(new TrackedEdit(documentId, annotation, candidate.Edit));
            }

            return annotations;
        }

        private static async Task<ImmutableArray<Diagnostic>> GetDiagnosticsAsync(FixAllContext context)
        {
            if (context.Scope == FixAllScope.Document && context.Document is { } document)
            {
                return await context.GetDocumentDiagnosticsAsync(document).ConfigureAwait(false);
            }

            var projects = context.Scope == FixAllScope.Solution ? context.Solution.Projects : [context.Project];
            var diagnostics = await Task.WhenAll(projects.Where(project => project.Language == LanguageNames.CSharp)
                .Select(project => context.GetAllDiagnosticsAsync(project))).ConfigureAwait(false);
            return [.. diagnostics.SelectMany(project => project)];
        }
    }
}
