using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination;
using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.Analyzers.Querying;

/// <summary>
/// Checks pagination and sorting conventions on method signatures and query properties.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed partial class QueryingConventionAnalyzer : DiagnosticAnalyzer
{
    private const string CompilerGeneratedAttribute = "System.Runtime.CompilerServices.CompilerGeneratedAttribute";
    private const string SpecialNameAttribute = "System.Runtime.CompilerServices.SpecialNameAttribute";
    private const string PaginationParameterName = "paginationParameters";
    private const string SortingParameterName = "sortingParameters";

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => QueryingRules.All;

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.RegisterCompilationStartAction(static start =>
        {
            if (ApplicationAnalyzerOptions.IsTestProject(start.Options))
            {
                return;
            }

            var compilation = start.Compilation;
            var assembly = compilation.SourceModule.ReferencedAssemblySymbols.FirstOrDefault(
                candidate => candidate.Name == ApplicationMetadataNames.ApplicationNamespace);
            if (assembly is null)
            {
                return;
            }

            var declarations = new QueryingTypes(assembly, compilation);
            start.RegisterSymbolAction(context => AnalyzeType(context, declarations), SymbolKind.NamedType);
            start.RegisterOperationAction(context => AnalyzeForwarding(context, declarations), OperationKind.Argument);
        });
    }

    private static void AnalyzeType(SymbolAnalysisContext context, QueryingTypes declarations)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        if (!type.GetAttributes().Any(attribute => ApplicationSymbolFacts.Same(attribute.AttributeClass, declarations.CompilerGenerated)))
        {
            var isReadRepository = ApplicationSymbolFacts.Implements(type, declarations.ReadRepository);
            var methods = type.GetMembers().OfType<IMethodSymbol>().Where(method => IsAnalyzedMethod(method, declarations));
            foreach (var method in methods)
            {
                AnalyzeMethod(context, method, declarations, isReadRepository);
            }
        }

        var queryContracts = type.AllInterfaces.Where(contract => ApplicationSymbolFacts.Same(contract.OriginalDefinition, declarations.Query)).ToArray();
        if (queryContracts.Length != 0)
        {
            AnalyzeQuery(context, type, declarations, queryContracts);
        }

        AnalyzeHandlerPagination(context, type, declarations);
    }

    private static bool IsAnalyzedMethod(IMethodSymbol method, QueryingTypes declarations)
    {
        return (method.MethodKind == MethodKind.DelegateInvoke
                || !method.IsImplicitlyDeclared && method.MethodKind is MethodKind.Ordinary or MethodKind.ExplicitInterfaceImplementation)
            && (!method.IsPartialDefinition || method.PartialImplementationPart is not null)
            && !method.GetAttributes().Any(attribute =>
                ApplicationSymbolFacts.Same(attribute.AttributeClass, declarations.CompilerGenerated)
                || ApplicationSymbolFacts.Same(attribute.AttributeClass, declarations.SpecialName));
    }

    private static void AnalyzeMethod(SymbolAnalysisContext context, IMethodSymbol method, QueryingTypes declarations,
        bool isReadRepository)
    {
        IParameterSymbol? pagination = null;
        var hasSorting = false;
        foreach (var parameter in method.Parameters)
        {
            if (parameter.RefKind != RefKind.None)
            {
                continue;
            }

            string expectedName;
            if (ApplicationSymbolFacts.Same(parameter.Type, declarations.Pagination))
            {
                pagination = parameter;
                expectedName = PaginationParameterName;
            }
            else if (ApplicationSymbolFacts.Same(parameter.Type, declarations.Sorting))
            {
                hasSorting = true;
                expectedName = SortingParameterName;
            }
            else
            {
                continue;
            }

            if (parameter.Name != expectedName)
            {
                context.ReportDiagnostic(Diagnostic.Create(QueryingRules.ParameterName, parameter.Locations[0],
                    parameter.Type.Name, parameter.Name, expectedName));
            }
        }

        if (pagination is not null && !hasSorting && IsPageContract(method, declarations, isReadRepository))
        {
            context.ReportDiagnostic(Diagnostic.Create(QueryingRules.MethodSorting, pagination.Locations[0], method.Name));
        }

        if (isReadRepository)
        {
            AnalyzeReadRepositoryPagination(context, method, declarations.PaginationPairs, pagination is not null);
        }
    }

    private static bool IsPageContract(IMethodSymbol method, QueryingTypes declarations, bool isReadRepository)
    {
        return isReadRepository && IsReadOperation(method) || ReturnsPageOrQuery(method.ReturnType, declarations);
    }

    private static bool ReturnsPageOrQuery(ITypeSymbol type, QueryingTypes declarations)
    {
        var result = declarations.PaginationPairs.Unwrap(type);
        return ApplicationSymbolFacts.Implements(result, declarations.Query)
            || declarations.PaginationPairs.IsPaginatedResult(result) == true;
    }

    private static void AnalyzeQuery(SymbolAnalysisContext context, INamedTypeSymbol query, QueryingTypes declarations,
        INamedTypeSymbol[] contracts)
    {
        var hasPagination = false;
        var hasSorting = false;
        foreach (var property in QueryProperties.GetPublicProperties(query))
        {
            if (property.RefKind != RefKind.None)
            {
                continue;
            }

            if (ApplicationSymbolFacts.Same(property.Type, declarations.Pagination))
            {
                hasPagination = true;
            }
            else if (ApplicationSymbolFacts.Same(property.Type, declarations.Sorting))
            {
                hasSorting = true;
            }
            else
            {
                continue;
            }

            if (property.MetadataName != property.Type.Name)
            {
                var location = ApplicationSymbolFacts.Same(property.ContainingType, query) ? property.Locations[0] : query.Locations[0];
                context.ReportDiagnostic(Diagnostic.Create(QueryingRules.PropertyName, location,
                    query, property.Type.Name, property.MetadataName));
            }
        }

        if (hasPagination && !hasSorting)
        {
            context.ReportDiagnostic(Diagnostic.Create(QueryingRules.QuerySorting, query.Locations[0], query));
        }

        AnalyzeQueryPagination(context, query, declarations.PaginationPairs, contracts, hasPagination);
    }

    private sealed class QueryingTypes(IAssemblySymbol assembly, Compilation compilation)
    {
        internal PaginationContracts PaginationPairs { get; } = new(assembly, compilation);
        internal INamedTypeSymbol? Pagination => PaginationPairs.Parameters;
        internal INamedTypeSymbol? Sorting { get; } = assembly.GetTypeByMetadataName(ApplicationMetadataNames.SortingParameters);
        internal INamedTypeSymbol? Query { get; } = assembly.GetTypeByMetadataName(ApplicationMetadataNames.Query);
        internal INamedTypeSymbol? QueryHandler { get; } = assembly.GetTypeByMetadataName(ApplicationMetadataNames.QueryHandler);
        internal INamedTypeSymbol? ReadRepository { get; } = assembly.GetTypeByMetadataName(ApplicationMetadataNames.ReadRepository);
        internal INamedTypeSymbol? CompilerGenerated { get; } = compilation.GetTypeByMetadataName(CompilerGeneratedAttribute);
        internal INamedTypeSymbol? SpecialName { get; } = compilation.GetTypeByMetadataName(SpecialNameAttribute);
    }
}
