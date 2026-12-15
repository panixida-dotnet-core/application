using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Application.Analyzers.Architecture.Layout;
using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.Analyzers.Architecture;

public sealed partial class ApplicationArchitectureAnalyzer
{
    private sealed partial class Conventions
    {
        private readonly ApplicationSymbols _symbols;
        private readonly ApplicationLayout _layout;
        private readonly ReadSideContracts _readSide;
        private readonly Lazy<UseCaseParticipants> _participants;
        private readonly Lazy<INamedTypeSymbol[]?> _aggregates;
        private readonly Lazy<string[]?> _aggregateFeatures;

        internal Conventions(Compilation compilation, ApplicationSymbols symbols, ApplicationLayout layout,
            CancellationToken cancellationToken)
        {
            _symbols = symbols;
            _layout = layout;
            _readSide = new ReadSideContracts(compilation, symbols);
            _participants = new Lazy<UseCaseParticipants>(() => new UseCaseParticipants(
                (CSharpCompilation)compilation, ApplicationSymbolFacts.Types(compilation.Assembly.GlobalNamespace, cancellationToken), symbols));
            _aggregates = new Lazy<INamedTypeSymbol[]?>(() => GetAggregates(compilation, cancellationToken));
            _aggregateFeatures = new Lazy<string[]?>(() => _aggregates.Value?.Select(AggregateFeatureName)
                .OrderBy(feature => feature, StringComparer.Ordinal).ToArray());
        }

        internal void Analyze(SymbolAnalysisContext context)
        {
            var type = (INamedTypeSymbol)context.Symbol;
            var location = type.Locations.First(candidate => candidate.IsInSource);

            if (ApplicationSymbols.IsConcreteClass(type))
            {
                AnalyzeConcreteType(context, type, location);
            }

            if (context.IsGeneratedCode)
            {
                return;
            }

            var isReadModel = type.AllInterfaces.Any(contract => ApplicationSymbolFacts.Same(contract, _symbols.ReadModel));
            var requestRole = _symbols.RequestSuffix(type);
            if (requestRole is not null)
            {
                var requestName = AnalyzeSuffix(context, type, location, requestRole);
                AnalyzeUseCase(context, type, location, requestName, requestRole);
            }

            AnalyzeModels(context, type, location, isReadModel);
            AnalyzeFeatureLocations(context, type, location, _layout.NamespaceFolders(type), requestRole, isReadModel);
            if (type.TypeKind == TypeKind.Interface)
            {
                var repositories = ApplicationSymbols.Contracts(type, _symbols.ReadRepository).ToArray();
                if (repositories.Length > 0)
                {
                    AnalyzeRepository(context, type, location, repositories);
                }
            }
        }

        private static string AnalyzeSuffix(SymbolAnalysisContext context, INamedTypeSymbol type, Location location, string suffix)
        {
            if (HasSuffix(type.Name, suffix))
            {
                return type.Name;
            }

            var expected = type.Name + suffix;
            var fileName = ApplicationFilePaths.FileName(location.SourceTree!);
            var fixName = fileName == expected ? expected : null;
            ReportFix(context, ApplicationRules.RoleSuffix, location, fixName, null, type, suffix);
            return expected;
        }

        private static bool HasSuffix(string name, string suffix)
        {
            return name.EndsWith(suffix, StringComparison.Ordinal);
        }

        private static Location? SourceLocation(ISymbol symbol)
        {
            return symbol.Locations.FirstOrDefault(location => location.IsInSource);
        }

        private static Location? LocalLocation(Compilation compilation, ISymbol symbol)
        {
            return symbol.Locations.FirstOrDefault(location => location.SourceTree is { } tree && compilation.ContainsSyntaxTree(tree));
        }

        private static void Report(SymbolAnalysisContext context, DiagnosticDescriptor rule, Location location, params object[] arguments)
        {
            var properties = context.IsGeneratedCode ? ApplicationRules.GeneratedProperties : null;
            context.ReportDiagnostic(Diagnostic.Create(rule, location, properties, arguments));
        }

        private static void ReportFix(SymbolAnalysisContext context, DiagnosticDescriptor rule, Location location,
            string? expectedName, string? expectedNamespace, params object[] arguments)
        {
            context.ReportDiagnostic(CreateFixDiagnostic(rule, location, expectedName, expectedNamespace, arguments));
        }

        private static Diagnostic CreateFixDiagnostic(DiagnosticDescriptor rule, Location location,
            string? expectedName, string? expectedNamespace, params object[] arguments)
        {
            var properties = ImmutableDictionary<string, string?>.Empty
                .Add(ApplicationDiagnosticProperties.ExpectedName, expectedName)
                .Add(ApplicationDiagnosticProperties.ExpectedNamespace, expectedNamespace);
            return Diagnostic.Create(rule, location, properties, arguments);
        }
    }
}
