namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Spread elements expand in order and enumerate tracked sources at construction")]
    [InlineData("SortingParameters[] copy = [.. values]; sortingParameters = copy[0];", 0)]
    [InlineData("SortingParameters[] copy = [SortingParameters.None, .. values, .. values]; sortingParameters = copy[2];", 0)]
    [InlineData("SortingParameters[] copy = [.. Source()];", 1)]
    [InlineData("SortingParameters[] copy = [.. Source()]; sortingParameters = copy[0];", 0)]
    [InlineData("SortingParameters[] copy = [.. Source()]; sortingParameters = copy[1];", 1)]
    [InlineData("SortingParameters[] copy = [.. Source().Take(1)];", 0)]
    [InlineData("SortingParameters[] copy = [.. values, .. Source(), sortingParameters]; sortingParameters = copy[3];", 1)]
    [InlineData("SortingParameters[] copy = [.. values]; values[0] = SortingParameters.None; sortingParameters = copy[0];", 0)]
    public async Task Analyze_WhenCopyingASequence_PreservesSpreadElementsAndEffects(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var values = new[] { sortingParameters };
                    System.Collections.Generic.IEnumerable<SortingParameters> Source()
                    {
                        yield return sortingParameters;
                        sortingParameters = SortingParameters.None;
                        yield return sortingParameters;
                    }
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "A write invalidates old literal values before evaluating filters")]
    [InlineData("_ = values.Concat(Reset()).First(value => value == 0);", 0)]
    [InlineData("values[0] = 1; _ = values.Concat(Reset()).First(value => value == 0);", 1)]
    [InlineData("values[index] = 1; _ = values.Concat(Reset()).First(value => value == 0);", 1)]
    [InlineData("if (index == 0) values[0] = 1; _ = values.Concat(Reset()).First(value => value == 0);", 1)]
    public async Task Analyze_WhenFilteringAnOverwrittenElement_DiscardsStaleConstants(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int index)
                {
                    System.Collections.Generic.IEnumerable<int> Reset() { sortingParameters = SortingParameters.None; yield return 0; }
                    var values = new[] { 0 };
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Expanded spreads align scalar expressions with their actual slots")]
    [InlineData("_ = values.Take(2).Concat(Reset()).First(x => x == 0);", 1)]
    [InlineData("_ = values.Take(2).Concat(Reset()).First(x => x == 2);", 0)]
    [InlineData("_ = values.Concat(Reset()).First(x => x == 0);", 0)]
    [InlineData("var pair = new[] { 1, 2 }; int[] copy = [.. pair, 0]; _ = copy.Take(2).Concat(Reset()).First(x => x == 0);", 1)]
    [InlineData("int[] copy = [.. Array.Empty<int>(), 0]; _ = copy.Concat(Reset()).First(x => x == 0);", 0)]
    public async Task Analyze_WhenFilteringExpandedSpreads_UsesAlignedLiterals(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerable<int> Reset() { sortingParameters = SortingParameters.None; yield return 0; }
                    int[] values = [.. new[] { 1, 2 }, 0];
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Repeated allocations in a selector belong to the individual callback invocation")]
    [InlineData("var wrapped = input.Select(value => new[] { value }).ToArray(); sortingParameters = wrapped[0][0];", 1)]
    [InlineData("var wrapped = input.Select(value => new[] { value }).ToArray(); sortingParameters = wrapped[1][0];", 0)]
    [InlineData("var wrapped = input.Reverse().Select(value => new[] { value }).ToList(); sortingParameters = wrapped[0][0];", 0)]
    [InlineData("var wrapped = input.Reverse().Select(value => new[] { value }).ToList(); sortingParameters = wrapped[1][0];", 1)]
    [InlineData("var wrapped = input.Select(value => new[] { value }).ToArray(); wrapped[0][0] = SortingParameters.None; sortingParameters = wrapped[1][0];", 0)]
    public async Task Analyze_WhenProjectingNestedArrays_KeepsEarlierAllocations(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var input = new[] { SortingParameters.None, sortingParameters };
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
