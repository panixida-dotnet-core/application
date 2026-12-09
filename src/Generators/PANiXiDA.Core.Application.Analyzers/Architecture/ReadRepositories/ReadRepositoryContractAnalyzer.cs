using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.Analyzers.Architecture;

/// <summary>
/// Checks read repository interfaces in every assembly that references the contract.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ReadRepositoryContractAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        [ApplicationRules.ReadRepositoryLayer, ApplicationRules.ByReferenceReadModel];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.RegisterCompilationStartAction(static start =>
        {
            if (ApplicationAnalyzerOptions.IsTestProject(start.Options))
            {
                return;
            }

            var symbols = new ApplicationSymbols(start.Compilation);
            if (symbols.ReadRepository is null)
            {
                return;
            }

            var readSide = new ReadSideContracts(start.Compilation, symbols);
            var isApplication = ApplicationConventions.IsApplication(start.Compilation.Assembly);
            start.RegisterSymbolAction(context => AnalyzeRepository(context, symbols.ReadRepository, readSide, isApplication),
                SymbolKind.NamedType);
        });
    }

    private static void AnalyzeRepository(SymbolAnalysisContext context, INamedTypeSymbol readRepository,
        ReadSideContracts readSide, bool isApplication)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        if (type.TypeKind != TypeKind.Interface || !ApplicationSymbols.Contracts(type, readRepository).Any())
        {
            return;
        }

        if (!isApplication)
        {
            context.ReportDiagnostic(Diagnostic.Create(ApplicationRules.ReadRepositoryLayer, type.Locations[0], type));
        }

        var byReferenceMembers = type.GetMembers().OfType<IMethodSymbol>()
            .Where(method => method is { DeclaredAccessibility: Accessibility.Public, IsStatic: false, RefKind: not RefKind.None });
        foreach (var method in byReferenceMembers)
        {
            if (!readSide.IsByReferenceReadModelResult(method.ReturnType, context.CancellationToken))
            {
                var member = method.AssociatedSymbol ?? method;
                context.ReportDiagnostic(Diagnostic.Create(ApplicationRules.ByReferenceReadModel, member.Locations[0], member));
            }
        }
    }
}
