namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Unknown prefix conditions keep the stopped iterator path and run its cleanup")]
    [InlineData("TakeWhile(_ => flag).ToArray()", "", 1)]
    [InlineData("TakeWhile((_, i) => i == 1).ToList()", "", 1)]
    [InlineData("TakeWhile(_ => flag).Select(x => x).ToArray()", "", 1)]
    [InlineData("TakeWhile(_ => flag).ToArray()", "sortingParameters = input;", 0)]
    [InlineData("TakeWhile(_ => flag).ToArray()", "sortingParameters = SortingParameters.None;", 1)]
    [InlineData("TakeWhile(_ => true).ToArray()", "", 0)]
    [InlineData("TakeWhile(_ => false).ToArray()", "", 1)]
    [InlineData("Where(_ => flag).ToArray()", "", 0)]
    [InlineData("TakeWhile(_ => flag).OrderBy(x => x).GetEnumerator().MoveNext()", "", 1)]
    [InlineData("TakeWhile(_ => flag).SequenceEqual(new[] { 1, 2 })", "", 1)]
    [InlineData("TakeWhile(_ => flag).OrderBy(x => x).GetEnumerator().MoveNext()", "sortingParameters = input;", 0)]
    public async Task Analyze_WhenTakeWhileMayStop_MergesOnlyAfterDisposal(string terminal, string cleanup, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var input = sortingParameters;
                    System.Collections.Generic.IEnumerable<int> Values()
                    {
                        try
                        {
                            sortingParameters = SortingParameters.None;
                            yield return 1;
                            sortingParameters = input;
                            yield return 2;
                        }
                        finally
                        {
                            {{cleanup}}
                        }
                    }

                    _ = Values().{{terminal}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
