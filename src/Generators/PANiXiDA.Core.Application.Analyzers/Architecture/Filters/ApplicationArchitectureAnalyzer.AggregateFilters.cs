using Humanizer;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Application.Analyzers.Architecture.Layout;
using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.Analyzers.Architecture;

public sealed partial class ApplicationArchitectureAnalyzer
{
    private sealed partial class Conventions
    {
        private const string FiltersFolder = "Filters";
        private const string SourceExtension = ".cs";
        private const string MissingTypeFormat = "missing '{0}'";
        private const string FileFormat = "'{0}' must be declared in '{1}'";
        private const string FilterShapeFormat = "'{0}' must be a concrete non-generic record implementing IFilter";
        private const string ValidatorShapeFormat = "'{0}' must be a concrete non-generic IValidator<{1}>";

        private INamedTypeSymbol[]? GetAggregates(Compilation compilation, CancellationToken cancellationToken)
        {
            var name = compilation.Assembly.Name;
            var domainName = name.Substring(0, name.Length - ApplicationConventions.ApplicationSuffix.Length) + ApplicationSymbols.DomainSuffix;
            var domains = compilation.SourceModule.ReferencedAssemblySymbols.Where(assembly => assembly.Name == domainName).ToArray();
            if (domains.Length != 1 || _symbols.AggregateRoot is null)
            {
                return null;
            }

            return
            [
                .. ApplicationSymbolFacts.Types(domains[0].GlobalNamespace, cancellationToken)
                    .Where(type => ApplicationSymbols.IsConcreteClass(type) && ApplicationSymbolFacts.Implements(type, _symbols.AggregateRoot))
            ];
        }

        private static string AggregateFeatureName(INamedTypeSymbol aggregate)
        {
            return aggregate.Name.Pluralize(inputIsKnownToBeSingular: true);
        }

        internal void AnalyzeAggregateFilters(CompilationAnalysisContext context)
        {
            if (_aggregates.Value is not { } aggregates)
            {
                return;
            }

            foreach (var aggregate in aggregates)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                AnalyzeAggregateFilter(context, aggregate);
            }
        }

        private void AnalyzeAggregateFilter(CompilationAnalysisContext context, INamedTypeSymbol aggregate)
        {
            var feature = AggregateFeatureName(aggregate);
            var folders = new[] { feature, ApplicationLayout.CommonFolder, FiltersFolder };
            var prefix = string.Join(ApplicationMetadataNames.NamespaceSeparator, folders.Prepend(context.Compilation.Assembly.Name))
                + ApplicationMetadataNames.NamespaceSeparator;
            var pathPrefix = string.Join(ApplicationLayout.PathSeparator, folders) + ApplicationLayout.PathSeparator;
            var filterName = feature + FilterName;
            var filter = context.Compilation.Assembly.GetTypeByMetadataName(prefix + filterName);
            if (filter is null)
            {
                ReportAggregateFilter(context, aggregate, Location.None, MissingTypeFormat, prefix + filterName);
                return;
            }

            if (!filter.IsRecord || !ApplicationSymbols.IsConcreteClass(filter) || !ApplicationSymbolFacts.Implements(filter, _symbols.Filter))
            {
                ReportAggregateFilter(context, aggregate, filter.Locations[0], FilterShapeFormat, filter);
            }

            CheckFilterLocation(context, aggregate, filter, pathPrefix);
            var validatorName = prefix + filterName + ValidatorSuffix;
            var validator = context.Compilation.Assembly.GetTypeByMetadataName(validatorName);
            if (validator is null)
            {
                ReportAggregateFilter(context, aggregate, filter.Locations[0], MissingTypeFormat, validatorName);
                return;
            }

            if (!ApplicationSymbols.IsConcreteClass(validator) || !ApplicationSymbols.Contracts(validator, _symbols.Validator)
                .Any(contract => ApplicationSymbolFacts.Same(contract.TypeArguments[0], filter)))
            {
                ReportAggregateFilter(context, aggregate, validator.Locations[0], ValidatorShapeFormat, validator, filter);
            }

            CheckFilterLocation(context, aggregate, validator, pathPrefix);
        }

        private void CheckFilterLocation(CompilationAnalysisContext context, INamedTypeSymbol aggregate, INamedTypeSymbol type,
            string pathPrefix)
        {
            var path = pathPrefix + type.Name + SourceExtension;
            if (!_layout.HasExpectedDeclaration(type, path))
            {
                ReportAggregateFilter(context, aggregate, type.Locations[0], FileFormat, type, path);
            }
        }

        private static void ReportAggregateFilter(CompilationAnalysisContext context, INamedTypeSymbol aggregate, Location location,
            string format, params object[] arguments)
        {
            var detail = string.Format(System.Globalization.CultureInfo.InvariantCulture, format, arguments);
            context.ReportDiagnostic(Diagnostic.Create(ApplicationRules.AggregateFilter, location, aggregate, detail));
        }
    }
}
