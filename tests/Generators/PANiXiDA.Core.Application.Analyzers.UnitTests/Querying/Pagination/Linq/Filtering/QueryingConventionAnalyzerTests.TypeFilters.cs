namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Type filters reject incompatible elements before selecting a paging value")]
    [InlineData("sortingParameters = values.OfType<SortingParameters>().First();", 0)]
    [InlineData("sortingParameters = new object[] { \"ignored\", SortingParameters.None, sortingParameters }.OfType<SortingParameters>().First();", 1)]
    [InlineData("sortingParameters = (SortingParameters)values.Skip(2).OfType<object>().First();", 0)]
    [InlineData("_ = values.OfType<IComparable>().ToList();", 0)]
    [InlineData("_ = values.Select(selector).OfType<string>().ToList();", 0)]
    [InlineData("_ = new object[] { new object() }.OfType<string>().ToList();", 0)]
    [InlineData("_ = new object[] { (long)1 }.OfType<long>().Select(x => sortingParameters = SortingParameters.None).ToArray();", 1)]
    [InlineData("_ = new object[] { (long)1 }.OfType<int>().Select(x => sortingParameters = SortingParameters.None).ToArray();", 0)]
    [InlineData("_ = new object[] { (long)new Number() }.OfType<long>().Select(x => sortingParameters = SortingParameters.None).ToArray();", 1)]
    [InlineData("_ = new object[] { (long)new Number() }.OfType<Number>().Select(x => sortingParameters = SortingParameters.None).ToArray();", 0)]
    [InlineData("_ = new object[] { (object)(string)\"abc\" }.OfType<string>().Select(x => sortingParameters = SortingParameters.None).ToArray();", 1)]
    public async Task Analyze_WhenFilteringByType_SelectsOnlyCompatibleValues(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public readonly struct Number
            {
                public static implicit operator long(Number value) => 1;
            }

            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, Func<object, object> selector)
                {
                    var values = new object[] { null!, "ignored", sortingParameters };
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "OfType accepts boxed values and compatible base types without promoting numbers")]
    [InlineData("new[] { 1 }.OfType<ValueType>()", 1)]
    [InlineData("new object[] { 1 }.OfType<IComparable>()", 1)]
    [InlineData("new[] { 1 }.OfType<long>()", 0)]
    [InlineData("new[] { 1 }.OfType<int?>()", 1)]
    [InlineData("new[] { \"text\" }.OfType<object>()", 1)]
    [InlineData("new[] { DayOfWeek.Friday }.OfType<Enum>()", 1)]
    [InlineData("new[] { new System.IO.MemoryStream() }.OfType<System.IO.Stream>()", 1)]
    [InlineData("new[] { value }.OfType<int>()", 1)]
    [InlineData("new[] { value }.OfType<int?>()", 1)]
    [InlineData("new[] { value }.OfType<IComparable>()", 1)]
    [InlineData("new[] { value }.OfType<long>()", 0)]
    [InlineData("new[] { value }.OfType<string>()", 0)]
    [InlineData("new int?[] { null }.OfType<int>()", 0)]
    [InlineData("new[] { new[] { 1 } }.OfType<int[]>()", 1)]
    [InlineData("new[] { new[] { 1 } }.OfType<int>()", 0)]
    [InlineData("new[] { array }.OfType<string[]>()", 1)]
    [InlineData("new[] { array }.OfType<int[]>()", 0)]
    [InlineData("new[] { array }.OfType<object[]>()", 1)]
    [InlineData("new[] { array }.OfType<System.Collections.Generic.IEnumerable<string>>()", 1)]
    public async Task Analyze_WhenFilteringByType_UsesRuntimeCompatibility(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    int? value = 1;
                    object[] array = new string[0];
                    {{statement}}.Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "OfType ignores null elements even if the declared reference type matches")]
    [InlineData("new[] { value }.OfType<string>()", 1)]
    [InlineData("new[] { value }.OfType<object>()", 1)]
    [InlineData("new[] { \"text\" }.OfType<string>()", 0)]
    [InlineData("new[] { new object() }.OfType<object>()", 0)]
    [InlineData("new[] { new int[0] }.OfType<int[]>()", 0)]
    [InlineData("new[] { 1 }.OfType<int>()", 0)]
    [InlineData("new[] { value, \"text\" }.OfType<string>()", 0)]
    public async Task Analyze_WhenFilteringAReferenceType_PreservesSkippedNullElements(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, string? value)
                {
                    var saved = sortingParameters;
                    sortingParameters = SortingParameters.None;
                    {{statement}}.Select(_ => { sortingParameters = saved; return 0; }).ToArray();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
