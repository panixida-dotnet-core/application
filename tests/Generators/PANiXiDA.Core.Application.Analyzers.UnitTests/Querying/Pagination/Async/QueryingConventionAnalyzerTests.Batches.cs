namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "WhenAll retains each constituent continuation until awaited")]
    [InlineData("await Task.WhenAll(Reset());", 1)]
    [InlineData("_ = Task.WhenAll(Reset());", 0)]
    [InlineData("var pending = Task.WhenAll(Reset(), DropPage()); await pending;", 2)]
    [InlineData("var tasks = new[] { Reset(), DropPage() }; await Task.WhenAll(tasks);", 2)]
    [InlineData("Task[] tasks = [Reset(), DropPage()]; await Task.WhenAll(tasks);", 2)]
    [InlineData("var tasks = new[] { Reset() }; await tasks[0];", 1)]
    [InlineData("var tasks = new[,] { { Reset() } }; _ = tasks[0, 0];", 0)]
    [InlineData("var tasks = new[] { Reset() }; int index = 0; _ = tasks[index];", 0)]
    public async Task Analyze_WhenCombiningTasks_CompletesAllWork(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public async Task<PageQuery> Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    async Task Reset() { await Task.Yield(); sortingParameters = SortingParameters.None; }
                    async Task DropPage() { await Task.Yield(); paginationParameters = new(2, 10); }
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "WhenAll completes synchronously for empty and completed batches")]
    [InlineData("await Task.WhenAll(Task.CompletedTask);", 1)]
    [InlineData("await Task.WhenAll((System.Collections.Generic.IEnumerable<Task>)new[] { Task.CompletedTask });", 1)]
    [InlineData("await Task.WhenAll(Task.FromResult(1), Task.FromResult(2));", 1)]
    [InlineData("await Task.WhenAll();", 1)]
    [InlineData("await Task.WhenAll(Array.Empty<Task>());", 1)]
    [InlineData("var ready = new[] { Task.CompletedTask }; await Task.WhenAll(ready);", 1)]
    [InlineData("await Task.WhenAll(Task.CompletedTask, gate.Task);", 0)]
    [InlineData("await Task.WhenAll(batch);", 0)]
    public async Task Analyze_WhenAwaitingACompletedBatch_ContinuesImmediately(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, Task[] batch)
                {
                    var gate = new TaskCompletionSource<bool>();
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

    [Theory(DisplayName = "WhenAll consumes task iterators synchronously and retains yielded continuations")]
    [InlineData("_ = Task.WhenAll(Tasks());", 1)]
    [InlineData("_ = Task.WhenAll(Later());", 0)]
    [InlineData("var batch = Task.WhenAll(Later()); gate.SetResult(true); await batch;", 1)]
    [InlineData("_ = Task.WhenAll(new[] { 1 }.Select(x => { sortingParameters = SortingParameters.None; return Task.CompletedTask; }));", 1)]
    [InlineData("var batch = Task.WhenAll(new[] { 1 }.Select(_ => Drop())); gate.SetResult(true); await batch;", 1)]
    [InlineData("_ = Task.WhenAll(flag ? Tasks() : Later());", 1)]
    [InlineData("async Task Reset() { await Task.WhenAll(Enumerable.Repeat(Task.CompletedTask, 1).Select(_ => Task.CompletedTask)); sortingParameters = SortingParameters.None; } _ = Reset();", 1)]
    public async Task Analyze_WhenCombiningADeferredTaskSource_TracksEnumerationAndCompletion(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public async Task<PageQuery> Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var gate = new TaskCompletionSource<bool>();
                    async Task Drop()
                    {
                        await gate.Task;
                        sortingParameters = SortingParameters.None;
                    }
                    System.Collections.Generic.IEnumerable<Task> Tasks()
                    {
                        sortingParameters = SortingParameters.None;
                        yield return Task.CompletedTask;
                    }
                    System.Collections.Generic.IEnumerable<Task> Later()
                    {
                        yield return Drop();
                    }
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
