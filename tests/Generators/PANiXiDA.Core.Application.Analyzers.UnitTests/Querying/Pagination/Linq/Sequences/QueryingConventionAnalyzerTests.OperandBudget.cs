namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Long concatenations bound independent alternatives while retaining possible replacements")]
    [InlineData("_ = sequence.ToArray();", 0)]
    [InlineData("_ = sequence.Select(value => sortingParameters = SortingParameters.None).ToList();", 1)]
    [InlineData("sortingParameters = sequence.Append(input).Last();", 0)]
    [InlineData("sortingParameters = sequence.Append(SortingParameters.None).Last();", 1)]
    [InlineData("sortingParameters = sequence.Append(input).First();", 1)]
    [InlineData("sortingParameters = sequence.Prepend(input).First();", 0)]
    [InlineData("sortingParameters = SortingParameters.None; _ = sequence.Select(value => sortingParameters = input).ToArray();", 1)]
    public async Task Analyze_WhenConcatenatingExternalSources_SummarizesOptionalOperands(string statement, int count)
    {
        const int sourceCount = 20;
        var parameters = Enumerable.Range(0, sourceCount).Select(index => $"source{index}").ToArray();
        var declarations = string.Join(", ", parameters.Select(name => $"System.Collections.Generic.IEnumerable<SortingParameters> {name}"));
        var expression = parameters[0] + string.Concat(parameters.Skip(1).Select(name => $".Concat({name})"));
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, {{declarations}})
                {
                    var input = sortingParameters;
                    var sequence = {{expression}};
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
