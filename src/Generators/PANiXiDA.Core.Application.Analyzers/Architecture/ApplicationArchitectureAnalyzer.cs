using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Application.Analyzers.Architecture.Layout;
using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.Analyzers.Architecture;

/// <summary>
/// Checks application contracts and feature conventions.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed partial class ApplicationArchitectureAnalyzer : DiagnosticAnalyzer
{
    private const string ProjectDirectoryOption = "build_property.ProjectDir";

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ApplicationRules.All;

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.RegisterCompilationStartAction(static start =>
        {
            var compilation = start.Compilation;
            if (!ApplicationConventions.IsApplication(compilation.Assembly))
            {
                return;
            }

            var symbols = new ApplicationSymbols(compilation);
            if (symbols.ReadModel is null)
            {
                return;
            }

            var options = start.Options.AnalyzerConfigOptionsProvider;
            options.GlobalOptions.TryGetValue(ProjectDirectoryOption, out var directory);
            var layout = new ApplicationLayout(compilation.Assembly.Name, directory);
            var conventions = new Conventions(compilation, symbols, layout, new ApplicationSourceFiles(compilation, options, layout),
                start.CancellationToken);
            start.RegisterSymbolAction(conventions.Analyze, SymbolKind.NamedType);
            start.RegisterSemanticModelAction(conventions.AnalyzeAbstractions);
            start.RegisterCompilationEndAction(conventions.AnalyzeAggregateFilters);
        });
    }
}
