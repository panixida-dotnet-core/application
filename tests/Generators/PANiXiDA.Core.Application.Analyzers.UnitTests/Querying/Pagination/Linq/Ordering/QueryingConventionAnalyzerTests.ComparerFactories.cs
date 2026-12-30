namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Custom comparer factories do not access nonexistent comparison arguments")]
    [InlineData("var value = Comparer<int>.Create();", 0)]
    [InlineData("sortingParameters = SortingParameters.None; var value = Comparer<int>.Create();", 1)]
    [InlineData("var value = Comparer<int>.Create(1);", 0)]
    [InlineData("var value = Comparer<int>.Create((x, y) => 0);", 0)]
    [InlineData("var value = Array.CreateInstance(typeof(int), 1);", 0)]
    [InlineData("var value = System.Threading.Tasks.Task.Run(() => 1);", 0)]
    [InlineData("var value = System.Collections.Generic.Comparer<int>.Create((x, y) => 0);", 0)]
    public async Task Analyze_WhenComparersShareMetadataNames_RequiresTheFrameworkFactory(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Comparer<T>
            {
                public static Comparer<T> Create() => new();
                public static Comparer<T> Create(T item) => new();
                public static Comparer<T> Create(Comparison<T> comparison) => new();
            }

            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
