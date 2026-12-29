namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "List mutations change the stored sequence through all of its aliases")]
    [InlineData("values.Add(other);", 1)]
    [InlineData("var alias = values; alias.Add(other);", 1)]
    [InlineData("values.Add(other); values.RemoveAt(1);", 0)]
    [InlineData("values.Add(other); values.Reverse();", 0)]
    [InlineData("values.AddRange(new[] { other });", 1)]
    [InlineData("values.Clear(); values.Add(sortingParameters);", 0)]
    [InlineData("values.Insert(1, other);", 1)]
    [InlineData("values.Insert(0, other);", 0)]
    [InlineData("values.Insert(index, other);", 1)]
    [InlineData("values.Add(other); values.RemoveAt(index);", 1)]
    [InlineData("values.Add(other); values.Reverse(0, 2);", 1)]
    [InlineData("values.Add(other); values.Sort();", 1)]
    [InlineData("values = new System.Collections.Generic.List<SortingParameters> { other, sortingParameters };", 0)]
    [InlineData("values = new System.Collections.Generic.List<SortingParameters>(values);", 0)]
    [InlineData("System.Collections.Generic.IList<SortingParameters> items = values; items.Insert(1, other);", 1)]
    [InlineData("System.Collections.Generic.ICollection<SortingParameters> items = values; items.Add(other);", 1)]
    [InlineData("_ = values.Contains(sortingParameters);", 0)]
    public async Task Analyze_WhenMutatingAMaterializedList_TracksTheResultingElements(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int index)
                {
                    var values = new[] { sortingParameters }.ToList();
                    var other = SortingParameters.None;
                    {{statement}}
                    return new PageQuery(paginationParameters, values.Last());
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
