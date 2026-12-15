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
        private const string BuildOutputFolder = "bin";
        private const string IntermediateOutputFolder = "obj";

        internal void AnalyzeAbstractions(SemanticModelAnalysisContext context)
        {
            if (context.IsGeneratedCode)
            {
                return;
            }

            var tree = context.SemanticModel.SyntaxTree;
            var sourceFolders = _layout.SourceFolders(tree);
            var pathFolders = sourceFolders ?? Path.GetDirectoryName(ApplicationFilePaths.Normalize(tree.FilePath))?.Split('/') ?? [];
            if (pathFolders.Contains(BuildOutputFolder, StringComparer.OrdinalIgnoreCase)
                || pathFolders.Contains(IntermediateOutputFolder, StringComparer.OrdinalIgnoreCase))
            {
                return;
            }

            var inAbstractionsFolder = pathFolders.Contains(ApplicationLayout.AbstractionsFolder, StringComparer.OrdinalIgnoreCase);
            var root = tree.GetRoot(context.CancellationToken);
            var hasDeclaration = false;
            foreach (var declaration in root.DescendantNodes(static node => node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax or TypeDeclarationSyntax))
            {
                if (declaration is not (BaseTypeDeclarationSyntax or DelegateDeclarationSyntax))
                {
                    continue;
                }

                hasDeclaration = true;
                if (context.SemanticModel.GetDeclaredSymbol(declaration, context.CancellationToken) is INamedTypeSymbol type)
                {
                    var identifier = declaration is BaseTypeDeclarationSyntax named ? named.Identifier : ((DelegateDeclarationSyntax)declaration).Identifier;
                    AnalyzeAbstractionDeclaration(context, type, identifier.GetLocation(), sourceFolders, inAbstractionsFolder);
                }
            }

            if (inAbstractionsFolder && !hasDeclaration)
            {
                context.ReportDiagnostic(Diagnostic.Create(ApplicationRules.Abstractions, root.GetFirstToken(includeZeroWidth: true).GetLocation(),
                    ApplicationFilePaths.FileName(tree)));
            }
        }

        private void AnalyzeAbstractionDeclaration(SemanticModelAnalysisContext context, INamedTypeSymbol type, Location location,
            string[]? sourceFolders, bool inAbstractionsFolder)
        {
            var namespaceFolders = _layout.NamespaceFolders(type);
            var inAbstractionsNamespace = ApplicationLayout.HasAbstractions(namespaceFolders ?? type.ContainingNamespace.ToDisplayString().Split('.'));
            if (!inAbstractionsFolder && !inAbstractionsNamespace)
            {
                return;
            }

            var allowed = type.TypeKind is TypeKind.Interface or TypeKind.Delegate
                || type is { TypeKind: TypeKind.Class, IsAbstract: true, IsStatic: false };
            var tree = context.SemanticModel.SyntaxTree;
            var matchingFile = ApplicationFilePaths.FileName(tree) == type.Name;
            var matchingFolders = !_layout.HasProjectDirectory || (sourceFolders is not null && namespaceFolders is not null
                && sourceFolders.SequenceEqual(namespaceFolders, StringComparer.Ordinal));
            if (allowed && inAbstractionsNamespace && matchingFile && matchingFolders)
            {
                return;
            }

            var expectedNamespace = allowed && matchingFile ? _layout.NamespaceFromFile(tree, IsAbstractionsFolder) : null;
            context.ReportDiagnostic(CreateFixDiagnostic(ApplicationRules.Abstractions, location, null, expectedNamespace, type));
        }
    }
}
