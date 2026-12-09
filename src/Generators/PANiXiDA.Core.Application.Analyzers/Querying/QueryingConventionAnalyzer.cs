using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.Analyzers.Querying;

/// <summary>
/// Checks pagination and sorting conventions on method signatures and query properties.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class QueryingConventionAnalyzer : DiagnosticAnalyzer
{
    private const string CompilerGeneratedAttribute = "System.Runtime.CompilerServices.CompilerGeneratedAttribute";
    private const string SpecialNameAttribute = "System.Runtime.CompilerServices.SpecialNameAttribute";
    private const string IsTestProject = "build_property.IsTestProject";
    private const string IsTestingPlatformApplication = "build_property.IsTestingPlatformApplication";
    private const string TrueValue = "true";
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
            var options = start.Options.AnalyzerConfigOptionsProvider.GlobalOptions;
            if (IsEnabled(options, IsTestProject) || IsEnabled(options, IsTestingPlatformApplication))
            {
                return;
            }

            var compilation = start.Compilation;
            var assembly = compilation.Assembly.Name == ApplicationMetadataNames.ApplicationNamespace
                ? compilation.Assembly
                : compilation.SourceModule.ReferencedAssemblySymbols.FirstOrDefault(
                    candidate => candidate.Name == ApplicationMetadataNames.ApplicationNamespace);
            if (assembly is null)
            {
                return;
            }

            var declarations = new QueryingTypes(assembly, compilation);
            start.RegisterSymbolAction(context => AnalyzeType(context, declarations), SymbolKind.NamedType);
        });
    }

    private static bool IsEnabled(AnalyzerConfigOptions options, string property)
    {
        return options.TryGetValue(property, out var value) && string.Equals(value, TrueValue, StringComparison.OrdinalIgnoreCase);
    }

    private static void AnalyzeType(SymbolAnalysisContext context, QueryingTypes declarations)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        if (!type.GetAttributes().Any(attribute => ApplicationSymbolFacts.Same(attribute.AttributeClass, declarations.CompilerGenerated)))
        {
            foreach (var method in type.GetMembers().OfType<IMethodSymbol>())
            {
                if (IsAnalyzedMethod(method, declarations))
                {
                    AnalyzeMethod(context, method, declarations);
                }
            }
        }

        if (type.AllInterfaces.Any(contract => ApplicationSymbolFacts.Same(contract.OriginalDefinition, declarations.Query)))
        {
            AnalyzeQuery(context, type, declarations);
        }
    }

    private static bool IsAnalyzedMethod(IMethodSymbol method, QueryingTypes declarations)
    {
        return method.MethodKind is MethodKind.Ordinary or MethodKind.ExplicitInterfaceImplementation or MethodKind.DelegateInvoke
            && (!method.IsPartialDefinition || method.PartialImplementationPart is not null)
            && !method.GetAttributes().Any(attribute =>
                ApplicationSymbolFacts.Same(attribute.AttributeClass, declarations.CompilerGenerated)
                || ApplicationSymbolFacts.Same(attribute.AttributeClass, declarations.SpecialName));
    }

    private static void AnalyzeMethod(SymbolAnalysisContext context, IMethodSymbol method, QueryingTypes declarations)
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

        if (pagination is not null && !hasSorting)
        {
            context.ReportDiagnostic(Diagnostic.Create(QueryingRules.MethodSorting, pagination.Locations[0], method.Name));
        }
    }

    private static void AnalyzeQuery(SymbolAnalysisContext context, INamedTypeSymbol query, QueryingTypes declarations)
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
    }

    private sealed class QueryingTypes(IAssemblySymbol assembly, Compilation compilation)
    {
        internal INamedTypeSymbol? Pagination { get; } = assembly.GetTypeByMetadataName(ApplicationMetadataNames.PaginationParameters);
        internal INamedTypeSymbol? Sorting { get; } = assembly.GetTypeByMetadataName(ApplicationMetadataNames.SortingParameters);
        internal INamedTypeSymbol? Query { get; } = assembly.GetTypeByMetadataName(ApplicationMetadataNames.Query);
        internal INamedTypeSymbol? CompilerGenerated { get; } = compilation.GetTypeByMetadataName(CompilerGeneratedAttribute);
        internal INamedTypeSymbol? SpecialName { get; } = compilation.GetTypeByMetadataName(SpecialNameAttribute);
    }
}
