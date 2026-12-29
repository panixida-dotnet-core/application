namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "A forwarding closure sees changes made by an intermediate function")]
    [InlineData("sortingParameters = SortingParameters.None; return Build();", 1)]
    [InlineData("var saved = sortingParameters; sortingParameters = SortingParameters.None; sortingParameters = saved; return Build();", 0)]
    [InlineData("Func<PageQuery> invoke = Build; sortingParameters = SortingParameters.None; return invoke();", 1)]
    public async Task Analyze_WhenAClosureCallsAnother_UsesTheIndirectCallState(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    PageQuery Build() => new(paginationParameters, sortingParameters);
                    PageQuery Run() { {{statement}} }
                    return Run();
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Each local call binds its own arguments before collecting input origins")]
    [InlineData("sortingParameters", 0)]
    [InlineData("SortingParameters.None", 1)]
    public async Task Analyze_WhenRepeatingLocalCalls_RebindsInputs(string value, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    PageQuery Build(SortingParameters sort)
                    {
                        var result = new PageQuery(paginationParameters, sort);
                        sort = SortingParameters.None;
                        return result;
                    }
                    _ = Build(sortingParameters);
                    return Build({{value}});
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Each delegate returned by a local factory retains its own captured variables")]
    [InlineData("sortingParameters", "SortingParameters.None", "", "first()", 0)]
    [InlineData("sortingParameters", "SortingParameters.None", "Func<SortingParameters> Relay(Func<SortingParameters> callback) => callback;", "Relay(first)()", 0)]
    [InlineData("SortingParameters.None", "sortingParameters", "Func<SortingParameters> Relay(Func<SortingParameters> callback) => callback;", "Relay(first)()", 1)]
    [InlineData("SortingParameters.None", "sortingParameters", "", "first()", 1)]
    [InlineData("sortingParameters", "SortingParameters.None", "_ = first();", "second()", 1)]
    [InlineData("sortingParameters", "sortingParameters", "_ = first();", "first()", 1)]
    [InlineData("sortingParameters", "sortingParameters", "_ = first();", "second()", 0)]
    [InlineData("sortingParameters", "SortingParameters.None", "Func<SortingParameters> both = first + second; both -= second;", "both()", 0)]
    public async Task Analyze_WhenFactoriesReturnClosures_SeparatesTheirStorage(string initial, string other, string statement, string sort, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    Func<SortingParameters> Capture(SortingParameters value) => () =>
                    {
                        var original = value;
                        value = SortingParameters.None;
                        return original;
                    };
                    var first = Capture({{initial}});
                    var second = Capture({{other}});
                    {{statement}}
                    return new PageQuery(paginationParameters, {{sort}});
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Disposing a suspended iterator unwinds only pending finally blocks")]
    [InlineData("var iterator = Reset().GetEnumerator(); iterator.Dispose();", 0)]
    [InlineData("var iterator = Reset().GetEnumerator(); iterator.MoveNext(); iterator.Dispose();", 1)]
    [InlineData("var iterator = Reset().GetEnumerator(); iterator.MoveNext(); iterator.Dispose(); sortingParameters = saved; iterator.Dispose();", 0)]
    [InlineData("using (var iterator = Reset().GetEnumerator()) { iterator.MoveNext(); }", 1)]
    [InlineData("foreach (var item in Reset()) { break; }", 1)]
    public async Task Analyze_WhenAnIteratorIsDisposed_AppliesPendingFinalizers(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var saved = sortingParameters;
                    System.Collections.Generic.IEnumerable<int> Reset()
                    {
                        try
                        {
                            yield return 0;
                            paginationParameters = new(2, 10);
                        }
                        finally
                        {
                            sortingParameters = SortingParameters.None;
                        }
                    }
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
