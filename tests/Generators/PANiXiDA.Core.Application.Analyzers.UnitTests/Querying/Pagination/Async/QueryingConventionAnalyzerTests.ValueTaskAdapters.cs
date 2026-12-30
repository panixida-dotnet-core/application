namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "AsTask preserves completion for the framework ValueTask adapters")]
    [InlineData("new ValueTask().AsTask()", 1)]
    [InlineData("new ValueTask<int>(1).AsTask()", 1)]
    [InlineData("new ValueTask(Task.CompletedTask).AsTask().ConfigureAwait(false)", 1)]
    [InlineData("new ValueTask(gate.Task).AsTask()", 0)]
    [InlineData("new ValueTask<int>(gate.Task).AsTask()", 0)]
    [InlineData("new Adapter().AsTask()", 0)]
    public async Task Analyze_WhenAdaptingValueTasks_PreservesTheSynchronousPrefix(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Adapter
            {
                public Task AsTask() => Task.Delay(1);
            }

            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var gate = new TaskCompletionSource<int>();
                    async Task Reset()
                    {
                        await {{statement}};
                        sortingParameters = SortingParameters.None;
                    }
                    _ = Reset();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
