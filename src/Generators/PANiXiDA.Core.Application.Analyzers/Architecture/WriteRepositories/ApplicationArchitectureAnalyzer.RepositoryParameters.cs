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
            var parameters = type.InstanceConstructors.SelectMany(constructor => constructor.Parameters)
                .Where(parameter => parameter.RefKind == RefKind.None && IsWriteRepository(parameter.Type));
            foreach (var parameter in parameters)
            {
                var name = parameter.Type.Name;
                var start = name.Length > 1 && name[0] == ApplicationConventions.InterfacePrefix ? 1 : 0;
                var expected = char.ToLowerInvariant(name[start]) + name.Substring(start + 1);
                if (parameter.Name != expected)
                {
                    Report(context, ApplicationRules.InjectedWriteRepositoryName, SourceLocation(parameter) ?? typeLocation,
                        parameter.Name, parameter.Type, expected);
                }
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
