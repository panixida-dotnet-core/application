namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Async functions apply synchronous writes before suspension and continue at await")]
    [InlineData("await gate.Task; sortingParameters = SortingParameters.None;", "_ = Reset();", 0)]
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
}
