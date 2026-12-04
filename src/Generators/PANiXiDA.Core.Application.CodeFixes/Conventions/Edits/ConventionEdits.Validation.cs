using System.Globalization;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;

namespace PANiXiDA.Core.Application.CodeFixes;

internal static partial class ConventionEdits
{
    private static async Task<Solution> KeepSourceEditsAsync(Solution original, Solution updated, CancellationToken cancellationToken)
    {
        var result = original;
        foreach (var id in updated.GetChanges(original).GetProjectChanges()
            .SelectMany(change => change.GetChangedDocuments(onlyGetDocumentsWithTextChanges: true)))
        {
            var root = await updated.GetDocument(id)!.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
            if (root is not null)
            {
                result = result.WithDocumentSyntaxRoot(id, root);
            }
        }

        return result;
    }

    internal static async Task<bool> IsValidAsync(Solution original, Solution updated, CancellationToken cancellationToken)
    {
        var changes = updated.GetChanges(original).GetProjectChanges().ToArray();
        if (changes.Length == 0)
        {
            return false;
        }

        var dependencyGraph = updated.GetProjectDependencyGraph();
        var projects = changes.Select(change => change.ProjectId)
            .SelectMany(id => dependencyGraph.GetProjectsThatTransitivelyDependOnThisProject(id).Append(id)).Distinct();

        foreach (var change in changes)
        {
            foreach (var id in change.GetChangedDocuments(onlyGetDocumentsWithTextChanges: true))
            {
                var root = await updated.GetDocument(id)!.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
                if (root?.GetAnnotatedNodesAndTokens(ConflictAnnotation.Kind).Any() == true)
                {
                    return false;
                }
            }
        }

        foreach (var id in projects)
        {
            var project = original.GetProject(id)!;
            if (!project.SupportsCompilation)
            {
                continue;
            }

            var before = (await project.GetCompilationAsync(cancellationToken).ConfigureAwait(false))!;
            var after = (await updated.GetProject(id)!.GetCompilationAsync(cancellationToken).ConfigureAwait(false))!;
            if (IntroducesCompilerErrors(before, after, cancellationToken))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IntroducesCompilerErrors(Compilation before, Compilation after, CancellationToken cancellationToken)
    {
        var oldErrors = CompilerErrors(before, cancellationToken).GroupBy(ErrorKey).ToDictionary(group => group.Key, group => group.Count());
        foreach (var error in CompilerErrors(after, cancellationToken))
        {
            var key = ErrorKey(error);
            if (!oldErrors.TryGetValue(key, out var count) || count == 0)
            {
                return true;
            }

            oldErrors[key] = count - 1;
        }

        return false;
    }

    private static IEnumerable<Diagnostic> CompilerErrors(Compilation compilation, CancellationToken cancellationToken)
    {
        return compilation.GetDiagnostics(cancellationToken).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }

    private static (string Id, string Message) ErrorKey(Diagnostic diagnostic)
    {
        return (diagnostic.Id, diagnostic.GetMessage(CultureInfo.InvariantCulture));
    }
}
