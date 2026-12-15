using System.Globalization;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Application.Analyzers.Architecture.Layout;
using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.Analyzers.Architecture;

public sealed partial class ApplicationArchitectureAnalyzer
{
    private sealed partial class Conventions
    {
        private const string HandlerLabel = "handler";
        private const string HandlerSuffix = "Handler";
        private const string ValidatorLabel = "validator";
        private const string ValidatorSuffix = "Validator";
        private const string UseCaseFileRequirement = "must have a source file matching its name and namespace";
        private const string ParticipantCountFormat = "must have exactly one {0}; found {1}";
        private const string FoundParticipantsFormat = " ({0})";
        private const string ParticipantLocationFormat = "requires {0} '{1}' in namespace '{2}' and its matching file; found '{3}'";

        private void AnalyzeUseCase(SymbolAnalysisContext context, INamedTypeSymbol request, Location location,
            string requestName, string role)
        {
            var stem = requestName.Substring(0, requestName.Length - role.Length);
            var (usesAbstractOrOpenTypes, handlers, validators) = _participants.Value.ForSlice(request, _symbols);
            var requestNamespace = request.ContainingNamespace.ToDisplayString();
            var targetNamespace = _layout.NamespaceFromFile(location.SourceTree!, folders => ApplicationLayout.IsUseCase(folders, role))
                ?? requestNamespace;
            AnalyzeParts(context, request, location, handlers, (HandlerLabel, HandlerSuffix, stem + HandlerSuffix),
                (requestNamespace, targetNamespace), usesAbstractOrOpenTypes);
            AnalyzeParts(context, request, location, validators, (ValidatorLabel, ValidatorSuffix, requestName + ValidatorSuffix),
                (requestNamespace, targetNamespace), usesAbstractOrOpenTypes);

            if (!_layout.HasMatchingFile(request, requireProjectFile: usesAbstractOrOpenTypes))
            {
                Report(context, ApplicationRules.UseCaseParts, location, request, UseCaseFileRequirement);
            }
        }

        private void AnalyzeParts(SymbolAnalysisContext context, INamedTypeSymbol request, Location requestLocation,
            INamedTypeSymbol[] parts, (string Label, string Suffix, string Name) expected, (string Current, string Target) namespaces,
            bool usesAbstractOrOpenTypes)
        {
            if (parts.Length != 1)
            {
                var found = string.Join(ApplicationConventions.CommaSeparator,
                    parts.Select(part => part.ToDisplayString()).OrderBy(name => name, StringComparer.Ordinal));
                var message = string.Format(CultureInfo.InvariantCulture, ParticipantCountFormat, expected.Label, parts.Length);
                var details = found.Length > 0 ? string.Format(CultureInfo.InvariantCulture, FoundParticipantsFormat, found) : string.Empty;
                Report(context, ApplicationRules.UseCaseParts, requestLocation, request, message + details);
            }

            foreach (var part in parts)
            {
                AnalyzePart(context, request, part, parts.Length == 1, expected, namespaces, usesAbstractOrOpenTypes);
            }
        }

        private void AnalyzePart(SymbolAnalysisContext context, INamedTypeSymbol request, INamedTypeSymbol part, bool unique,
            (string Label, string Suffix, string Name) expected, (string Current, string Target) namespaces, bool usesAbstractOrOpenTypes)
        {
            var partLocation = part.Locations.First(location => location.IsInSource);
            var tree = partLocation.SourceTree!;
            var contracts = expected.Label == HandlerLabel
                ? _symbols.RequestHandlers(part)
                : ApplicationSymbols.Contracts(part, _symbols.Validator);
            var unambiguous = unique && contracts.Select(contract => contract.TypeArguments[0])
                .Distinct<ITypeSymbol>(SymbolEqualityComparer.Default).Count() == 1;
            var fixName = unambiguous && ApplicationFilePaths.FileName(tree) == expected.Name ? expected.Name : null;
            if (!HasSuffix(part.Name, expected.Suffix))
            {
                ReportFix(context, ApplicationRules.RoleSuffix, partLocation, fixName, null, part, expected.Suffix);
            }

            if (part.Name != expected.Name || part.ContainingNamespace.ToDisplayString() != namespaces.Current
                || !_layout.HasMatchingFile(part, requireProjectFile: usesAbstractOrOpenTypes))
            {
                var expectedNamespace = _layout.NamespaceFromFile(tree, _ => true) == namespaces.Target ? namespaces.Target : null;
                ReportFix(context, ApplicationRules.UseCaseParts, partLocation, fixName, unambiguous ? expectedNamespace : null, request,
                    string.Format(CultureInfo.InvariantCulture, ParticipantLocationFormat, expected.Label, expected.Name, namespaces.Current, part));
            }
        }
    }
}
