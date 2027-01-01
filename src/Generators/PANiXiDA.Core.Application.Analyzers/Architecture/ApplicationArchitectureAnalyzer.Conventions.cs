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
        private readonly ApplicationSourceFiles _sources;
        private readonly ReadSideContracts _readSide;
        private readonly Lazy<UseCaseParticipants> _participants;
        private readonly Lazy<INamedTypeSymbol[]?> _aggregates;
        private readonly Lazy<(string Feature, string Name)[]?> _readRepositories;

        internal Conventions(Compilation compilation, ApplicationSymbols symbols, ApplicationLayout layout, ApplicationSourceFiles sources,
            CancellationToken cancellationToken)
        {
            _symbols = symbols;
            _layout = layout;
            _sources = sources;
            _readSide = new ReadSideContracts(compilation, symbols);
            _participants = new Lazy<UseCaseParticipants>(() => new UseCaseParticipants(
                (CSharpCompilation)compilation, ApplicationSymbolFacts.Types(compilation.Assembly.GlobalNamespace, cancellationToken), symbols));
            _aggregates = new Lazy<INamedTypeSymbol[]?>(() => GetAggregates(compilation, cancellationToken));
            _readRepositories = new Lazy<(string Feature, string Name)[]?>(() => _aggregates.Value?.SelectMany(ReadRepositories)
                .OrderBy(repository => repository.Name, StringComparer.Ordinal).ToArray());
        }

        internal void Analyze(SymbolAnalysisContext context)
        {
            var type = (INamedTypeSymbol)context.Symbol;
            var location = type.Locations.First(candidate => candidate.IsInSource);
            var isReadModel = type.AllInterfaces.Any(contract => ApplicationSymbolFacts.Same(contract, _symbols.ReadModel));

            if (ApplicationSymbols.IsConcreteClass(type))
            {
                AnalyzeConcreteType(context, type, location);
            }

            var requestRole = _symbols.RequestSuffix(type);
            AnalyzeFeatureVisibility(context, type, requestRole, isReadModel);
            if (requestRole is not null)
            {
                AnalyzeUseCase(context, type, requestRole);
            }

            AnalyzeUseCaseParticipation(context, type);
            var folders = _layout.NamespaceFolders(type);
            if (isReadModel)
            {
                AnalyzeReadModelLocation(context, type, folders);
            }

            if (context.IsGeneratedCode)
            {
                return;
            }

            AnalyzeModels(context, type, location, isReadModel);
            AnalyzeFeatureLocations(context, type, location, folders, requestRole);
            if (type.TypeKind == TypeKind.Interface)
            {
                var repositories = ApplicationSymbols.Contracts(type, _symbols.ReadRepository).ToArray();
                if (repositories.Length > 0)
                {
                    AnalyzeRepository(context, type, location, repositories);
                }
            }
        }

        private static bool HasSuffix(string name, string suffix)
        {
            return name.EndsWith(suffix, StringComparison.Ordinal);
        }

        private void AnalyzeSuffix(SymbolAnalysisContext context, INamedTypeSymbol type, Location location, string suffix)
        {
            if (!HasSuffix(type.Name, suffix))
            {
                var expectedName = type.Name + suffix;
                var fixName = ApplicationFilePaths.FileName(location.SourceTree!) == expectedName ? expectedName : null;
                ReportSourceFix(context, type, ApplicationRules.RoleSuffix, location, fixName, null, type, suffix);
            }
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
