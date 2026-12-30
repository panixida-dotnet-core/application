namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Awaiting a conditional task preserves both completed and pending effects")]
    [InlineData("_ = await (flag ? RestoreAsync() : Task.FromResult(input));", 1)]
    [InlineData("_ = await (flag ? Task.FromResult(input) : RestoreAsync());", 1)]
    [InlineData("var task = flag ? RestoreAsync() : Task.FromResult(input); _ = await task;", 1)]
    [InlineData("var task = flag ? Task.FromResult(input) : RestoreAsync(); _ = await task;", 1)]
    [InlineData("sortingParameters = await (flag ? RestoreAsync() : Task.FromResult(input));", 0)]
    [InlineData("_ = await RestoreAsync();", 0)]
    [InlineData("_ = await (flag ? RestoreAsync() : RestoreAsync());", 0)]
    public async Task Analyze_WhenJoiningPendingAndCompletedTasks_MergesCapturedWrites(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public async Task<PageQuery> Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var input = sortingParameters;
                    async Task<SortingParameters> RestoreAsync()
                    {
                        await Task.Yield();
                        sortingParameters = input;
                        return input;
                    }
                    sortingParameters = SortingParameters.None;
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
