namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    private const string GeneratedMapperDocument = "Mapper.g.cs";

    [Theory(DisplayName = "Method parameter names and pairing are checked in any consuming assembly")]
    [InlineData(PresentationProject)]
    [InlineData(InfrastructureProject)]
    [InlineData("Example")]
    public async Task Analyze_WhenMethodsUseQueryingParameters_ReportsNamesAndMissingSorting(string assembly)
    {
        var diagnostics = await AnalyzeAsync(QueryingUsings + """
            internal class Layer
            {
                private static void Map(PaginationParameters page, SortingParameters order) { }
                protected PaginationResult<int> Filter(PaginationParameters paginationParameters) => throw new NotSupportedException();
                internal static string Endpoint(PaginationParameters paginationParameters, SortingParameters sortingParameters) => "ok";
                public void Sort(SortingParameters sortingParameters) { }
            }
            """, assembly);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe([ParameterName, ParameterName, MethodSorting]);
        diagnostics.Where(diagnostic => diagnostic.Id == ParameterName).Select(diagnostic => diagnostic.GetMessage())
            .Order().ShouldBe([
                "Method parameter 'order' of type 'SortingParameters' must be named 'sortingParameters'",
                "Method parameter 'page' of type 'PaginationParameters' must be named 'paginationParameters'"
            ]);
        diagnostics.Single(diagnostic => diagnostic.Id == MethodSorting).GetMessage().ShouldContain("'Filter'");
    }

    [Fact(DisplayName = "Methods without duplicate exact querying types remain valid")]
    public async Task Analyze_WhenParametersDifferFromTheExactTypes_UsesTheirRuntimeSignatures()
    {
        var diagnostics = await AnalyzeAsync(QueryingUsings + """
            namespace Example
            {
                public sealed class PaginationParameters;
                public sealed class SortingParameters;
                public static class Layer
                {
                    public static void Unrelated(PaginationParameters page, SortingParameters order) { }
                }
            }

            internal static class Endpoint
            {
                internal static string Map(PaginationParameters? paginationParameters, SortingParameters? sortingParameters) => "ok";
                internal static void ByReference(ref PaginationParameters page, in SortingParameters order) { }
                internal static void Array(PaginationParameters[] page, SortingParameters[] order) { }
                internal static void Generic<T>(T page) { }
                internal static PaginationResult<int> MissingSorting(PaginationParameters paginationParameters, in SortingParameters order) => throw new NotSupportedException();
                internal static PaginationResult<int> WrongAssembly(PaginationParameters paginationParameters, Example.SortingParameters order) => throw new NotSupportedException();
            }
            """);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe([MethodSorting, MethodSorting]);
        diagnostics.Select(diagnostic => diagnostic.GetMessage()).Order().ShouldBe([
            "Method 'MissingSorting' accepting PaginationParameters must also accept SortingParameters",
            "Method 'WrongAssembly' accepting PaginationParameters must also accept SortingParameters"
        ]);
    }

    [Fact(DisplayName = "Only emitted reflection methods are considered")]
    public async Task Analyze_WhenMethodsAreGeneratedSpecialOrNotEmitted_UsesTheReflectionScope()
    {
        var diagnostics = await AnalyzeAsync(QueryingUsings + """
            [CompilerGenerated]
            internal sealed class Generated
            {
                internal static void Map(PaginationParameters page) { }

                internal sealed class Nested
                {
                    internal static void Map(PaginationParameters nestedPage) { }
                }
            }

            internal partial class Layer
            {
                internal Layer(PaginationParameters page) { }
                public int this[PaginationParameters page] => 0;
                public static int operator +(Layer layer, PaginationParameters page) => 0;
                [CompilerGenerated]
                internal static void Generated(PaginationParameters page) { }

                [SpecialName]
                internal static void Special(PaginationParameters page) { }

                static partial void Erased(PaginationParameters page);
                static partial void Retained(PaginationParameters emittedPage);
                static partial void Retained(PaginationParameters emittedPage) { }

                private static void Enclosing()
                {
                    static void Local(PaginationParameters page) { }
                    Action<PaginationParameters> invoke = Local;
                    _ = invoke;
                }
            }

            internal interface IMapper
            {
                void Map(PaginationParameters paginationParameters, SortingParameters sortingParameters);
            }

            internal sealed class Explicit : IMapper
            {
                void IMapper.Map(PaginationParameters explicitPage, SortingParameters sortingParameters) { }
            }

            internal delegate void Mapper(PaginationParameters delegatePage, SortingParameters sortingParameters);
            """);

        diagnostics.Where(diagnostic => diagnostic.Id == ParameterName).Select(diagnostic => diagnostic.GetMessage()).Order().ShouldBe([
            "Method parameter 'delegatePage' of type 'PaginationParameters' must be named 'paginationParameters'",
            "Method parameter 'emittedPage' of type 'PaginationParameters' must be named 'paginationParameters'",
            "Method parameter 'explicitPage' of type 'PaginationParameters' must be named 'paginationParameters'",
            "Method parameter 'nestedPage' of type 'PaginationParameters' must be named 'paginationParameters'"
        ]);
        diagnostics.Length.ShouldBe(4);
    }

    [Fact(DisplayName = "Generated C# participates unless the emitted member is marked CompilerGenerated")]
    public async Task Analyze_WhenDocumentIsGenerated_AnalyzesItsOrdinaryMethods()
    {
        var diagnostics = await AnalyzeAsync(QueryingUsings + """
            internal static class GeneratedMapper
            {
                internal static PaginationResult<int> Map(PaginationParameters page) => throw new NotSupportedException();
            }
            """, sourcePath: GeneratedMapperDocument);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe([ParameterName, MethodSorting]);
    }
}
