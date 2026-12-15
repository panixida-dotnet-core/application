using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Application.Analyzers.Architecture.Layout;
using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.Analyzers.Architecture;

public sealed partial class ApplicationArchitectureAnalyzer
{
    private sealed partial class Conventions
    {
        private const string AbstractionKind = "must be an interface, non-static abstract class or delegate in Abstractions";
        private const string AbstractionPlacement = "must use a matching Abstractions namespace and file";
        private const string EmptyAbstractionFile = "must declare an abstraction";

        internal void AnalyzeAbstractions(SemanticModelAnalysisContext context)
        {
            var tree = context.SemanticModel.SyntaxTree;
            var physical = _sources.IsPhysical(tree);
            var sourceFolders = physical ? _layout.SourceFolders(tree) : null;
            var pathFolders = physical ? ApplicationLayout.PathFolders(tree, sourceFolders) : [];
            if (ApplicationLayout.IsBuildOutput(pathFolders))
            {
                return;
            }

            var inAbstractionsFolder = pathFolders.Contains(ApplicationLayout.AbstractionsFolder, StringComparer.OrdinalIgnoreCase);
            var root = tree.GetRoot(context.CancellationToken);
            var declarations = root.DescendantNodes(static node => node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax or TypeDeclarationSyntax)
                .Where(static declaration => declaration is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax);
            var hasDeclaration = false;
            foreach (var declaration in declarations)
            {
                hasDeclaration = true;
                if (context.SemanticModel.GetDeclaredSymbol(declaration, context.CancellationToken) is INamedTypeSymbol type)
                {
                    var identifier = declaration is BaseTypeDeclarationSyntax named ? named.Identifier : ((DelegateDeclarationSyntax)declaration).Identifier;
                    AnalyzeAbstractionDeclaration(context, type, identifier.GetLocation(), sourceFolders, (physical, inAbstractionsFolder));
                }
            }

            if (inAbstractionsFolder && !hasDeclaration)
            {
                var properties = context.IsGeneratedCode ? ApplicationRules.GeneratedProperties : null;
                context.ReportDiagnostic(Diagnostic.Create(ApplicationRules.Abstractions, root.GetFirstToken(includeZeroWidth: true).GetLocation(),
                    properties, ApplicationFilePaths.FileName(tree), EmptyAbstractionFile));
            }
        }

        private void AnalyzeAbstractionDeclaration(SemanticModelAnalysisContext context, INamedTypeSymbol type, Location location,
            string[]? sourceFolders, (bool Physical, bool InAbstractionsFolder) source)
        {
            var namespaceFolders = _layout.NamespaceFolders(type);
            var inAbstractionsNamespace = ApplicationLayout.HasAbstractions(namespaceFolders ?? type.ContainingNamespace.ToDisplayString().Split('.'));
            if (!source.InAbstractionsFolder && !inAbstractionsNamespace)
            {
                return;
            }

            var allowed = type.TypeKind is TypeKind.Interface or TypeKind.Delegate
                || type is { TypeKind: TypeKind.Class, IsAbstract: true, IsStatic: false };
            var tree = context.SemanticModel.SyntaxTree;
            var matchingFile = ApplicationFilePaths.FileName(tree) == type.Name;
            var matchingSource = inAbstractionsNamespace && matchingFile && MatchesProjectNamespace(sourceFolders, namespaceFolders);
            if (allowed && (!source.Physical || matchingSource))
            {
                return;
            }

            var requirement = allowed ? AbstractionPlacement : AbstractionKind;
            if (context.IsGeneratedCode || !source.Physical)
            {
                context.ReportDiagnostic(Diagnostic.Create(ApplicationRules.Abstractions, location, ApplicationRules.GeneratedProperties, type, requirement));
            }
            else
            {
                var expectedNamespace = allowed && matchingFile ? _layout.NamespaceFromFile(tree, IsAbstractionsFolder) : null;
                context.ReportDiagnostic(CreateFixDiagnostic(ApplicationRules.Abstractions, location, null, expectedNamespace, type, requirement));
            }
        }

        private bool MatchesProjectNamespace(string[]? sourceFolders, string[]? namespaceFolders)
        {
            return !_layout.HasProjectDirectory || (sourceFolders is not null && namespaceFolders is not null
                && sourceFolders.SequenceEqual(namespaceFolders, StringComparer.Ordinal));
        }
    }
}
