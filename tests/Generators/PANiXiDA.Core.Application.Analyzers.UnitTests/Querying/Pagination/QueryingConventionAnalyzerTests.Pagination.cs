using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Application.Analyzers.Querying;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination;
using PANiXiDA.Core.Application.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    private const string PaginationUsings = QueryingUsings + """
        using System.Threading;
        using System.Threading.Tasks;
        using PANiXiDA.Core.Application.Messaging.Mediator.Handlers;
        using PANiXiDA.Core.Application.Querying;

        """;

    [Fact(DisplayName = "Queries pair public page parameters with results in both directions")]
    public async Task Analyze_QueryPagination_HandlesInheritanceWrappersAndGenericDeclarations()
    {
        var diagnostics = await AnalyzeAsync(PaginationUsings + """
            public class Settings<T>
            {
                public T PaginationParameters => default!;
                public SortingParameters SortingParameters => default!;
            }
            public class PageBase
            {
                public PaginationResult<int> Page => default!;
                public static PaginationResult<int> StaticPage => default!;
            }
            public sealed class InheritedEnvelope : PageBase, IReadModel;
            public sealed class AmbiguousEnvelope : PageBase, IReadModel
            {
                public PaginationResult<int> AnotherPage => default!;
            }
            public sealed class GenericEnvelope<T> : PageBase, IReadModel;
            public sealed class Paged : Settings<PaginationParameters>, IQuery<Result<PaginationResult<int>>>;
            public sealed class Wrapped : Settings<PaginationParameters>, IQuery<Result<Task<ValueTask<InheritedEnvelope>>>>;
            public sealed class QueryWithNoPage : Settings<PaginationParameters>, IQuery<Result<int>>;
            public sealed class QueryWithNoParameters : IQuery<Result<PaginationResult<int>>>;
            public sealed class AmbiguousPage : Settings<PaginationParameters>, IQuery<Result<AmbiguousEnvelope>>;
            public sealed class GenericPage : Settings<PaginationParameters>, IQuery<Result<GenericEnvelope<int>>>;
            public sealed class OpenPage<T> : Settings<PaginationParameters>, IQuery<Result<PaginationResult<T>>>;
            public sealed class OpenParameters<T> : Settings<T>, IQuery<Result<PaginationResult<int>>>;
            public sealed class Plain : IQuery<Result<int>>;
            """, projectName: "Example.Presentation");

        diagnostics.ShouldAllBe(item => item.Id == QueryPagination);
        diagnostics.Select(item => item.GetMessage().Split('\'')[1]).Order(StringComparer.Ordinal).ShouldBe(
            ["AmbiguousPage", "GenericPage", "OpenParameters<T>", "QueryWithNoPage", "QueryWithNoParameters"]);
    }

    [Fact(DisplayName = "Concrete query handlers pair the handled query parameters with their own results")]
    public async Task Analyze_HandlerPagination_UsesItsContractIncludingClosedAndConstrainedQueries()
    {
        var diagnostics = await AnalyzeAsync(PaginationUsings + """
            public abstract class Settings<T>
            {
                public T PaginationParameters => default!;
                public SortingParameters SortingParameters => default!;
            }
            public abstract class PagedQuery : Settings<PaginationParameters>, IQuery<Result<PaginationResult<int>>>;
            public sealed class OpenQuery<T> : Settings<T>, IQuery<Result>;
            public interface IPagedQuery : IQuery<Result<PaginationResult<int>>>
            {
                PaginationParameters PaginationParameters { get; }
                SortingParameters SortingParameters { get; }
            }
            public sealed class Covariant : IQueryHandler<PagedQuery, Result>
            {
                public Task<Result> HandleAsync(PagedQuery query, CancellationToken token) => throw new NotImplementedException();
            }
            public sealed class Closed : IQueryHandler<OpenQuery<PaginationParameters>, Result>
            {
                public Task<Result> HandleAsync(OpenQuery<PaginationParameters> query, CancellationToken token) => throw new NotImplementedException();
            }
            public sealed class ClassConstraint<T> : IQueryHandler<T, Result<PaginationResult<int>>> where T : PagedQuery
            {
                public Task<Result<PaginationResult<int>>> HandleAsync(T query, CancellationToken token) => throw new NotImplementedException();
            }
            public sealed class InterfaceConstraint<T> : IQueryHandler<T, Result<PaginationResult<int>>> where T : IPagedQuery
            {
                public Task<Result<PaginationResult<int>>> HandleAsync(T query, CancellationToken token) => throw new NotImplementedException();
            }
            public abstract class Abstract : IQueryHandler<PagedQuery, Result>
            {
                public abstract Task<Result> HandleAsync(PagedQuery query, CancellationToken token);
            }
            public sealed class ByReferenceQuery : IQuery<Result>
            {
                private PaginationParameters _page = new();
                public ref PaginationParameters PaginationParameters => ref _page;
            }
            public sealed class ByReferenceHandler : IQueryHandler<ByReferenceQuery, Result>
            {
                public Task<Result> HandleAsync(ByReferenceQuery query, CancellationToken token) => throw new NotImplementedException();
            }
            """, projectName: "Example.Presentation");

        diagnostics.ShouldAllBe(item => item.Id == HandlerPagination);
        diagnostics.Select(item => item.GetMessage().Split('\'')[1]).Order(StringComparer.Ordinal).ShouldBe(
            ["Closed", "Covariant", "InterfaceConstraint<T>"]);
    }

    [Fact(DisplayName = "Pagination shape detection handles direct results and non-generic read-model envelopes")]
    public async Task Analyze_PaginationResultShape_DistinguishesPagesFromLookalikesAndRefProperties()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Shapes.cs", PaginationUsings + """
            public class NotReadModel
            {
                public PaginationResult<int> Page => default!;
            }
            public class Envelope : NotReadModel, IReadModel;
            public class Generic<T> { public class Nested : Envelope; }
            public class StaticAndRef : IReadModel
            {
                private PaginationResult<int> _page = default!;
                public ref PaginationResult<int> Page => ref _page;
                public static PaginationResult<int> StaticPage => default!;
            }
            public class Constrained<T> where T : NotReadModel, IReadModel;
            public class Unconstrained<T>;
            public class Shapes<T>
            {
                public static PaginationResult<T> Direct => default!;
                public static Envelope Inherited => default!;
                public static NotReadModel NoMarker => default!;
                public static Generic<int>.Nested Nested => default!;
                public static StaticAndRef UnsupportedProperties => default!;
                public static Result<ValueTask<Task<PaginationResult<T>>>> Wrapped => default!;
                public static System.Collections.Generic.List<PaginationResult<int>> UnsupportedWrapper => default!;
                public static Result<Missing> Invalid => default!;
            }
            """);
        var compilation = (await document.Project.GetCompilationAsync(ApplicationWorkspace.CancellationToken))!;
        var application = compilation.SourceModule.ReferencedAssemblySymbols.Single(assembly => assembly.Name == "PANiXiDA.Core.Application");
        var shapes = compilation.GetTypeByMetadataName("Shapes`1")!;
        var pagination = new PaginationContracts(application, compilation);

        shapes.GetMembers().OfType<IPropertySymbol>().ToDictionary(property => property.Name, property => pagination.IsPaginatedResult(property.Type))
            .ShouldBe(new Dictionary<string, bool?>
            {
                ["Direct"] = true,
                ["Inherited"] = true,
                ["NoMarker"] = false,
                ["Nested"] = false,
                ["UnsupportedProperties"] = false,
                ["Wrapped"] = true,
                ["UnsupportedWrapper"] = false,
                ["Invalid"] = null
            });
        pagination.IsPaginatedResult(compilation.GetTypeByMetadataName("Constrained`1")!.TypeParameters[0]).ShouldBe(true);
        pagination.IsPaginatedResult(compilation.GetTypeByMetadataName("Unconstrained`1")!.TypeParameters[0]).ShouldBe(false);
        pagination.HasPaginationParameters(compilation.CreateArrayTypeSymbol(shapes)).ShouldBeFalse();
        new PaginationContracts(compilation.Assembly, compilation)
            .IsPaginatedResult(compilation.GetTypeByMetadataName("Constrained`1")!.TypeParameters[0]).ShouldBe(false);
    }

    [Fact(DisplayName = "Incomplete query and handler contracts are left to compiler diagnostics")]
    public async Task Analyze_UnresolvedPaginationContracts_DoNotReportSecondaryDiagnostics()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Incomplete.cs", PaginationUsings + """
            public sealed record Incomplete(PaginationParameters PaginationParameters, SortingParameters SortingParameters)
                : IQuery<Result<MissingPage>>;

            public sealed class MissingResultHandler : IQueryHandler<Incomplete, Result<MissingPage>>
            {
                public Task<Result<MissingPage>> HandleAsync(Incomplete query, CancellationToken token) => throw new NotImplementedException();
            }

            public sealed class MissingQueryHandler : IQueryHandler<MissingQuery, Result<PaginationResult<int>>>
            {
                public Task<Result<PaginationResult<int>>> HandleAsync(MissingQuery query, CancellationToken token) => throw new NotImplementedException();
            }
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project, new QueryingConventionAnalyzer());

        diagnostics.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Generated queries and handlers are checked in the compilation that receives them")]
    public async Task Analyze_GeneratedPagination_ReportsBothContractDiagnostics()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Infrastructure");
        var compilation = (await project.GetCompilationAsync(ApplicationWorkspace.CancellationToken))!;
        var driver = CSharpGeneratorDriver.Create([new PaginationProbeGenerator().AsSourceGenerator()],
            parseOptions: (CSharpParseOptions)project.ParseOptions!);
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var generated, out var generatorDiagnostics, ApplicationWorkspace.CancellationToken);
        var diagnostics = await generated.WithAnalyzers([new QueryingConventionAnalyzer()], project.AnalyzerOptions)
            .GetAnalyzerDiagnosticsAsync(ApplicationWorkspace.CancellationToken);

        generatorDiagnostics.ShouldBeEmpty();
        generated.GetDiagnostics(ApplicationWorkspace.CancellationToken).ShouldNotContain(item => item.Severity == DiagnosticSeverity.Error);
        diagnostics.Select(item => item.Id).Order().ShouldBe([QueryPagination, HandlerPagination]);
        diagnostics.ShouldAllBe(item => item.Location.SourceTree!.FilePath.EndsWith("GeneratedQueries.g.cs", StringComparison.Ordinal));
    }

    private sealed class PaginationProbeGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            context.RegisterPostInitializationOutput(output => output.AddSource("GeneratedQueries.g.cs", PaginationUsings + """
                public sealed class GeneratedQuery : IQuery<Result<PaginationResult<int>>>;
                public sealed class GeneratedHandler : IQueryHandler<GeneratedQuery, Result<PaginationResult<int>>>
                {
                    public Task<Result<PaginationResult<int>>> HandleAsync(GeneratedQuery query, CancellationToken token) => throw new NotImplementedException();
                }
                """));
        }
    }
}
