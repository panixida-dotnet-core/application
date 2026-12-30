namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Removing the first delegate detaches the old prefix from every survivor")]
    [InlineData("Action callback = (Action)Reset + Keep; callback -= Reset;", 0)]
    [InlineData("Action callback = (Action)Keep + Reset; callback -= Keep;", 1)]
    [InlineData("Action callback = (Action)Reset + Keep + Keep; callback -= Reset;", 0)]
    [InlineData("Action callback = (Action)Reset + Keep + Keep; callback -= (Action)Reset + Keep;", 0)]
    [InlineData("Action callback = (Action)Reset + Keep + Reset; callback -= Reset;", 1)]
    [InlineData("Action callback = (Action)Keep + Reset + Keep; callback -= Reset;", 0)]
    public async Task Analyze_WhenRemovingInvocationPrefixes_ExecutesOnlyTheSurvivors(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    void Reset() => sortingParameters = SortingParameters.None;
                    void Keep() { }
                    {{statement}}
                    callback!();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
