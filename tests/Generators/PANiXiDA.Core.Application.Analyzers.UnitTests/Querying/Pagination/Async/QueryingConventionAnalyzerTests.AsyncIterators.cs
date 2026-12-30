namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "An async iterator defers effects after an incomplete await until its advance completes")]
    [InlineData("_ = e.MoveNextAsync();", 0)]
    [InlineData("var pending = e.MoveNextAsync(); await Task.Yield();", 0)]
    [InlineData("var pending = e.MoveNextAsync(); gate.SetResult(true); await pending;", 1)]
    [InlineData("gate.SetResult(true); await e.MoveNextAsync(); sortingParameters = e.Current;", 0)]
    [InlineData("gate.SetResult(true); await e.MoveNextAsync(); await e.MoveNextAsync();", 0)]
    [InlineData("gate.SetResult(true); await e.MoveNextAsync(); await e.MoveNextAsync(); sortingParameters = e.Current;", 1)]
    [InlineData("gate.SetResult(true); await e.MoveNextAsync(); await e.MoveNextAsync(); await e.MoveNextAsync();", 0)]
    [InlineData("gate.SetResult(true); await foreach (var item in Values()) break;", 1)]
    public async Task Analyze_WhenAdvancingAnAsyncIterator_ResumesOnlyThroughThePendingTask(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public async Task<PageQuery> Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var gate = new TaskCompletionSource<bool>();
                    async System.Collections.Generic.IAsyncEnumerable<SortingParameters> Values()
                    {
                        await Task.CompletedTask;
                        var saved = sortingParameters;
                        await gate.Task;
                        sortingParameters = SortingParameters.None;
                        yield return saved;
                        await gate.Task;
                        sortingParameters = saved;
                        yield return SortingParameters.None;
                        await gate.Task;
                    }
                    var e = Values().GetAsyncEnumerator();
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "An incomplete disposal wait defers the remainder of the iterator finalizer")]
    [InlineData("_ = e.DisposeAsync();", 0)]
    [InlineData("var pending = e.DisposeAsync(); gate.SetResult(true); await pending;", 1)]
    [InlineData("gate.SetResult(true); await e.DisposeAsync();", 1)]
    public async Task Analyze_WhenDisposingAnAsyncIterator_DefersSuspendedCleanup(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public async Task<PageQuery> Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var gate = new TaskCompletionSource<bool>();
                    async System.Collections.Generic.IAsyncEnumerable<int> Values()
                    {
                        try { yield return 1; }
                        finally
                        {
                            await Task.CompletedTask;
                            await gate.Task;
                            sortingParameters = SortingParameters.None;
                        }
                    }
                    var e = Values().GetAsyncEnumerator();
                    await e.MoveNextAsync();
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
