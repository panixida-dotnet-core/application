using System.Globalization;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Rename;

using PANiXiDA.Core.Application.Analyzers.Architecture;
using PANiXiDA.Core.Application.SourceGenerators.Querying.Sorting;

namespace PANiXiDA.Core.Application.CodeFixes;

internal static class ConventionEdits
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
                SyntaxFactory.ParseTypeName("global::" + ApplicationSymbols.ReadModelName)));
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
        if (type.DeclaredAccessibility == Accessibility.Public || type.ContainingType is { } containing && !ApplicationSymbols.IsPublic(containing))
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
        var marker = compilation.GetTypeByMetadataName(ApplicationSymbols.ReadModelName);
        return marker is not null && type.IsRecord && !ApplicationSymbols.Implements(type, marker)
            && CanGenerateValidator(type, marker, cancellationToken)
            && (type.IsSealed || !await HasDerivedClassAsync(document, type, cancellationToken).ConfigureAwait(false));
    }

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

    internal static async Task<Solution?> RenameRepositoryParametersAsync(Document document, SyntaxAnnotation repositoryAnnotation,
        string oldParameterName, CancellationToken cancellationToken)
    {
        var repository = await GetAnnotatedTypeAsync(document, repositoryAnnotation, cancellationToken).ConfigureAwait(false);
        if (repository is null)
        {
            return null;
        }

        var solution = document.Project.Solution;
        var expectedName = ApplicationSymbols.RepositoryParameterName(repository)!;
        var references = await SymbolFinder.FindReferencesAsync(repository, solution, cancellationToken).ConfigureAwait(false);
        var groups = references.SelectMany(reference => reference.Locations).GroupBy(reference => reference.Document.Id);
        var parameters = new List<(DocumentId DocumentId, SyntaxAnnotation Annotation)>();

        foreach (var group in groups)
        {
            if (solution.GetDocument(group.Key) is not { } usage
                || !usage.Project.AssemblyName.EndsWith(ApplicationSymbols.ApplicationSuffix, StringComparison.Ordinal))
            {
                continue;
            }

            var root = (await usage.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false))!;
            var model = (await usage.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false))!;
            var matching = group.Select(reference => root.FindToken(reference.Location.SourceSpan.Start).Parent?
                    .FirstAncestorOrSelf<ParameterSyntax>())
                .OfType<ParameterSyntax>()
                .Distinct()
                .Where(syntax => model.GetDeclaredSymbol(syntax, cancellationToken) is IParameterSymbol symbol
                    && symbol.Name == oldParameterName && symbol.ContainingSymbol is IMethodSymbol { MethodKind: MethodKind.Constructor }
                    && ApplicationSymbols.Same(symbol.Type.OriginalDefinition, repository.OriginalDefinition))
                .ToDictionary(syntax => syntax, _ => new SyntaxAnnotation());

            if (matching.Count > 0)
            {
                solution = solution.WithDocumentSyntaxRoot(usage.Id, root.ReplaceNodes(matching.Keys,
                    (original, updated) => updated.WithAdditionalAnnotations(matching[original])));
                parameters.AddRange(matching.Values.Select(annotation => (usage.Id, annotation)));
            }
        }

        return await RenameParametersAsync(solution, parameters, expectedName, cancellationToken).ConfigureAwait(false);
    }

    internal static async Task<Solution?> RenameParametersAsync(Solution solution,
        IReadOnlyList<(DocumentId DocumentId, SyntaxAnnotation Annotation)> parameters, string expectedName,
        CancellationToken cancellationToken)
    {
        foreach (var parameter in parameters)
        {
            var usage = solution.GetDocument(parameter.DocumentId)!;
            var root = (await usage.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false))!;
            var model = (await usage.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false))!;
            var syntax = root.GetAnnotatedNodes(parameter.Annotation).OfType<ParameterSyntax>().SingleOrDefault();
            if (syntax is null)
            {
                return null;
            }

            var symbol = model.GetDeclaredSymbol(syntax, cancellationToken)!;
            if (!CanRenameParameter(symbol, expectedName))
            {
                return null;
            }

            solution = await Renamer.RenameSymbolAsync(solution, symbol, default, expectedName, cancellationToken)
                .ConfigureAwait(false);
        }

        return solution;
    }

    private static bool CanRenameParameter(IParameterSymbol parameter, string expectedName)
    {
        return SyntaxFacts.IsValidIdentifier(expectedName)
            && parameter.ContainingSymbol is IMethodSymbol { MethodKind: MethodKind.Constructor } constructor
            && !constructor.Parameters.Any(candidate => candidate.Name == expectedName)
            && !parameter.ContainingType.GetMembers(expectedName).Any()
            && !parameter.IsImplicitlyDeclared;
    }

    private static async Task<bool> CanChangeSortingNamesAsync(Document document, INamedTypeSymbol type, Compilation compilation,
        string name, string? targetNamespace, CancellationToken cancellationToken)
    {
        var marker = compilation.GetTypeByMetadataName(ApplicationSymbols.ReadModelName);
        var affected = new[] { type }.Concat(ApplicationSymbols.Types(type, cancellationToken))
            .Where(candidate => ApplicationSymbols.Implements(candidate, marker));
        var destination = targetNamespace is null ? type.ContainingNamespace : FindNamespace(compilation.GlobalNamespace, targetNamespace.Split('.'));
        foreach (var model in affected)
        {
            var targetName = SortingValidatorGenerator.GetValidatorName(model, containing =>
                ApplicationSymbols.Same(containing, type) ? name : containing.Name);
            if (destination?.GetTypeMembers(targetName).Length > 0)
            {
                return false;
            }

            var generated = compilation.GetTypeByMetadataName(SortingValidatorGenerator.GetQualifiedValidatorName(model));
            if (generated is not null && (await SymbolFinder.FindReferencesAsync(generated, document.Project.Solution, cancellationToken)
                .ConfigureAwait(false)).Any(reference => reference.Locations.Any()))
            {
                return false;
            }
        }

        return true;
    }

    private static bool CanGenerateValidator(INamedTypeSymbol model, INamedTypeSymbol marker,
        CancellationToken cancellationToken)
    {
        for (var type = model; type is not null; type = type.ContainingType)
        {
            if (type.IsGenericType)
            {
                return false;
            }
        }

        var name = SortingValidatorGenerator.GetValidatorName(model);
        if (model.ContainingNamespace.GetTypeMembers(name).Length > 0
            || ApplicationSymbols.Types(model.ContainingNamespace, cancellationToken).Any(type =>
                !type.IsAbstract && SymbolEqualityComparer.Default.Equals(type.ContainingNamespace, model.ContainingNamespace)
                && ApplicationSymbols.Implements(type, marker) && SortingValidatorGenerator.GetValidatorName(type) == name))
        {
            return false;
        }

        var paths = SortingValidatorGenerator.GetPaths(model, cancellationToken);
        return paths.Count == paths.Distinct(StringComparer.OrdinalIgnoreCase).Count();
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

    private static bool HasTypeConflict(INamespaceOrTypeSymbol container, string name, int arity)
    {
        return container.GetMembers(name).Any(member => member is not INamedTypeSymbol type || type.Arity == arity);
    }

    private static INamespaceSymbol? FindNamespace(INamespaceSymbol? current, IEnumerable<string> segments)
    {
        foreach (var segment in segments)
        {
            current = current?.GetNamespaceMembers().FirstOrDefault(candidate => candidate.Name == segment);
        }

        return current;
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
