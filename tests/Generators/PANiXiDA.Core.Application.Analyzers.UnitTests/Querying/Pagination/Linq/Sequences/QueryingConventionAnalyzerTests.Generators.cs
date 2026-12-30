namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Range and Repeat expose their bounds only when consumed")]
    [InlineData("Enumerable.Range(0, 1).Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();", 1)]
    [InlineData("Enumerable.Range(0, 0).Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();", 0)]
    [InlineData("Enumerable.Range(count: 2, start: 3).Skip(1).Select(x => { sortingParameters = SortingParameters.None; return x; }).First();", 1)]
    [InlineData("Enumerable.Range(0, count).Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();", 1)]
    [InlineData("sortingParameters = SortingParameters.None; Enumerable.Range(0, count).Select(x => { sortingParameters = saved; return x; }).ToArray();", 1)]
    [InlineData("_ = Enumerable.Range(0, 1).Select(x => { sortingParameters = SortingParameters.None; return x; });", 0)]
    [InlineData("sortingParameters = Enumerable.Repeat(sortingParameters, 2).Last();", 0)]
    [InlineData("sortingParameters = Enumerable.Repeat(SortingParameters.None, 2).First();", 1)]
    [InlineData("sortingParameters = Enumerable.Repeat(sortingParameters, count).FirstOrDefault(SortingParameters.None);", 1)]
    [InlineData("Enumerable.Empty<int>().Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();", 0)]
    [InlineData("sortingParameters = external.Current;", 1)]
    public async Task Analyze_WhenConsumingGenerators_ExecutesCallbacksAccordingToCount(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int count,
                    System.Collections.Generic.IEnumerator<SortingParameters> external)
                {
                    var saved = sortingParameters;
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "A nonconstant count can exceed a finite skipped prefix")]
    [InlineData("sortingParameters = generated.Skip(2).DefaultIfEmpty(input).First();", 1)]
    [InlineData("sortingParameters = generated.Skip(128).DefaultIfEmpty(input).First();", 1)]
    [InlineData("sortingParameters = generated.Skip(1).Skip(1).DefaultIfEmpty(input).First();", 1)]
    [InlineData("sortingParameters = generated.Take(2).Skip(2).DefaultIfEmpty(input).First();", 0)]
    [InlineData("sortingParameters = generated.Skip(int.MaxValue).DefaultIfEmpty(input).First();", 0)]
    [InlineData("sortingParameters = generated.Skip(0).DefaultIfEmpty(input).First();", 1)]
    [InlineData("sortingParameters = Enumerable.Repeat(input, count).Skip(2).DefaultIfEmpty(input).First();", 0)]
    [InlineData("Enumerable.Range(0,count).Skip(50).Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();", 1)]
    [InlineData("external.Skip(2).Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();", 1)]
    [InlineData("new int[count].Skip(2).Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();", 1)]
    [InlineData("Enumerable.Repeat(0,2).Skip(2).Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();", 0)]
    [InlineData("System.Collections.Generic.IEnumerable<int> Items() { yield return 1; } Items().Skip(1).Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();", 0)]
    [InlineData("external.Select(x => x).Skip(2).Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();", 1)]
    public async Task Analyze_WhenSkippingGeneratedItems_KeepsPossibleTailValues(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int count, int[] external)
                {
                    var input = sortingParameters;
                    var generated = Enumerable.Repeat(SortingParameters.None, count);
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "A bounded analysis prefix does not truncate a longer known sequence")]
    [InlineData("Enumerable.Repeat(other, 4097).Skip(4096).DefaultIfEmpty(input).First()", 1)]
    [InlineData("Enumerable.Repeat(input, 4097).Skip(4096).DefaultIfEmpty(other).First()", 0)]
    [InlineData("Enumerable.Repeat(other, 4097).Skip(4097).DefaultIfEmpty(input).First()", 0)]
    [InlineData("Enumerable.Repeat(other, int.MaxValue).Skip(int.MaxValue - 1).DefaultIfEmpty(input).First()", 1)]
    [InlineData("Enumerable.Repeat(input, 9000).Skip(1).DefaultIfEmpty(other).First()", 0)]
    [InlineData("Enumerable.Repeat(other, 4097).Skip(1).Skip(4096).DefaultIfEmpty(input).First()", 0)]
    [InlineData("Enumerable.Repeat(other, 4098).Skip(1).Skip(4096).DefaultIfEmpty(input).First()", 1)]
    public async Task Analyze_WhenSkippingBeyondTheStorageLimit_PreservesRemainingElements(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var input = sortingParameters;
                    var other = SortingParameters.None;
                    sortingParameters = {{statement}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
