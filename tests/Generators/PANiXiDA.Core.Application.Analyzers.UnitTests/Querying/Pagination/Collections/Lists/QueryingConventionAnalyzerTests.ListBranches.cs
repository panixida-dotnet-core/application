namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "List slots missing from one branch remain optional after the join")]
    [InlineData("if (flag) values.Clear(); sortingParameters = values.FirstOrDefault(SortingParameters.None);", 1)]
    [InlineData("if (flag) values.RemoveAt(0); sortingParameters = values.LastOrDefault(SortingParameters.None);", 1)]
    [InlineData("if (flag) values.Add(SortingParameters.None); sortingParameters = values.FirstOrDefault(SortingParameters.None);", 0)]
    [InlineData("if (flag) values.Add(SortingParameters.None); sortingParameters = values.LastOrDefault(sortingParameters);", 1)]
    [InlineData("if (flag) values.Clear(); sortingParameters = values.FirstOrDefault(sortingParameters);", 0)]
    [InlineData("values.Clear(); if (flag) values.Add(sortingParameters); sortingParameters = values.FirstOrDefault(SortingParameters.None);", 1)]
    [InlineData("if (flag) values.Clear(); else values[0] = sortingParameters; sortingParameters = values.FirstOrDefault(SortingParameters.None);", 1)]
    [InlineData("if (flag) values.Add(sortingParameters); sortingParameters = values.LastOrDefault(SortingParameters.None);", 0)]
    public async Task Analyze_WhenListLengthsDiffer_PreservesOptionalSlots(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var values = new[] { sortingParameters }.ToList();
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
