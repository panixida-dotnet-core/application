namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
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
