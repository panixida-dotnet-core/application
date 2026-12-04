using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Application.Analyzers.Architecture.Layout;
using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.Analyzers.Architecture;

/// <summary>
/// Checks application contracts and configured feature conventions.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed partial class ApplicationArchitectureAnalyzer : DiagnosticAnalyzer
{
    private const string ProjectDirectoryOption = "build_property.ProjectDir";
    private const string FeatureLayoutOption = "panixida_application.feature_layout";
    private const string AbstractionsOption = "panixida_application.abstractions";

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
            options.TryGetValue(ProjectDirectoryOption, out var directory);
            var conventions = new Conventions(compilation, symbols, new ApplicationLayout(compilation.Assembly.Name, directory),
                ApplicationConventions.Enabled(options, ApplicationConventions.PublicValidatorsOption),
                ApplicationConventions.Enabled(options, FeatureLayoutOption),
                ApplicationConventions.Enabled(options, AbstractionsOption),
                start.CancellationToken);
            start.RegisterSymbolAction(conventions.Analyze, SymbolKind.NamedType);
        });
    }
}
