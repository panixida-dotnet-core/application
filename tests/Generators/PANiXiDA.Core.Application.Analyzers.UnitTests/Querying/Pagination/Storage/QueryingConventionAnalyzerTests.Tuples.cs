namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Merged tuples preserve known values and reject any alternative replacement")]
    [InlineData("second.SortingParameters", 0)]
    [InlineData("SortingParameters.None", 1)]
    public async Task Analyze_WhenCombiningTupleAlternatives_MergesEachSlot(string alternative, int count)
    {
        var diagnostics = await AnalyzeAsync(MutableSource + $$"""
            public class Mapper(bool flag)
            {
                public PageQuery Map(Mutable first, Mutable second)
                {
                    var values = (first, first.SortingParameters);
                    if (flag) values = (second, {{alternative}});
                    return new PageQuery(values.Item1.PaginationParameters, values.Item2);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "A tuple preserves the identity of the restored query even when another element changes")]
    [InlineData("", "values.Item1", 0)]
    [InlineData("values.Item2 = 42;", "values.Item1", 0)]
    [InlineData("var copy = values;", "copy.Item1", 0)]
    [InlineData("var other = (test ? first : second, 0);", "other.Item1", 1)]
    [InlineData("values.Item1.SortingParameters = SortingParameters.None;", "values.Item1", 1)]
    [InlineData("", "first", 1)]
    public async Task Analyze_WhenRestoringATupleMember_RemembersTheSelectedReceiver(string statement, string target, int count)
    {
        var diagnostics = await AnalyzeAsync(MutableSource + $$"""
            public class Mapper(bool flag, bool test)
            {
                public PageQuery Map(Mutable first, Mutable second)
                {
                    var saved = first.SortingParameters;
                    first.SortingParameters = SortingParameters.None;
                    var values = (flag ? first : second, 0);
                    values.Item1.SortingParameters = saved;
                    {{statement}}
                    return new PageQuery(first.PaginationParameters, {{target}}.SortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Deconstruction reads all original values before assigning tuple elements")]
    [InlineData("(paginationParameters, sortingParameters) = (paginationParameters, sortingParameters.WithDefault(SortingParameters.None));", 0)]
    [InlineData("(paginationParameters, sortingParameters) = (new PaginationParameters(1, 5), sortingParameters);", 1)]
    [InlineData("(var page, var sort) = (paginationParameters, sortingParameters); (paginationParameters, sortingParameters) = (page, sort);", 0)]
    [InlineData("var other = SortingParameters.None; (other, sortingParameters) = (sortingParameters, other);", 1)]
    [InlineData("var values = (new PaginationParameters(1, 5), SortingParameters.None); (paginationParameters, sortingParameters) = values;", 2)]
    [InlineData("var values = (paginationParameters, sortingParameters); (paginationParameters, sortingParameters) = values;", 0)]
    [InlineData("var values = (page: paginationParameters, sort: sortingParameters); values.sort = SortingParameters.None; paginationParameters = values.page; sortingParameters = values.sort;", 1)]
    [InlineData("var values = (paginationParameters, sortingParameters); var copy = values; copy.Item1 = new(2, 5); (paginationParameters, sortingParameters) = values;", 0)]
    [InlineData("var values = default((PaginationParameters, SortingParameters)); values.Item2 = sortingParameters; (paginationParameters, sortingParameters) = values;", 1)]
    [InlineData("var values = (new PageQuery(paginationParameters, sortingParameters), 3); sortingParameters = values.Item1.SortingParameters;", 0)]
    public async Task Analyze_WhenAssigningTuples_ChecksEachElement(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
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

    [Theory(DisplayName = "Recursive tuple storage reaches a fixed point during loop analysis")]
    [InlineData("for (var i = 0; i < 3; i++) value = (value, i);", 0)]
    [InlineData("for (var i = 0; i < 3; i++) { value = (value, i); sortingParameters = SortingParameters.None; }", 1)]
    [InlineData("while (flag) value = (value, value);", 0)]
    [InlineData("var pair = (value, 0); for (var i = 0; i < 3; i++) pair.Item1 = pair;", 0)]
    [InlineData("var pair = (value, sortingParameters); while (flag) pair.Item1 = pair; sortingParameters = pair.Item2;", 0)]
    public async Task Analyze_WhenBoxingNestedTuplesInALoop_ConvergesWithoutLosingOtherInputs(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    object value = sortingParameters;
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
