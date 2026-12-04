using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Application.Analyzers.Architecture.Layout;

namespace PANiXiDA.Core.Application.Analyzers.Architecture;

/// <summary>
/// Checks application contracts and configured feature conventions.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed partial class ApplicationArchitectureAnalyzer : DiagnosticAnalyzer
{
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
            if (!ApplicationSymbols.IsApplication(compilation.Assembly))
            {
                return;
            }

            var symbols = new ApplicationSymbols(compilation);
            if (symbols.ReadModel is null)
            {
                return;
            }

            var options = start.Options.AnalyzerConfigOptionsProvider.GlobalOptions;
            options.TryGetValue("build_property.ProjectDir", out var directory);
            var conventions = new Conventions(compilation, symbols, new ApplicationLayout(compilation.Assembly.Name, directory),
                ApplicationConventions.Enabled(options, ApplicationConventions.PublicValidatorsOption),
                ApplicationConventions.Enabled(options, ApplicationSymbols.FeatureLayoutOption),
                ApplicationConventions.Enabled(options, ApplicationSymbols.AbstractionsOption),
                start.CancellationToken);
            start.RegisterSymbolAction(conventions.Analyze, SymbolKind.NamedType);
        });
    }
}
