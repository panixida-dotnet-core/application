using Microsoft.CodeAnalysis;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Contracts;
using PANiXiDA.Core.Application.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    private const string ShapesDocument = "Shapes.cs";
    private const string ShapesMetadataName = "Shapes`1";
    private const string UnconstrainedMetadataName = "Unconstrained`1";
    private const string ConstrainedMetadataName = "Constrained`1";

    [Fact(DisplayName = "Pagination shape detection handles direct results and non-generic read-model envelopes")]
    public async Task Analyze_PaginationResultShape_DistinguishesPagesFromLookalikesAndRefProperties()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject(ApplicationProject);
        var document = workspace.AddDocument(project, ShapesDocument, PaginationUsings + """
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
        var application = compilation.SourceModule.ReferencedAssemblySymbols.Single(assembly => assembly.Name == ApplicationAssembly);
        var shapes = compilation.GetTypeByMetadataName(ShapesMetadataName)!;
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
        pagination.IsPaginatedResult(compilation.GetTypeByMetadataName(ConstrainedMetadataName)!.TypeParameters[0]).ShouldBe(true);
        pagination.IsPaginatedResult(compilation.GetTypeByMetadataName(UnconstrainedMetadataName)!.TypeParameters[0]).ShouldBe(false);
        pagination.HasPaginationParameters(compilation.CreateArrayTypeSymbol(shapes)).ShouldBeFalse();
        new PaginationContracts(compilation.Assembly, compilation)
            .IsPaginatedResult(compilation.GetTypeByMetadataName(ConstrainedMetadataName)!.TypeParameters[0]).ShouldBe(false);
    }
}
