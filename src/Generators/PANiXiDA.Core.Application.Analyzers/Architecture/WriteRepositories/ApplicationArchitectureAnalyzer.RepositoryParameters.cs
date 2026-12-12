using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.Analyzers.Architecture;

public sealed partial class ApplicationArchitectureAnalyzer
{
    private sealed partial class Conventions
    {
        private void AnalyzeInjectedWriteRepositories(SymbolAnalysisContext context, INamedTypeSymbol type, Location typeLocation)
        {
            var misnamed = type.InstanceConstructors.SelectMany(constructor => constructor.Parameters)
                .Where(parameter => parameter.RefKind == RefKind.None && IsWriteRepository(parameter.Type))
                .Select(parameter => (Parameter: parameter, Expected: ApplicationConventions.RepositoryParameterName(parameter.Type)!))
                .Where(candidate => candidate.Parameter.Name != candidate.Expected);
            foreach (var (parameter, expected) in misnamed)
            {
                Report(context, ApplicationRules.InjectedWriteRepositoryName, SourceLocation(parameter) ?? typeLocation,
                    parameter.Name, parameter.Type, expected);
            }
        }

        private bool IsWriteRepository(ITypeSymbol type)
        {
            return type is ITypeParameterSymbol parameter
                ? HasWriteRepositoryConstraint(parameter, new HashSet<ITypeParameterSymbol>(SymbolEqualityComparer.Default))
                : ApplicationSymbolFacts.Implements(type, _symbols.WriteRepository);
        }

        private bool HasWriteRepositoryConstraint(ITypeParameterSymbol parameter, HashSet<ITypeParameterSymbol> visited)
        {
            return visited.Add(parameter) && parameter.ConstraintTypes.Any(constraint => constraint is ITypeParameterSymbol indirect
                ? HasWriteRepositoryConstraint(indirect, visited)
                : ApplicationSymbolFacts.Implements(constraint, _symbols.WriteRepository));
        }
    }
}
