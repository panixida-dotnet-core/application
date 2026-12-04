using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Rename;

using PANiXiDA.Core.Application.CodeFixes.Conventions.Edits;

namespace PANiXiDA.Core.Application.CodeFixes;

internal static partial class ConventionEdits
{
    private static async Task<Document?> MoveNamespaceAsync(Document document, SyntaxAnnotation annotation, Compilation compilation, string targetNamespace,
        string name, CancellationToken cancellationToken)
    {
        var project = document.Project;
        var assemblyName = project.AssemblyName;
        var prefix = assemblyName + ".";
        var defaultNamespace = project.DefaultNamespace;
        var folders = document.Folders;
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        var type = await GetAnnotatedTypeAsync(document, annotation, cancellationToken).ConfigureAwait(false);
        if (type is null || type.ContainingType is not null || type.DeclaringSyntaxReferences.Length != 1
            || root is not CompilationUnitSyntax unit || unit.Members.Count != 1
            || unit.Members[0] is BaseNamespaceDeclarationSyntax { Members.Count: not 1 }
            || root.DescendantNodes().OfType<BaseNamespaceDeclarationSyntax>().Count() > 1
            || !targetNamespace.StartsWith(prefix, StringComparison.Ordinal))
        {
            return null;
        }

        var targetFolders = targetNamespace.Substring(prefix.Length).Split('.');
        var target = FindNamespace(compilation.GlobalNamespace, targetNamespace.Split('.'));
        if (target is not null && HasTypeConflict(target, name, type.Arity))
        {
            return null;
        }

        var references = await NamespaceReferenceEdits.TrackAsync(project.Solution, type, cancellationToken).ConfigureAwait(false);
        var working = references.Solution.WithProjectDefaultNamespace(project.Id, assemblyName)
            .WithDocumentFolders(document.Id, []).GetDocument(document.Id)!;
        var actionSet = await Renamer.RenameDocumentAsync(working, default, newDocumentName: null, newDocumentFolders: targetFolders,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (actionSet.ApplicableActions.IsEmpty)
        {
            return null;
        }

        var updated = await actionSet.UpdateSolutionAsync(working.Project.Solution, cancellationToken).ConfigureAwait(false);
        var restored = updated.WithProjectDefaultNamespace(project.Id, defaultNamespace).WithDocumentFolders(document.Id, folders)
            .GetDocument(document.Id)!;
        return await RepairMovedReferencesAsync(references, restored, annotation, targetNamespace, cancellationToken).ConfigureAwait(false);
    }

    internal static async Task<Document?> RepairMovedReferencesAsync(NamespaceReferenceEdits references, Document document,
        SyntaxAnnotation annotation, string targetNamespace, CancellationToken cancellationToken)
    {
        var movedType = await GetAnnotatedTypeAsync(document, annotation, cancellationToken).ConfigureAwait(false);
        if (movedType?.ContainingNamespace.ToDisplayString() != targetNamespace)
        {
            return null;
        }

        var repaired = await references.UpdateQualifiedReferencesAsync(document.Project.Solution, movedType, cancellationToken)
            .ConfigureAwait(false);
        return repaired.GetDocument(document.Id);
    }

    private static INamespaceSymbol? FindNamespace(INamespaceSymbol? current, IEnumerable<string> segments)
    {
        foreach (var segment in segments)
        {
            current = current?.GetNamespaceMembers().FirstOrDefault(candidate => candidate.Name == segment);
        }

        return current;
    }
}
