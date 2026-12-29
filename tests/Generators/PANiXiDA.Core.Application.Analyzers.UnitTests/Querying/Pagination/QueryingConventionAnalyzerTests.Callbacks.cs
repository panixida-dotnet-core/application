namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Multicast delegates execute in order and remove the last matching invocation list")]
    [InlineData("callback += () => sortingParameters = SortingParameters.None; callback();", 1)]
    [InlineData("callback += Reset; callback -= Reset; callback();", 0)]
    [InlineData("callback += Reset; callback += Restore; callback();", 0)]
    [InlineData("callback += Restore; callback += Reset; callback();", 1)]
    [InlineData("callback += Reset; callback += Reset; callback -= Reset; callback();", 1)]
    [InlineData("callback += Reset; callback += Restore; callback += Reset; callback -= Reset; callback();", 0)]
    [InlineData("callback += Reset; callback -= Restore; callback();", 1)]
    [InlineData("callback += Reset; callback -= callback; callback?.Invoke();", 0)]
    [InlineData("callback = callback + Reset; callback();", 1)]
    [InlineData("callback = callback + Reset; callback = callback - Reset; callback();", 0)]
    [InlineData("Action pair = (Action)Restore + Reset; callback += pair; callback -= pair; callback();", 0)]
    [InlineData("callback = null; callback += Reset; callback();", 1)]
    [InlineData("callback = null; callback -= Reset; callback?.Invoke();", 0)]
    [InlineData("callback += Reset; callback += unknown; callback();", 1)]
    [InlineData("for (int i = 0; i < 3; i++) callback += Reset; callback();", 1)]
    public async Task Analyze_WhenCombiningDelegates_TracksTheInvocationList(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, Action unknown)
                {
                    var original = sortingParameters;
                    void Reset() => sortingParameters = SortingParameters.None;
                    void Restore() => sortingParameters = original;
                    Action callback = () => { };
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Iterator creation defers captured writes until enumeration")]
    [InlineData("var values = Enumerable.Range(1, 3); var iterator = values.GetEnumerator(); iterator.MoveNext();", 0)]
    [InlineData("var pending = Reset();", 0)]
    [InlineData("var pending = Reset(); var iterator = pending.GetEnumerator();", 0)]
    [InlineData("var iterator = Reset().GetEnumerator(); iterator.MoveNext();", 1)]
    [InlineData("var pending = Reset(); foreach (var value in pending) { }", 1)]
    [InlineData("var pending = Reset(); _ = pending.ToArray();", 1)]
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
}
