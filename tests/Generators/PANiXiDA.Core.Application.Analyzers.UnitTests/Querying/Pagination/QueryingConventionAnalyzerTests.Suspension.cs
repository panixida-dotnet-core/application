namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Async functions apply synchronous writes before suspension and continue at await")]
    [InlineData("await gate.Task; sortingParameters = SortingParameters.None;", "_ = Reset();", 0)]
    [InlineData("await gate.Task; sortingParameters = SortingParameters.None;", "Reset().Wait();", 1)]
    [InlineData("await gate.Task; sortingParameters = SortingParameters.None;", "Reset().GetAwaiter().GetResult();", 1)]
    [InlineData("await Task.CompletedTask; try { sortingParameters = SortingParameters.None; throw new Exception(); } catch { sortingParameters = saved; }", "_ = Reset();", 0)]
    [InlineData("await Task.CompletedTask; try { sortingParameters = SortingParameters.None; throw new Exception(); } finally { sortingParameters = saved; }", "_ = Reset();", 0)]
    [InlineData("await Task.CompletedTask; try { throw new Exception(); } finally { sortingParameters = SortingParameters.None; }", "_ = Reset();", 1)]
    [InlineData("await gate.Task; sortingParameters = SortingParameters.None;", "await Reset().ConfigureAwait(false);", 1)]
    [InlineData("await gate.Task.ConfigureAwait(false); sortingParameters = SortingParameters.None;", "_ = Reset();", 0)]
    [InlineData("await Task.CompletedTask.ConfigureAwait(false); sortingParameters = SortingParameters.None;", "_ = Reset();", 1)]
    [InlineData("await Task.CompletedTask; sortingParameters = SortingParameters.None; throw new InvalidOperationException();", "_ = Reset();", 1)]
    [InlineData("await gate.Task; sortingParameters = SortingParameters.None; throw new InvalidOperationException();", "_ = Reset();", 0)]
    [InlineData("await Task.CompletedTask; sortingParameters = SortingParameters.None; throw new InvalidOperationException();", "try { await Reset(); } catch { return new PageQuery(paginationParameters, sortingParameters); } return null!;", 1)]
    [InlineData("await gate.Task; sortingParameters = SortingParameters.None;", "await Reset();", 1)]
    [InlineData("await gate.Task; sortingParameters = SortingParameters.None;", "var pending = Reset(); gate.SetResult(true); await pending;", 1)]
    [InlineData("sortingParameters = SortingParameters.None; await gate.Task; sortingParameters = saved;", "_ = Reset();", 1)]
    [InlineData("sortingParameters = SortingParameters.None; await gate.Task; sortingParameters = saved;", "await Reset();", 0)]
    [InlineData("await Task.CompletedTask; sortingParameters = SortingParameters.None;", "_ = Reset();", 1)]
    [InlineData("await Task.FromResult(0); sortingParameters = SortingParameters.None;", "_ = Reset();", 1)]
    [InlineData("await Task.Yield(); sortingParameters = SortingParameters.None;", "_ = Reset();", 0)]
    [InlineData("var wait = gate.Task; await wait; sortingParameters = SortingParameters.None;", "_ = Reset();", 0)]
    [InlineData("await gate.Task; sortingParameters = SortingParameters.None;", "var pending = Reset(); await pending; sortingParameters = saved; await pending;", 0)]
    public async Task Analyze_WhenALocalFunctionSuspends_TracksTheSynchronousPrefix(string body, string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public async Task<PageQuery> Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var saved = sortingParameters;
                    var gate = new TaskCompletionSource<bool>();
                    async Task Reset() { {{body}} }
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Awaited local calls retain the returned paging member after suspension")]
    [InlineData("sortingParameters", 0)]
    [InlineData("SortingParameters.None", 1)]
    public async Task Analyze_WhenAwaitingALocalResult_TracksTheReturnedValue(string result, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public async Task<PageQuery> Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    async Task<SortingParameters> Read()
                    {
                        await Task.Yield();
                        return {{result}};
                    }
                    var sort = await Read();
                    return new PageQuery(paginationParameters, sort);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Multiple awaits reuse a completed task's result without repeating its writes")]
    [InlineData("sortingParameters", 0)]
    [InlineData("SortingParameters.None", 1)]
    public async Task Analyze_WhenAwaitingTheSameTaskTwice_KeepsItsResult(string value, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public async Task<PageQuery> Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    async Task<SortingParameters> Read()
                    {
                        await Task.Yield();
                        return {{value}};
                    }
                    var pending = Read();
                    _ = await pending;
                    sortingParameters = SortingParameters.None;
                    var sort = await pending;
                    return new PageQuery(paginationParameters, sort);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Awaiting a known completed task through an alias continues synchronously")]
    [InlineData("var ready = Task.CompletedTask;", 1)]
    [InlineData("var first = Task.CompletedTask; var ready = first;", 1)]
    [InlineData("var ready = Task.FromResult(42);", 1)]
    [InlineData("var ready = ValueTask.CompletedTask;", 1)]
    [InlineData("Task ready = Task.CompletedTask; ready = gate.Task;", 0)]
    [InlineData("Task ready = Task.CompletedTask; if (flag) ready = gate.Task;", 0)]
    [InlineData("Task ready = gate.Task; ready = Task.CompletedTask;", 1)]
    [InlineData("var holder = new Holder(); holder.Ready = Task.CompletedTask; var ready = gate.Task;", 0)]
    public async Task Analyze_WhenAwaitingAnAlias_TracksKnownCompletion(string declaration, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Holder { public Task Ready { get; set; } = Task.CompletedTask; }
            public class Mapper(bool flag)
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var gate = new TaskCompletionSource<bool>();
                    {{declaration}}
                    async Task Reset() { await ready; sortingParameters = SortingParameters.None; }
                    _ = Reset();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Nongeneric task adapters retain pending work only for recognized task types")]
    [InlineData("Task", "await Reset().ConfigureAwait(false);", 1)]
    [InlineData("ValueTask", "await Reset().ConfigureAwait(false);", 1)]
    [InlineData("ValueTask", "await Reset().AsTask().ConfigureAwait(false);", 1)]
    [InlineData("Task", "_ = Reset();", 0)]
    public async Task Analyze_WhenUsingAsyncAdapters_PreservesTheContinuation(string task, string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                private readonly TaskCompletionSource<bool> gate = new();
                private Task ConfigureAwait(bool enabled) => gate.Task;
                public async Task<PageQuery> Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    async {{task}} Reset()
                    {
                        await ConfigureAwait(false);
                        sortingParameters = SortingParameters.None;
                    }
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Blocking task reads resume pending work and reuse the completed value")]
    [InlineData("sortingParameters", "pending.Result", 0)]
    [InlineData("SortingParameters.None", "pending.Result", 1)]
    [InlineData("sortingParameters", "pending.GetAwaiter().GetResult()", 0)]
    [InlineData("sortingParameters", "await pending", 0)]
    public async Task Analyze_WhenReadingATaskResult_CompletesTheContinuationOnce(string result, string read, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public async Task<PageQuery> Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    async Task<SortingParameters> Read()
                    {
                        await Task.Yield();
                        return {{result}};
                    }
                    var pending = Read();
                    var first = {{read}};
                    sortingParameters = SortingParameters.None;
                    var second = pending.Result;
                    return new PageQuery(paginationParameters, second);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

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

    [Theory(DisplayName = "Awaiting alternatives merges returned values and captured effects from the same entry state")]
    [InlineData("Read(sortingParameters)", "Read(SortingParameters.None)", "result", 1)]
    [InlineData("Read(SortingParameters.None)", "Read(sortingParameters)", "result", 1)]
    [InlineData("Read(sortingParameters)", "Read(sortingParameters)", "result", 0)]
    [InlineData("Read(sortingParameters)", "Read(SortingParameters.None)", "sortingParameters", 1)]
    [InlineData("Read(SortingParameters.None)", "Read(sortingParameters)", "sortingParameters", 1)]
    public async Task Analyze_WhenATaskHasMultipleOrigins_MergesIndependentOutcomes(string left, string right, string sort, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper(bool flag)
            {
                public async Task<PageQuery> Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    async Task<SortingParameters> Read(SortingParameters value)
                    {
                        await Task.Yield();
                        sortingParameters = value;
                        return value;
                    }
                    var pending = flag ? {{left}} : {{right}};
                    var result = await pending;
                    return new PageQuery(paginationParameters, {{sort}});
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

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

    [Theory(DisplayName = "A timed wait can return while the local continuation remains pending")]
    [InlineData("pending.Wait(0);", 0)]
    [InlineData("pending.Wait(TimeSpan.Zero);", 0)]
    [InlineData("pending.Wait(0, default);", 0)]
    [InlineData("pending.Wait(0); gate.SetResult(true); pending.Wait();", 1)]
    [InlineData("gate.SetResult(true); pending.Wait(System.Threading.Timeout.Infinite);", 1)]
    [InlineData("gate.SetResult(true); pending.Wait(System.Threading.Timeout.InfiniteTimeSpan);", 1)]
    [InlineData("gate.SetResult(true); pending.Wait(System.Threading.CancellationToken.None);", 1)]
    public async Task Analyze_WhenWaitingWithATimeout_RetainsThePendingTask(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var gate = new TaskCompletionSource<bool>();
                    async Task Reset()
                    {
                        await gate.Task;
                        sortingParameters = SortingParameters.None;
                    }
                    var pending = Reset();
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

    [Theory(DisplayName = "Each asynchronous call through the same wrapper has its own continuation")]
    [InlineData("sortingParameters = await first;", 1)]
    [InlineData("sortingParameters = await second;", 0)]
    [InlineData("_ = await second; sortingParameters = await first;", 1)]
    [InlineData("_ = await first; sortingParameters = await second;", 0)]
    [InlineData("_ = await first; _ = await second; sortingParameters = await first;", 1)]
    public async Task Analyze_WhenResumingWrappedCalls_PreservesSeparateParameters(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public async Task<PageQuery> Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var gate = new TaskCompletionSource<bool>();
                    async Task<SortingParameters> Later(SortingParameters value)
                    {
                        await gate.Task;
                        return value;
                    }
                    Task<SortingParameters> Start(SortingParameters value) => Later(value);
                    var first = Start(SortingParameters.None);
                    var second = Start(sortingParameters);
                    gate.SetResult(true);
                    {{statement}}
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

    [Theory(DisplayName = "Awaiting scheduled work applies captured writes once before forwarding")]
    [InlineData("await Task.Run(() => { sortingParameters = SortingParameters.None; });", 1)]
    [InlineData("await Task.Run(() => sortingParameters = SortingParameters.None).ConfigureAwait(false);", 1)]
    [InlineData("var work = Task.Run(() => { sortingParameters = SortingParameters.None; }); await work;", 1)]
    [InlineData("var work = Task.Run(() => { sortingParameters = SortingParameters.None; }); await work; sortingParameters = input; await work;", 0)]
    [InlineData("sortingParameters = SortingParameters.None; await Task.Run(() => { sortingParameters = input; });", 0)]
    [InlineData("await Task.Run(async () => { await Task.Yield(); sortingParameters = SortingParameters.None; });", 1)]
    [InlineData("await Task.Run(() => { }, System.Threading.CancellationToken.None);", 0)]
    [InlineData("void Change() => sortingParameters = SortingParameters.None; await Task.Run(Change);", 1)]
    [InlineData("sortingParameters = await Task.Run(() => input);", 0)]
    [InlineData("sortingParameters = await Task.Run(() => SortingParameters.None);", 1)]
    [InlineData("await Task.WhenAll(Task.Run(() => { sortingParameters = SortingParameters.None; }));", 1)]
    [InlineData("await Task.Run(callback);", 0)]
    [InlineData("Action replace = () => sortingParameters = SortingParameters.None; await Task.Run(replace);", 1)]
    [InlineData("async Task Reset() { await Task.Yield(); sortingParameters = SortingParameters.None; } await Task.Run(() => Reset());", 1)]
    [InlineData("async Task Reset() { await Task.Yield(); sortingParameters = SortingParameters.None; } await Task.Run(Reset);", 1)]
    [InlineData("async Task Reset() { await Task.Yield(); sortingParameters = SortingParameters.None; } await Task.Run<Task>(() => Reset());", 0)]
    [InlineData("async Task<SortingParameters> Get() { await Task.Yield(); return input; } sortingParameters = await Task.Run(() => Get());", 0)]
    [InlineData("async Task<SortingParameters> Get() { await Task.Yield(); return SortingParameters.None; } sortingParameters = await Task.Run(() => Get());", 1)]
    [InlineData("async Task Reset() { await Task.Yield(); sortingParameters = SortingParameters.None; } var work = Task.Run(() => Reset()); await work; sortingParameters = input; await work;", 0)]
    [InlineData("Task work = null!; work = Task.Run(() => work); await work;", 0)]
    [InlineData("Func<SortingParameters> Capture(SortingParameters value) => () => value; var work = Capture(SortingParameters.None); _ = Capture(input); sortingParameters = await Task.Run(work);", 1)]
    [InlineData("Func<SortingParameters> Capture(SortingParameters value) => () => value; var work = Capture(input); _ = Capture(SortingParameters.None); sortingParameters = await Task.Run(work);", 0)]
    public async Task Analyze_WhenAwaitingTaskRun_AppliesCapturedWrites(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public async Task<PageQuery> Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, Action callback)
                {
                    var input = sortingParameters;
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Configured awaiters retain the pending task until GetResult")]
    [InlineData("Reset().ConfigureAwait(false).GetAwaiter().GetResult();", 1)]
    [InlineData("Change().ConfigureAwait(true).GetAwaiter().GetResult();", 1)]
    [InlineData("_ = ResetResult().ConfigureAwait(true).GetAwaiter().GetResult();", 1)]
    [InlineData("_ = ChangeResult().ConfigureAwait(false).GetAwaiter().GetResult();", 1)]
    [InlineData("_ = Reset().ConfigureAwait(false).GetAwaiter();", 0)]
    [InlineData("var task = Change().ConfigureAwait(false); var awaiter = task.GetAwaiter(); awaiter.GetResult();", 1)]
    [InlineData("sortingParameters = Task.FromResult(input).ConfigureAwait(false).GetAwaiter().GetResult();", 0)]
    public async Task Analyze_WhenSynchronouslyCompletingConfiguredAwaiters_ResumesCapturedEffects(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var input = sortingParameters;
                    async Task Reset() { await Task.Yield(); sortingParameters = SortingParameters.None; }
                    async ValueTask Change() { await Task.Yield(); sortingParameters = SortingParameters.None; }
                    async Task<int> ResetResult() { await Reset(); return 1; }
                    async ValueTask<int> ChangeResult() { await Change(); return 1; }
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Only runtime awaiters and tasks trigger synchronous completion")]
    [InlineData("sortingParameters = Helpers.GetResult(sortingParameters);", 0)]
    [InlineData("sortingParameters = Helpers.Wait(sortingParameters);", 0)]
    [InlineData("sortingParameters = Helpers.GetResult(SortingParameters.None);", 1)]
    [InlineData("sortingParameters = Helpers.Wait(SortingParameters.None);", 1)]
    [InlineData("sortingParameters = Task.FromResult(sortingParameters).GetAwaiter().GetResult();", 0)]
    [InlineData("sortingParameters = new ValueTask<SortingParameters>(sortingParameters).GetAwaiter().GetResult();", 0)]
    public async Task Analyze_WhenCallingOrdinaryWaitOrGetResult_PreservesForwardedValues(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public static class Helpers
            {
                public static SortingParameters GetResult(SortingParameters sortingParameters) => sortingParameters;
                public static SortingParameters Wait(SortingParameters sortingParameters) => sortingParameters;
            }
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
