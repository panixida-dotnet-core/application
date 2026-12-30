namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Iterator creation defers captured writes until enumeration")]
    [InlineData("var values = Enumerable.Range(1, 3); var iterator = values.GetEnumerator(); iterator.MoveNext();", 0)]
    [InlineData("var pending = Reset();", 0)]
    [InlineData("_ = Reset().Take(0).ToArray();", 0)]
    [InlineData("_ = Reset().Take(-1).ToList();", 0)]
    [InlineData("_ = Reset().Take(1).ToList();", 1)]
    [InlineData("_ = Reset().ToHashSet();", 1)]
    [InlineData("_ = Reset().AsEnumerable().First();", 1)]
    [InlineData("var pending = Reset(); var iterator = pending.GetEnumerator();", 0)]
    [InlineData("var iterator = Reset().GetEnumerator(); iterator.MoveNext();", 1)]
    [InlineData("var pending = Reset(); foreach (var value in pending) { }", 1)]
    [InlineData("var pending = Reset(); _ = pending.ToArray();", 1)]
    [InlineData("_ = Enumerable.Empty<int>().Concat(Reset()).ToArray();", 1)]
    [InlineData("_ = Reset().Concat(Enumerable.Empty<int>()).ToArray();", 1)]
    [InlineData("_ = Reset().Any();", 1)]
    [InlineData("_ = Reset().First();", 1)]
    [InlineData("_ = Reset().Select(value => value).ToArray();", 1)]
    [InlineData("var pending = Reset().Where(value => value > 0).OrderBy(value => value); _ = pending.ToList();", 1)]
    [InlineData("var pending = Reset().Select(value => value); foreach (var item in pending) { }", 1)]
    [InlineData("var other = Enumerable.Range(0, 3).Select(value => value); _ = other.ToArray();", 0)]
    [InlineData("_ = Enumerable.Repeat<IProducts>(null!, 1).First();", 0)]
    [InlineData("var pending = Reset(); _ = pending.Select(value => value);", 0)]
    [InlineData("var pending = Reset(); _ = ToList(pending);", 0)]
    [InlineData("void Execute() { System.Collections.Generic.IEnumerable<int> Nested() { yield break; } sortingParameters = SortingParameters.None; } Execute();", 1)]
    public async Task Analyze_WhenCreatingAnIterator_SeparatesEnumeration(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                static object ToList(object value) => value;
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerable<int> Reset()
                    {
                        sortingParameters = SortingParameters.None;
                        yield return 0;
                    }
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Each advance suspends at the next yield and preserves iterator locals")]
    [InlineData("iterator.MoveNext();", 1)]
    [InlineData("iterator.MoveNext(); iterator.MoveNext();", 0)]
    [InlineData("iterator.MoveNext(); iterator.MoveNext(); iterator.MoveNext();", 1)]
    [InlineData("iterator.MoveNext(); iterator.MoveNext(); iterator.MoveNext(); sortingParameters = saved; iterator.MoveNext();", 0)]
    [InlineData("iterator.MoveNext(); var alias = iterator; alias.MoveNext();", 0)]
    [InlineData("iterator.MoveNext(); var second = pending.GetEnumerator(); second.MoveNext();", 1)]
    [InlineData("iterator.MoveNext(); var second = pending.GetEnumerator(); second.MoveNext(); iterator.MoveNext();", 0)]
    [InlineData("iterator.MoveNext(); if (flag) iterator.MoveNext();", 1)]
    [InlineData("var selected = flag ? iterator : Reset().GetEnumerator(); selected.MoveNext();", 1)]
    [InlineData("if (flag) iterator = Reset().GetEnumerator(); iterator.MoveNext();", 1)]
    [InlineData("if (!flag) { iterator.MoveNext(); } else { iterator.MoveNext(); iterator.MoveNext(); } iterator.MoveNext();", 1)]
    public async Task Analyze_WhenAdvancingAnIterator_ResumesAfterEachYield(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var saved = sortingParameters;
                    System.Collections.Generic.IEnumerable<int> Reset()
                    {
                        var original = sortingParameters;
                        sortingParameters = SortingParameters.None;
                        yield return 0;
                        sortingParameters = original;
                        yield return 1;
                        sortingParameters = SortingParameters.None;
                    }
                    var pending = Reset();
                    var iterator = pending.GetEnumerator();
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Iterator arguments retain their creation values while captured variables remain live")]
    [InlineData("sortingParameters", "original", "_ = pending.ToArray();", 0)]
    [InlineData("sortingParameters", "original", "pending.GetEnumerator().MoveNext();", 0)]
    [InlineData("sortingParameters", "sortingParameters", "_ = pending.ToList();", 1)]
    [InlineData("SortingParameters.None", "original", "sortingParameters = saved; _ = pending.ToArray();", 1)]
    [InlineData("sortingParameters", "original", "var other = Restore(SortingParameters.None); _ = other.ToArray(); _ = pending.ToArray();", 0)]
    public async Task Analyze_WhenEnumeratingAfterAssignment_SnapshotsArguments(string argument, string result, string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var saved = sortingParameters;
                    System.Collections.Generic.IEnumerable<int> Restore(SortingParameters original)
                    {
                        sortingParameters = {{result}};
                        yield return 0;
                    }
                    var pending = Restore({{argument}});
                    sortingParameters = SortingParameters.None;
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
