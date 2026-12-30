namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Synchronous task wrappers preserve completion on every path to the caller")]
    [InlineData("Task Ready() => Task.CompletedTask;", 1)]
    [InlineData("Task Ready() => Task.FromResult(1);", 1)]
    [InlineData("Task Ready() { var task = Task.CompletedTask; return task; }", 1)]
    [InlineData("Task Ready() { if (flag) return Task.CompletedTask; return Task.FromResult(1); }", 1)]
    [InlineData("Task Ready() { if (flag) return Task.CompletedTask; return gate.Task; }", 0)]
    [InlineData("Task Ready() { if (flag) return gate.Task; return Task.CompletedTask; }", 0)]
    [InlineData("Task Ready() => gate.Task;", 0)]
    [InlineData("Task Inner() => Task.CompletedTask; Task Ready() => Inner();", 1)]
    [InlineData("ValueTask Ready() => default;", 1)]
    [InlineData("ValueTask Ready() => new ValueTask(gate.Task);", 0)]
    public async Task Analyze_WhenAwaitingReturnedTasks_KeepsCompletionAcrossTheExitBlock(string declaration, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var gate = new TaskCompletionSource<bool>();
                    {{declaration}}
                    async Task Reset()
                    {
                        await Ready();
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
