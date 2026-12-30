namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Nested awaits suspend only when the analyzed call can still be pending")]
    [InlineData("await Task.CompletedTask;", "await Ready();", 1)]
    [InlineData("await Task.CompletedTask;", "var task = Ready(); await task;", 1)]
    [InlineData("await Task.CompletedTask;", "await Ready().ConfigureAwait(false);", 1)]
    [InlineData("await gate.Task;", "await Ready();", 0)]
    [InlineData("if (flag) await gate.Task;", "await Ready();", 0)]
    public async Task Analyze_WhenAwaitingAnotherLocalFunction_KeepsKnownSynchronousCompletion(string ready, string body, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper(bool flag)
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var gate = new TaskCompletionSource<bool>();
                    async Task Ready() { {{ready}} }
                    async Task Reset()
                    {
                        {{body}}
                        sortingParameters = SortingParameters.None;
                    }
                    _ = Reset();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Already-completed ValueTasks keep subsequent writes in the synchronous prefix")]
    [InlineData("await new ValueTask<int>(0);", 1)]
    [InlineData("var alias = new ValueTask<int>(0); await alias;", 1)]
    [InlineData("await default(ValueTask);", 1)]
    [InlineData("ValueTask<int> pending = default; await pending;", 1)]
    [InlineData("await new ValueTask();", 1)]
    [InlineData("await new ValueTask<int>();", 1)]
    [InlineData("await new ValueTask(Task.CompletedTask);", 1)]
    [InlineData("var gate = new TaskCompletionSource<int>(); await new ValueTask<int>(gate.Task);", 0)]
    [InlineData("await new ValueTask<int>(Task.FromResult(0));", 1)]
    public async Task Analyze_WhenAwaitingAValueTask_RecognizesInlineAndDefaultResults(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    async Task Reset()
                    {
                        {{statement}}
                        sortingParameters = SortingParameters.None;
                    }
                    _ = Reset();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Async local calls receive the completion state of the evaluated arguments")]
    [InlineData("_ = Reset(Task.CompletedTask);", 1)]
    [InlineData("var ready = Task.CompletedTask; _ = Reset(ready);", 1)]
    [InlineData("_ = Reset(gate.Task);", 0)]
    [InlineData("var ready = Task.CompletedTask; _ = Reset(ready); sortingParameters = SortingParameters.None; _ = Reset(gate.Task);", 1)]
    [InlineData("async Task Change(ValueTask<int> wait) { await wait; sortingParameters = SortingParameters.None; } _ = Change(new ValueTask<int>(1));", 1)]
    public async Task Analyze_WhenPassingACompletedTask_ExecutesTheSynchronousPrefix(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    async Task Reset(Task wait)
                    {
                        await wait;
                        sortingParameters = SortingParameters.None;
                    }
                    var gate = new TaskCompletionSource<bool>();
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "WhenAll observes captured tasks and subsequent element writes")]
    [InlineData("Task wait = gate.Task; var batch = new[] { wait }; wait = Task.CompletedTask;", 0)]
    [InlineData("Task wait = Task.CompletedTask; var batch = new[] { wait }; wait = gate.Task;", 1)]
    [InlineData("Task wait = Task.CompletedTask; Task[] batch = [wait]; wait = gate.Task;", 1)]
    [InlineData("Task[] batch = [gate.Task]; batch[0] = Task.CompletedTask;", 1)]
    [InlineData("var batch = new[] { Task.CompletedTask }; var alias = batch; alias[0] = gate.Task;", 0)]
    [InlineData("var batch = new[] { Task.CompletedTask }; batch[offset] = gate.Task;", 0)]
    [InlineData("var batch = new[] { Task.CompletedTask }; if (flag) batch[0] = gate.Task;", 0)]
    [InlineData("var batch = new[] { Task.CompletedTask }; ref var item = ref batch[0]; item = gate.Task;", 0)]
    public async Task Analyze_WhenAssigningTaskElements_PreservesCompletionAtStorage(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag, int offset)
                {
                    var gate = new TaskCompletionSource<bool>();
                    async Task Reset()
                    {
                        {{statement}}
                        await Task.WhenAll(batch);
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
