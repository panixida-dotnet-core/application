namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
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
}
