using System.Collections.Immutable;

using Humanizer;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace PANiXiDA.Core.Application.Analyzers.Architecture;

/// <summary>
/// Checks application contracts and configured feature conventions.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ApplicationArchitectureAnalyzer : DiagnosticAnalyzer
{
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
            options.TryGetValue("build_property.ProjectDir", out var directory);
            var conventions = new Conventions(compilation, symbols, new ApplicationLayout(compilation.Assembly.Name, directory),
                ApplicationConventions.Enabled(options, ApplicationConventions.PublicValidatorsOption),
                ApplicationConventions.Enabled(options, ApplicationSymbols.FeatureLayoutOption),
                ApplicationConventions.Enabled(options, ApplicationSymbols.AbstractionsOption),
                start.CancellationToken);
            start.RegisterSymbolAction(conventions.Analyze, SymbolKind.NamedType);
        });
    }

    private sealed class Conventions
    {
        private static readonly Func<string[], bool> IsAbstractionsFolder = ApplicationLayout.HasAbstractions;

        private readonly ApplicationSymbols _symbols;
        private readonly ApplicationLayout _layout;
        private readonly ReadSideContracts _readSide;
        private readonly bool _publicValidators;
        private readonly bool _featureLayout;
        private readonly bool _abstractions;
        private readonly Lazy<UseCaseParticipants> _participants;
        private readonly Lazy<string[]?> _aggregateFeatures;

        internal Conventions(Compilation compilation, ApplicationSymbols symbols, ApplicationLayout layout,
            bool publicValidators, bool featureLayout, bool abstractions, CancellationToken cancellationToken)
        {
            _symbols = symbols;
            _layout = layout;
            _readSide = new ReadSideContracts(compilation, symbols);
            _publicValidators = publicValidators;
            _featureLayout = featureLayout;
            _abstractions = abstractions;
            _participants = new Lazy<UseCaseParticipants>(() => new UseCaseParticipants(
                (CSharpCompilation)compilation, ApplicationSymbols.Types(compilation.Assembly.GlobalNamespace, cancellationToken), symbols));
            _aggregateFeatures = new Lazy<string[]?>(() => GetAggregateFeatures(compilation, cancellationToken));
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

            var isReadModel = ApplicationSymbols.Implements(type, _symbols.ReadModel);
            var requestRole = _symbols.RequestSuffix(type);
            if (requestRole is not null)
            {
                var requestName = AnalyzeSuffix(context, type, location, requestRole);
                if (!type.IsAbstract && type.TypeKind != TypeKind.Interface)
                {
                    AnalyzeUseCase(context, type, location, requestName, requestRole);
                }
            }

            AnalyzeModels(context, type, location, isReadModel);
            AnalyzeLocation(context, type, location, requestRole, isReadModel);
            if (type.TypeKind == TypeKind.Interface)
            {
                var repositories = ApplicationSymbols.Contracts(type, _symbols.ReadRepository).ToArray();
                if (repositories.Length > 0)
                {
                    AnalyzeRepository(context, type, location, repositories);
                }
            }
        }

        private void AnalyzeConcreteType(SymbolAnalysisContext context, INamedTypeSymbol type, Location location)
        {
            var isValidator = ApplicationSymbols.Implements(type, _symbols.Validator);
            if (isValidator)
            {
                if (_publicValidators && !ApplicationSymbols.IsPublic(type))
                {
                    Report(context, ApplicationRules.ValidatorVisibility, location, type);
                }

                if (!type.IsSealed)
                {
                    Report(context, ApplicationRules.SealValidator, location, type);
                }
            }

            var handlers = _symbols.RequestHandlers(type).ToArray();
            if (!type.IsSealed && (handlers.Length > 0 || ApplicationSymbols.Implements(type, _symbols.EventHandler)))
            {
                Report(context, ApplicationRules.SealHandler, location, type);
            }

            if (context.IsGeneratedCode)
            {
                return;
            }

            AnalyzeHandlerContracts(context, type, location, handlers);
            AnalyzeInjectedRepositories(context, type);
        }

        private void AnalyzeHandlerContracts(SymbolAnalysisContext context, INamedTypeSymbol type, Location location,
            INamedTypeSymbol[] handlers)
        {
            foreach (var handler in handlers)
            {
                var request = handler.TypeArguments[0];
                if (request.TypeKind != TypeKind.Error && request.TypeKind != TypeKind.TypeParameter
                    && !_participants.Value.Validators(request).Any(validator => !_symbols.IsSortingValidator(validator)))
                {
                    Report(context, ApplicationRules.HandlerValidator, location, type, request);
                }

                if (ApplicationSymbols.Same(handler.OriginalDefinition, _symbols.QueryHandler)
                    && _readSide.InvalidQueryResult(handler.TypeArguments[1], context.CancellationToken) is { } invalid)
                {
                    Report(context, ApplicationRules.QueryResult,
                        GetTypeArgumentLocation(context, type, handler, 1) ?? location, type, invalid, handler.TypeArguments[1]);
                }
            }
        }

        private void AnalyzeInjectedRepositories(SymbolAnalysisContext context, INamedTypeSymbol type)
        {
            foreach (var parameter in type.InstanceConstructors.SelectMany(constructor => constructor.Parameters))
            {
                if (ApplicationSymbols.Implements(parameter.Type, _symbols.ReadRepository)
                    && ApplicationSymbols.RepositoryParameterName(parameter.Type) is { } expected && expected != parameter.Name
                    && SourceLocation(parameter) is { } parameterLocation)
                {
                    ReportFix(context, ApplicationRules.InjectedRepositoryName, parameterLocation, expected, null,
                        parameter.Name, parameter.Type, expected);
                }
            }
        }

        private void AnalyzeModels(SymbolAnalysisContext context, INamedTypeSymbol type, Location location, bool isReadModel)
        {
            if (type.TypeKind is not (TypeKind.Class or TypeKind.Struct))
            {
                return;
            }

            var hasReadModelSuffix = HasSuffix(type.Name, "ReadModel");
            if (ApplicationSymbols.IsConcreteClass(type))
            {
                if (isReadModel)
                {
                    AnalyzeSuffix(context, type, location, "ReadModel");
                }
                else if (hasReadModelSuffix)
                {
                    Report(context, ApplicationRules.ReadModelMarker, location, type);
                }
            }

            var isFilter = HasSuffix(type.Name, "Filter") || ApplicationSymbols.Implements(type, _symbols.Filter);
            if (!isReadModel && !hasReadModelSuffix && !isFilter)
            {
                return;
            }

            if (!type.IsRecord || type.TypeKind != TypeKind.Class || !type.IsSealed)
            {
                Report(context, ApplicationRules.RecordShape, location, isReadModel || hasReadModelSuffix ? "Read model" : "Filter", type);
            }

            AnalyzeRecordKeyword(context, type);
        }

        private static void AnalyzeRecordKeyword(SymbolAnalysisContext context, INamedTypeSymbol type)
        {
            foreach (var reference in type.DeclaringSyntaxReferences)
            {
                if (reference.GetSyntax(context.CancellationToken) is RecordDeclarationSyntax declaration
                    && declaration.ClassOrStructKeyword.IsKind(SyntaxKind.ClassKeyword))
                {
                    Report(context, ApplicationRules.RecordKeyword, declaration.ClassOrStructKeyword.GetLocation(), type);
                }
            }
        }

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

        private static string AnalyzeSuffix(SymbolAnalysisContext context, INamedTypeSymbol type, Location location, string suffix)
        {
            if (HasSuffix(type.Name, suffix))
            {
                return type.Name;
            }

            var expected = type.Name + suffix;
            var fileName = ApplicationLayout.FileName(location.SourceTree!);
            var fixName = fileName == expected ? expected : null;
            ReportFix(context, ApplicationRules.RoleSuffix, location, fixName, null, type, suffix);
            return expected;
        }

        private void AnalyzeLocation(SymbolAnalysisContext context, INamedTypeSymbol type, Location location, string? requestRole, bool isReadModel)
        {
            var tree = location.SourceTree!;
            var folders = _layout.NamespaceFolders(type);
            if (_featureLayout)
            {
                AnalyzeFeatureLocations(context, type, location, folders, requestRole, isReadModel);
            }

            if (_abstractions && (ApplicationLayout.HasAbstractions(folders)
                || ApplicationLayout.HasAbstractions(_layout.SourceFolders(tree))))
            {
                var allowed = type.TypeKind is TypeKind.Interface or TypeKind.Delegate || type.IsAbstract || type.IsStatic;
                if (!allowed || !ApplicationLayout.HasAbstractions(folders) || !_layout.HasMatchingFile(type))
                {
                    var expectedNamespace = allowed && ApplicationLayout.FileName(tree) == type.Name
                        ? _layout.NamespaceFromFile(tree, IsAbstractionsFolder)
                        : null;
                    ReportFix(context, ApplicationRules.Abstractions, location, null, expectedNamespace, type);
                }
            }
        }

        private void AnalyzeFeatureLocations(SymbolAnalysisContext context, INamedTypeSymbol type, Location location,
            string[]? folders, string? requestRole, bool isReadModel)
        {
            if (requestRole is not null)
            {
                AnalyzeFeatureLocation(context, type, location, folders,
                    candidate => ApplicationLayout.IsUseCase(candidate, requestRole),
                    requestRole == "Query" ? "<Feature>/Read/<UseCase>" : "<Feature>/(Write|Recurring|Deferred)/<UseCase>",
                    requireFile: false);
            }

            if (isReadModel)
            {
                AnalyzeFeatureLocation(context, type, location, folders, ApplicationLayout.IsReadModel,
                    "<Feature>/<Operation>/<UseCase> or <Feature>/Common/ReadModels", requireFile: true);
            }

            var support = GetSupportTypeFolders(type);
            if (support.Length > 0)
            {
                AnalyzeFeatureLocation(context, type, location, folders,
                    candidate => ApplicationLayout.IsSupportType(candidate, support), "<Feature>/" + string.Join("/", support),
                    requireFile: true);
            }
        }

        private void AnalyzeFeatureLocation(SymbolAnalysisContext context, INamedTypeSymbol type, Location location,
            string[]? folders, Func<string[]?, bool> matches, string expected, bool requireFile)
        {
            var tree = location.SourceTree!;
            if (!matches(folders) || (requireFile && !_layout.HasMatchingFile(type)))
            {
                var targetNamespace = !requireFile || ApplicationLayout.FileName(tree) == type.Name
                    ? _layout.NamespaceFromFile(tree, matches)
                    : null;
                ReportFix(context, ApplicationRules.FeatureLayout, location, null, targetNamespace, type,
                    expected, requireFile ? " and file" : "");
            }
        }

        private string[] GetSupportTypeFolders(INamedTypeSymbol type)
        {
            if (type.TypeKind != TypeKind.Class)
            {
                return [];
            }

            if (ApplicationSymbols.Implements(type, _symbols.EventHandler))
            {
                return ["Events"];
            }

            return type.Name switch
            {
                var name when HasSuffix(name, "Policy") => ["Policies"],
                var name when HasSuffix(name, "Service") => ["Services"],
                var name when HasSuffix(name, "Options") => ["Common", "Options"],
                var name when HasSuffix(name, "Factory") => ["Common", "Factories"],
                _ => []
            };
        }

        private void AnalyzeRepository(SymbolAnalysisContext context, INamedTypeSymbol type, Location location,
            INamedTypeSymbol[] repositories)
        {
            var identifiers = repositories.Select(repository => repository.TypeArguments[0]).ToArray();
            foreach (var repository in repositories)
            {
                var identifier = repository.TypeArguments[0];
                if (identifier.TypeKind != TypeKind.Error && !_readSide.IsRepositoryIdentifier(identifier))
                {
                    Report(context, ApplicationRules.RepositoryIdentifier,
                        GetTypeArgumentLocation(context, type, repository, 0) ?? location, type, identifier);
                }
            }

            AnalyzeRepositoryMembers(context, type, location, identifiers);
            AnalyzeRepositoryPlacement(context, type, location);
        }

        private void AnalyzeRepositoryMembers(SymbolAnalysisContext context, INamedTypeSymbol type, Location location,
            ITypeSymbol[] identifiers)
        {
            foreach (var member in GetRepositoryMembers(type))
            {
                if (member is IMethodSymbol method)
                {
                    AnalyzeRepositoryParameters(context, method, method.Parameters, location);
                    AnalyzeRepositoryResult(context, method, method.ReturnType, identifiers, location);
                    continue;
                }

                var property = (IPropertySymbol)member;
                var propertyLocation = RepositoryMemberTypeLocation(context, property) ?? location;
                AnalyzeRepositoryParameters(context, property, property.Parameters, propertyLocation);
                if (property.SetMethod is { DeclaredAccessibility: Accessibility.Public } setter)
                {
                    AnalyzeRepositoryParameters(context, property, [setter.Parameters.Last()], propertyLocation);
                    AnalyzeRepositoryResult(context, setter, setter.ReturnType, identifiers, propertyLocation);
                }

                if (property.GetMethod?.DeclaredAccessibility == Accessibility.Public)
                {
                    AnalyzeRepositoryResult(context, property, property.Type, identifiers, propertyLocation);
                }
            }
        }

        private void AnalyzeRepositoryPlacement(SymbolAnalysisContext context, INamedTypeSymbol type, Location location)
        {
            var folders = _layout.NamespaceFolders(type);
            var tree = location.SourceTree!;
            if (_abstractions && (!ApplicationLayout.HasAbstractions(folders) || !_layout.HasMatchingFile(type)))
            {
                var targetNamespace = ApplicationLayout.FileName(tree) == type.Name
                    ? _layout.NamespaceFromFile(tree, IsAbstractionsFolder)
                    : null;
                ReportFix(context, ApplicationRules.RepositoryLocation, location, null, targetNamespace, type);
            }

            if (_aggregateFeatures.Value is { } features)
            {
                AnalyzeRepositoryName(context, type, location, folders, tree, features);
            }
        }

        private void AnalyzeRepositoryName(SymbolAnalysisContext context, INamedTypeSymbol type, Location location,
            string[]? folders, SyntaxTree tree, string[] features)
        {
            var feature = ApplicationLayout.RepositoryFeature(folders, _abstractions);
            var fileFeature = _abstractions ? ApplicationLayout.RepositoryFeature(_layout.SourceFolders(tree), requireAbstractions: true) : null;
            var validFeature = feature is not null && features.Contains(feature, StringComparer.Ordinal);
            var expected = validFeature ? "I" + feature + "ReadRepository" : null;
            if (expected != type.Name || (fileFeature is not null && fileFeature != feature))
            {
                var (name, targetNamespace) = GetRepositoryFix(tree, feature, fileFeature, validFeature, features);
                var names = features.Distinct(StringComparer.Ordinal).Select(candidate => $"I{candidate}ReadRepository");
                ReportFix(context, ApplicationRules.RepositoryName, location, name, targetNamespace, type,
                    features.Length == 0 ? "the corresponding Domain project has no aggregates" : string.Join(", ", names));
            }
        }

        private (string? Name, string? Namespace) GetRepositoryFix(SyntaxTree tree, string? feature, string? fileFeature,
            bool validFeature, string[] features)
        {
            var fileName = ApplicationLayout.FileName(tree);
            var inferredFeature = _abstractions ? fileFeature : feature;
            var inferredName = $"I{inferredFeature}ReadRepository";
            var unambiguous = inferredFeature is not null && fileName == inferredName
                && (!validFeature || feature == inferredFeature) && features.Count(candidate => candidate == inferredFeature) == 1;
            var targetNamespace = _abstractions && unambiguous ? _layout.NamespaceFromFile(tree, IsAbstractionsFolder) : null;
            var name = unambiguous && (!_abstractions || targetNamespace is not null) ? inferredName : null;
            return (name, targetNamespace);
        }

        private void AnalyzeRepositoryParameters(SymbolAnalysisContext context, ISymbol member,
            IEnumerable<IParameterSymbol> parameters, Location location)
        {
            foreach (var parameter in parameters)
            {
                if (_readSide.InvalidInput(parameter.Type, context.CancellationToken) is { } invalid)
                {
                    Report(context, ApplicationRules.RepositoryInput, LocalLocation(context.Compilation, parameter) ?? location,
                        parameter.Name, member, invalid);
                }
            }
        }

        private void AnalyzeRepositoryResult(SymbolAnalysisContext context, ISymbol member, ITypeSymbol result,
            IReadOnlyList<ITypeSymbol> identifiers, Location location)
        {
            if (_readSide.InvalidRepositoryResult(result, identifiers, context.CancellationToken) is { } invalid)
            {
                Report(context, ApplicationRules.RepositoryResult, RepositoryMemberTypeLocation(context, member) ?? location,
                    member, invalid, result);
            }
        }

        private static Location? RepositoryMemberTypeLocation(SymbolAnalysisContext context, ISymbol member)
        {
            var reference = member.DeclaringSyntaxReferences.FirstOrDefault(candidate =>
                context.Compilation.ContainsSyntaxTree(candidate.SyntaxTree));
            return reference?.GetSyntax(context.CancellationToken) switch
            {
                MethodDeclarationSyntax method => method.ReturnType.GetLocation(),
                BasePropertyDeclarationSyntax property => property.Type.GetLocation(),
                _ => LocalLocation(context.Compilation, member)
            };
        }

        private IEnumerable<ISymbol> GetRepositoryMembers(INamedTypeSymbol repository)
        {
            return repository.AllInterfaces.Where(contract => !ApplicationSymbols.Same(contract.OriginalDefinition, _symbols.ReadRepository))
                .Append(repository).SelectMany(contract => contract.GetMembers())
                .Where(member => member.DeclaredAccessibility == Accessibility.Public && !member.IsStatic
                    && member is IMethodSymbol { MethodKind: MethodKind.Ordinary or MethodKind.EventAdd or MethodKind.EventRemove }
                        or IPropertySymbol)
                .Distinct(SymbolEqualityComparer.Default);
        }

        private string[]? GetAggregateFeatures(Compilation compilation, CancellationToken cancellationToken)
        {
            var name = compilation.Assembly.Name;
            var domainName = name.Substring(0, name.Length - ApplicationSymbols.ApplicationSuffix.Length) + ".Domain";
            var domains = compilation.SourceModule.ReferencedAssemblySymbols.Where(assembly => assembly.Name == domainName).ToArray();
            if (domains.Length != 1 || _symbols.AggregateRoot is null)
            {
                return null;
            }

            return
            [
                .. ApplicationSymbols.Types(domains[0].GlobalNamespace, cancellationToken)
                    .Where(type => ApplicationSymbols.IsConcreteClass(type) && ApplicationSymbols.Implements(type, _symbols.AggregateRoot))
                    .Select(type => type.Name.Pluralize(inputIsKnownToBeSingular: true))
                    .OrderBy(feature => feature, StringComparer.Ordinal)
            ];
        }

        private static Location? GetTypeArgumentLocation(SymbolAnalysisContext context, INamedTypeSymbol type,
            INamedTypeSymbol contract, int argumentIndex)
        {
            foreach (var reference in type.DeclaringSyntaxReferences)
            {
                var declaration = (TypeDeclarationSyntax)reference.GetSyntax(context.CancellationToken);
                if (declaration.BaseList is not { } list)
                {
                    continue;
                }

                var model = context.Compilation.GetSemanticModel(reference.SyntaxTree);
                foreach (var baseType in list.Types.Select(baseType => baseType.Type))
                {
                    var name = baseType switch
                    {
                        QualifiedNameSyntax qualified => qualified.Right,
                        AliasQualifiedNameSyntax alias => alias.Name,
                        SimpleNameSyntax simple => simple,
                        _ => null
                    };
                    if (ApplicationSymbols.Same(model.GetTypeInfo(baseType, context.CancellationToken).Type, contract)
                        && name is GenericNameSyntax generic
                        && generic.TypeArgumentList.Arguments.Count == contract.Arity)
                    {
                        return generic.TypeArgumentList.Arguments[argumentIndex].GetLocation();
                    }
                }
            }

            return null;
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
            var properties = ImmutableDictionary<string, string?>.Empty
                .Add(ApplicationRules.ExpectedName, expectedName)
                .Add(ApplicationRules.ExpectedNamespace, expectedNamespace);
            context.ReportDiagnostic(Diagnostic.Create(rule, location, properties, arguments));
        }
    }

    private sealed class UseCaseParticipants
    {
        private readonly CSharpCompilation _compilation;
        private readonly Dictionary<ITypeSymbol, List<Participant>> _handlers = new(SymbolEqualityComparer.Default);
        private readonly Dictionary<ITypeSymbol, List<Participant>> _validators = new(SymbolEqualityComparer.Default);

        internal UseCaseParticipants(CSharpCompilation compilation, IEnumerable<INamedTypeSymbol> types, ApplicationSymbols symbols)
        {
            _compilation = compilation;
            foreach (var type in types.Where(ApplicationSymbols.IsConcreteClass))
            {
                Index(_handlers, type, symbols.RequestHandlers(type));
                Index(_validators, type, ApplicationSymbols.Contracts(type, symbols.Validator));
            }
        }

        internal INamedTypeSymbol[] Handlers(ITypeSymbol request)
        {
            return Find(_handlers, request);
        }

        internal INamedTypeSymbol[] Validators(ITypeSymbol request)
        {
            return Find(_validators, request);
        }

        private INamedTypeSymbol[] Find(Dictionary<ITypeSymbol, List<Participant>> index, ITypeSymbol request)
        {
            if (!index.TryGetValue(request.OriginalDefinition, out var participants))
            {
                return [];
            }

            return
            [
                .. participants.Where(participant => RequestTypeMatcher.Matches(_compilation, participant.Request, request))
                    .Select(participant => participant.Type).Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default)
            ];
        }

        private static void Index(Dictionary<ITypeSymbol, List<Participant>> index, INamedTypeSymbol type,
            IEnumerable<INamedTypeSymbol> contracts)
        {
            foreach (var request in contracts.Select(contract => contract.TypeArguments[0]).Distinct<ITypeSymbol>(SymbolEqualityComparer.Default))
            {
                var definition = request.OriginalDefinition;
                if (!index.TryGetValue(definition, out var participants))
                {
                    participants = [];
                    index.Add(definition, participants);
                }

                participants.Add(new Participant(request, type));
            }
        }

        private sealed class Participant(ITypeSymbol request, INamedTypeSymbol type)
        {
            internal ITypeSymbol Request { get; } = request;
            internal INamedTypeSymbol Type { get; } = type;
        }
    }
}
