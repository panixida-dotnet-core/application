using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace PANiXiDA.Core.Application.Analyzers.Architecture;

public sealed partial class ApplicationArchitectureAnalyzer
{
    private sealed partial class Conventions
    {
        private void AnalyzeOpenRequestValidators(SymbolAnalysisContext context, INamedTypeSymbol handler, Location location,
            INamedTypeSymbol[] contracts)
        {
            if (handler.ContainingNamespace.IsGlobalNamespace)
            {
                return;
            }

            var requestsWithoutValidators = contracts.Select(contract => contract.TypeArguments[0])
                .Where(request => RequestTypeMatcher.HasUnboundParameters(request) && !_participants.Value.HasOpenRequestValidator(request, _symbols));
            foreach (var request in requestsWithoutValidators)
            {
                Report(context, ApplicationRules.OpenRequestValidator, location, handler, request);
            }
        }
    }
}
