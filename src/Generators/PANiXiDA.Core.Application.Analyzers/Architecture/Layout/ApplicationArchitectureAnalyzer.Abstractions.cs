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
            var authored = !context.IsGeneratedCode && _sources.HasAuthoredFilePath(tree, context.CancellationToken);
            var sourceFolders = authored ? _layout.SourceFolders(tree) : null;
            var inAbstractionsFolder = authored && ApplicationLayout.PathFolders(tree, sourceFolders)
                .Contains(ApplicationLayout.AbstractionsFolder, StringComparer.OrdinalIgnoreCase);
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
                    AnalyzeAbstractionDeclaration(context, type, identifier.GetLocation(), sourceFolders, (authored, inAbstractionsFolder));
                }
            }

            if (inAbstractionsFolder && !hasDeclaration)
            {
                context.ReportDiagnostic(Diagnostic.Create(ApplicationRules.Abstractions, root.GetFirstToken(includeZeroWidth: true).GetLocation(),
                    ApplicationFilePaths.FileName(tree), EmptyAbstractionFile));
            }
        }

        private void AnalyzeAbstractionDeclaration(SemanticModelAnalysisContext context, INamedTypeSymbol type, Location location,
            string[]? sourceFolders, (bool Authored, bool InAbstractionsFolder) source)
        {
            var namespaceFolders = _layout.NamespaceFolders(type);
            var inAbstractionsNamespace = ApplicationLayout.HasAbstractions(namespaceFolders ?? type.ContainingNamespace.ToDisplayString().Split('.'));
            if (!inAbstractionsNamespace && !source.InAbstractionsFolder)
            {
                return;
            }

            var authored = source.Authored && !_sources.HasGeneratedCodeAttribute(type, context.SemanticModel.SyntaxTree);
            if (!inAbstractionsNamespace && !authored)
            {
                return;
            }

            var allowed = type.TypeKind is TypeKind.Interface or TypeKind.Delegate
                || type is { TypeKind: TypeKind.Class, IsAbstract: true, IsStatic: false };
            if (!allowed)
            {
                var properties = authored ? null : ApplicationRules.GeneratedProperties;
                context.ReportDiagnostic(Diagnostic.Create(ApplicationRules.Abstractions, location, properties, type, AbstractionKind));
            }
            else if (authored)
            {
                AnalyzeAbstractionPlacement(context, type, location, sourceFolders, namespaceFolders, inAbstractionsNamespace);
            }
        }

        private void AnalyzeAbstractionPlacement(SemanticModelAnalysisContext context, INamedTypeSymbol type, Location location,
            string[]? sourceFolders, string[]? namespaceFolders, bool inAbstractionsNamespace)
        {
            var tree = context.SemanticModel.SyntaxTree;
            var matchingFile = ApplicationFilePaths.FileName(tree) == type.Name;
            var matchingFolders = !_layout.HasProjectDirectory || (sourceFolders is not null && namespaceFolders is not null
                && sourceFolders.SequenceEqual(namespaceFolders, StringComparer.Ordinal));
            if (inAbstractionsNamespace && matchingFile && matchingFolders)
            {
                return;
            }

            var expectedNamespace = matchingFile ? _layout.NamespaceFromFile(tree, IsAbstractionsFolder) : null;
            context.ReportDiagnostic(CreateFixDiagnostic(ApplicationRules.Abstractions, location, null, expectedNamespace, type, AbstractionPlacement));
        }
    }
}
