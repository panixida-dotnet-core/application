using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Application.Analyzers.Architecture.Layout;

namespace PANiXiDA.Core.Application.Analyzers.Architecture;

public sealed partial class ApplicationArchitectureAnalyzer
{
    private sealed partial class Conventions
    {
        private void AnalyzeUseCase(SymbolAnalysisContext context, INamedTypeSymbol request, Location location,
            string requestName, string role)
        {
            var stem = requestName.Substring(0, requestName.Length - role.Length);
            var handlers = _participants.Value.Handlers(request);
            var validators = _participants.Value.Validators(request).Where(_symbols.IsSliceValidator).ToArray();
            AnalyzeParts(context, request, location, handlers, "handler", "Handler", stem + "Handler");
            AnalyzeParts(context, request, location, validators, "validator", "Validator", requestName + "Validator");

            if (!_layout.HasMatchingFile(request))
            {
                Report(context, ApplicationRules.UseCaseParts, location, request, "must have a source file matching its name and namespace");
            }
        }

        private void AnalyzeParts(SymbolAnalysisContext context, INamedTypeSymbol request, Location requestLocation,
            INamedTypeSymbol[] parts, string label, string suffix, string expected)
        {
            if (parts.Length != 1)
            {
                var found = string.Join(", ", parts.Select(part => part.ToDisplayString()).OrderBy(name => name, StringComparer.Ordinal));
                Report(context, ApplicationRules.UseCaseParts, requestLocation, request,
                    $"must have exactly one {label}; found {parts.Length}" + (found.Length > 0 ? $" ({found})" : ""));
            }

            var requestNamespace = request.ContainingNamespace.ToDisplayString();
            var targetNamespace = _featureLayout && requestLocation.SourceTree is { } requestTree
                && _symbols.RequestSuffix(request) is { } role
                ? _layout.NamespaceFromFile(requestTree, folders => ApplicationLayout.IsUseCase(folders, role)) ?? requestNamespace
                : requestNamespace;
            foreach (var part in parts)
            {
                AnalyzePart(context, request, part, parts.Length == 1, (label, suffix, expected), (requestNamespace, targetNamespace));
            }
        }

        private void AnalyzePart(SymbolAnalysisContext context, INamedTypeSymbol request, INamedTypeSymbol part, bool unique,
            (string Label, string Suffix, string Name) expected, (string Current, string Target) namespaces)
        {
            var partLocation = part.Locations.First(location => location.IsInSource);
            var tree = partLocation.SourceTree!;
            var contracts = expected.Label == "handler"
                ? _symbols.RequestHandlers(part)
                : ApplicationSymbols.Contracts(part, _symbols.Validator);
            var unambiguous = unique && contracts.Select(contract => contract.TypeArguments[0])
                .Distinct<ITypeSymbol>(SymbolEqualityComparer.Default).Count() == 1;
            var fixName = unambiguous && ApplicationLayout.FileName(tree) == expected.Name ? expected.Name : null;
            if (!HasSuffix(part.Name, expected.Suffix))
            {
                ReportFix(context, ApplicationRules.RoleSuffix, partLocation, fixName, null, part, expected.Suffix);
            }

            if (part.Name != expected.Name || part.ContainingNamespace.ToDisplayString() != namespaces.Current || !_layout.HasMatchingFile(part))
            {
                var expectedNamespace = _layout.NamespaceFromFile(tree, _ => true) == namespaces.Target ? namespaces.Target : null;
                ReportFix(context, ApplicationRules.UseCaseParts, partLocation, fixName, unambiguous ? expectedNamespace : null, request,
                    $"requires {expected.Label} '{expected.Name}' in namespace '{namespaces.Current}' and its matching file; found '{part}'");
            }
        }
    }
}
