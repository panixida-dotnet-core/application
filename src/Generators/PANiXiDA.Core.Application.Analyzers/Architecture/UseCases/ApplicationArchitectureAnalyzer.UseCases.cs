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
        private const string MatchingParticipantFile = " and its matching file";
        private const string UseCaseFileRequirement = "must have a source file matching its name and namespace";
        private const string ParticipantCountFormat = "must have exactly one {0}; found {1}";
        private const string FoundParticipantsFormat = " ({0})";
        private const string ParticipantLocationFormat = "requires {0} '{1}' in namespace '{2}'{3}; found '{4}'";

        private void AnalyzeUseCase(SymbolAnalysisContext context, INamedTypeSymbol request, string role)
        {
            var location = UseCaseLocation(request, context.CancellationToken);
            AnalyzeSuffix(context, request, location, role);
            var slice = _participants.Value.ForSlice(request);
            AnalyzeParticipantCount(context, request, location, slice.Handlers, HandlerLabel);
            AnalyzeParticipantCount(context, request, location, slice.Validators, ValidatorLabel);
            var files = AuthoredUseCaseFiles(request, context.CancellationToken);
            if (files.Length > 0 && !_layout.HasMatchingFile(request, files, slice.UsesAbstractOrOpenTypes))
            {
                Report(context, ApplicationRules.UseCaseParts, location, request, UseCaseFileRequirement);
            }
        }

        private static void AnalyzeParticipantCount(SymbolAnalysisContext context, INamedTypeSymbol request, Location location,
            INamedTypeSymbol[] parts, string label)
        {
            if (parts.Length != 1)
            {
                var found = string.Join(ApplicationConventions.CommaSeparator,
                    parts.Select(part => part.ToDisplayString()).OrderBy(name => name, StringComparer.Ordinal));
                var message = string.Format(CultureInfo.InvariantCulture, ParticipantCountFormat, label, parts.Length);
                var details = found.Length > 0 ? string.Format(CultureInfo.InvariantCulture, FoundParticipantsFormat, found) : string.Empty;
                Report(context, ApplicationRules.UseCaseParts, location, request, message + details);
            }
        }

        private void AnalyzeUseCaseParticipation(SymbolAnalysisContext context, INamedTypeSymbol part)
        {
            AnalyzeUseCaseParticipation(context, part, [.. _symbols.RequestHandlers(part)], isHandler: true);
            AnalyzeUseCaseParticipation(context, part, [.. ApplicationSymbols.Contracts(part, _symbols.Validator)], isHandler: false);
        }

        private void AnalyzeUseCaseParticipation(SymbolAnalysisContext context, INamedTypeSymbol part,
            INamedTypeSymbol[] contracts, bool isHandler)
        {
            if (contracts.Length == 0)
            {
                return;
            }

            var location = UseCaseLocation(part, context.CancellationToken);
            var label = isHandler ? HandlerLabel : ValidatorLabel;
            var suffix = isHandler ? HandlerSuffix : ValidatorSuffix;
            var reportSuffix = !HasSuffix(part.Name, suffix);
            var singleContract = contracts.Select(contract => contract.TypeArguments[0]).Distinct<ITypeSymbol>(SymbolEqualityComparer.Default).Count() == 1;
            foreach (var (request, role, unique, requireProjectFile) in _participants.Value.ForParticipant(part, contracts, isHandler))
            {
                var requestName = HasSuffix(request.Name, role) ? request.Name : request.Name + role;
                var expectedName = (isHandler ? requestName.Substring(0, requestName.Length - role.Length) : requestName) + suffix;
                var canFix = singleContract && unique;
                var fixName = canFix && ApplicationFilePaths.FileName(location.SourceTree!) == expectedName ? expectedName : null;
                if (reportSuffix)
                {
                    ReportSourceFix(context, part, ApplicationRules.RoleSuffix, location, fixName, null, part, suffix);
                    reportSuffix = false;
                }

                AnalyzePartPlacement(context, part, location, request, (label, expectedName, role),
                    (requireProjectFile, canFix, fixName));
            }
        }

        private void AnalyzePartPlacement(SymbolAnalysisContext context, INamedTypeSymbol part, Location location,
            INamedTypeSymbol request, (string Label, string Name, string Role) expected,
            (bool RequireProjectFile, bool CanFix, string? Name) fix)
        {
            var currentNamespace = request.ContainingNamespace.ToDisplayString();
            var files = AuthoredUseCaseFiles(part, context.CancellationToken);
            if (part.Name == expected.Name && part.ContainingNamespace.ToDisplayString() == currentNamespace
                && (files.Length == 0 || _layout.HasMatchingFile(part, files, fix.RequireProjectFile)))
            {
                return;
            }

            var requestTree = UseCaseLocation(request, context.CancellationToken).SourceTree!;
            var targetNamespace = _sources.HasAuthoredDeclaration(request, requestTree, context.CancellationToken)
                ? _layout.NamespaceFromFile(requestTree, folders => ApplicationLayout.IsUseCase(folders, expected.Role)) ?? currentNamespace
                : currentNamespace;
            var expectedNamespace = fix.CanFix && _layout.NamespaceFromFile(location.SourceTree!, _ => true) == targetNamespace
                ? targetNamespace : null;
            ReportSourceFix(context, part, ApplicationRules.UseCaseParts, location, fix.Name, expectedNamespace, request,
                string.Format(CultureInfo.InvariantCulture, ParticipantLocationFormat, expected.Label, expected.Name, currentNamespace,
                    files.Length == 0 ? string.Empty : MatchingParticipantFile, part));
        }

        private SyntaxTree[] AuthoredUseCaseFiles(INamedTypeSymbol type, CancellationToken cancellationToken)
        {
            return [.. type.DeclaringSyntaxReferences.Select(reference => reference.SyntaxTree)
                .Where(tree => _sources.HasAuthoredDeclaration(type, tree, cancellationToken))];
        }

        private Location UseCaseLocation(INamedTypeSymbol type, CancellationToken cancellationToken)
        {
            var locations = type.Locations.Where(location => location.IsInSource);
            return locations.FirstOrDefault(location => _sources.HasAuthoredDeclaration(type, location.SourceTree!, cancellationToken)) ?? locations.First();
        }

        private void ReportSourceFix(SymbolAnalysisContext context, INamedTypeSymbol type, DiagnosticDescriptor rule, Location location,
            string? expectedName, string? expectedNamespace, params object[] arguments)
        {
            if (context.IsGeneratedCode || type.DeclaringSyntaxReferences.Any(reference =>
                    !_sources.HasAuthoredDeclaration(type, reference.SyntaxTree, context.CancellationToken)))
            {
                context.ReportDiagnostic(Diagnostic.Create(rule, location, ApplicationRules.GeneratedProperties, arguments));
                return;
            }

            ReportFix(context, rule, location, expectedName, expectedNamespace, arguments);
        }
    }
}
