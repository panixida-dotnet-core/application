namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Array mutations update tracked storage through aliases and ranges")]
    [InlineData("Array.Fill(values, SortingParameters.None);", 1)]
    [InlineData("Array.Fill(alias, SortingParameters.None, 1, 1);", 0)]
    [InlineData("Array.Fill(alias, SortingParameters.None, 0, 1);", 1)]
    [InlineData("Array.Fill(alias, SortingParameters.None, offset, 1);", 1)]
    [InlineData("Array.Fill(alias, SortingParameters.None, 0, count);", 1)]
    [InlineData("Array.Clear(alias);", 1)]
    [InlineData("Array.Clear(alias, 1, 1);", 0)]
    [InlineData("Array.Clear(alias, 0, 1);", 1)]
    [InlineData("Array.Clear(alias); Array.Fill(values, sortingParameters);", 0)]
    [InlineData("Array.Reverse(alias);", 1)]
    [InlineData("Array.Reverse(alias, 0, 1);", 0)]
    [InlineData("Array.Copy(alias, 1, values, 0, 1);", 1)]
    [InlineData("Array.Copy(new[] { SortingParameters.None }, alias, 1);", 1)]
    [InlineData("Array.Copy(values, 0, values, 1, 1);", 0)]
    [InlineData("Array.Copy(values, offset, alias, 0, 1);", 1)]
    [InlineData("Array.Copy(values, 0, alias, offset, 1);", 1)]
    public async Task Analyze_WhenCallingArrayMutators_UpdatesElementOrigins(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int offset, int count)
                {
                    var values = new[] { sortingParameters, SortingParameters.None };
                    var alias = values;
                    {{statement}}
                    return new PageQuery(paginationParameters, values[0]);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Indexed writes retain possible earlier and later positions after filtering")]
    [InlineData("var a = items.ToArray(); a[1] = input; sortingParameters = a[0];", 1)]
    [InlineData("var a = items.ToList(); a[1] = input; sortingParameters = a[0];", 1)]
    [InlineData("var a = items.ToArray(); a[1] = input; sortingParameters = a[1];", 0)]
    [InlineData("var a = items.ToArray(); a[0] = input; sortingParameters = a[1];", 1)]
    [InlineData("var a = items.ToList(); a[1] = input; sortingParameters = a.Last();", 0)]
    [InlineData("var a = items.ToList(); a[2] = input; sortingParameters = a[1];", 1)]
    [InlineData("var a = items.ToList(); a[0] = input; sortingParameters = a[0];", 0)]
    [InlineData("var a = items.ToArray(); a[4] = input; sortingParameters = a[0];", 1)]
    [InlineData("var a = items.ToArray(); Array.Fill(a, input, 1, 1); sortingParameters = a[0];", 1)]
    public async Task Analyze_WhenAssigningAfterAFilter_PreservesOptionalPositions(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var input = sortingParameters;
                    var items = new[] { input }.Where(_ => flag).Concat(new[] { SortingParameters.None, input });
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Reversing an array retains optional positions after filtering")]
    [InlineData("Array.Reverse(values); sortingParameters = values[0];", 1)]
    [InlineData("Array.Reverse(values); sortingParameters = values.Last();", 1)]
    [InlineData("var alias = values; Array.Reverse(alias); sortingParameters = values[0];", 1)]
    [InlineData("var alias = flag ? values : new[] { input }; Array.Reverse(alias); sortingParameters = values[0];", 1)]
    [InlineData("var good = new[] { input }.Concat(new[] { input }.Where(_ => flag)).ToArray(); Array.Reverse(good); sortingParameters = good[0];", 0)]
    [InlineData("var a = new[] { input }.Where(_ => flag).Append(other).Append(input).ToArray(); Array.Reverse(a); sortingParameters = a[0];", 0)]
    [InlineData("var a = new[] { input }.Where(_ => flag).Append(other).Append(input).ToArray(); Array.Reverse(a, 0, 2); sortingParameters = a[0];", 1)]
    [InlineData("var a = new[] { input }.Where(_ => flag).Append(other).ToArray(); Array.Copy(a, values, 1); sortingParameters = values[0];", 1)]
    public async Task Analyze_WhenReversingFilteredArrays_PreservesPossibleFirstAndLastValues(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var input = sortingParameters;
                    var other = SortingParameters.None;
                    var values = new[] { other }.Concat(new[] { input }.Where(_ => flag)).ToArray();
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
