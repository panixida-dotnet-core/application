namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Alternatives merge independent effects and selected values")]
    [InlineData("var values = flag ? new[] { sortingParameters } : new[] { SortingParameters.None }; sortingParameters = values.Last();", 1)]
    [InlineData("var values = flag ? new[] { SortingParameters.None } : new[] { sortingParameters }; sortingParameters = values.First();", 1)]
    [InlineData("var values = flag ? Source() : Changed(); _ = values.First();", 1)]
    [InlineData("var values = flag ? Changed() : Source(); sortingParameters = values.Last();", 1)]
    [InlineData("var values = flag ? Source() : new[] { sortingParameters }; sortingParameters = values.First();", 0)]
    [InlineData("var values = flag ? Source() : Changed(); sortingParameters = values.Concat(Source()).First();", 1)]
    [InlineData("var values = flag ? Source() : Changed(); sortingParameters = Source().Concat(values).First();", 0)]
    [InlineData("sortingParameters = Source().Select(v => { if (flag) return v; return sortingParameters; }).First();", 0)]
    [InlineData("sortingParameters = Source().Select(v => { if (flag) return v; return SortingParameters.None; }).First();", 1)]
    public async Task Analyze_WhenChoosingASequence_CombinesOnlyExplicitConcatenations(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    System.Collections.Generic.IEnumerable<SortingParameters> Source()
                    {
                        yield return sortingParameters;
                    }
                    System.Collections.Generic.IEnumerable<SortingParameters> Changed()
                    {
                        sortingParameters = SortingParameters.None;
                        yield return sortingParameters;
                    }
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Scalar additions respect sequence order and evaluation time")]
    [InlineData("sortingParameters = values.Prepend(SortingParameters.None).First();", 1)]
    [InlineData("sortingParameters = values.Prepend(SortingParameters.None).Last();", 0)]
    [InlineData("sortingParameters = values.Append(SortingParameters.None).Last();", 1)]
    [InlineData("sortingParameters = values.Append(SortingParameters.None).First();", 0)]
    [InlineData("sortingParameters = values.Append(SortingParameters.None).Reverse().First();", 1)]
    [InlineData("sortingParameters = values.Prepend(SortingParameters.None).Skip(1).First();", 0)]
    [InlineData("var pending = values.Append(sortingParameters); sortingParameters = SortingParameters.None; sortingParameters = pending.Last();", 0)]
    [InlineData("sortingParameters = Enumerable.Empty<SortingParameters>().Prepend(sortingParameters).Single();", 0)]
    public async Task Analyze_WhenAddingAnElement_UsesItsOriginalValue(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var values = new[] { sortingParameters };
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Duplicate removal and unresolved predicates preserve possible later effects")]
    [InlineData("_ = Values().Distinct().Skip(1).First();", 1)]
    [InlineData("_ = Values().Skip(1).First();", 0)]
    [InlineData("_ = Values().Distinct().Take(1).ToList();", 0)]
    [InlineData("var e = Values().Distinct().GetEnumerator(); e.MoveNext(); e.MoveNext();", 1)]
    [InlineData("_ = new[] { sortingParameters, sortingParameters }.Distinct().ToArray();", 0)]
    [InlineData("_ = Values().Select(predicate).Distinct().ToArray();", 1)]
    [InlineData("_ = Values().First(predicate);", 1)]
    [InlineData("_ = Values().Where(predicate).First();", 1)]
    [InlineData("_ = Values().Any(predicate);", 1)]
    [InlineData("_ = Values().First();", 0)]
    public async Task Analyze_WhenFilteringRepeatedValues_TracksDistinctInputsAndUnknownCallbacks(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, Func<int, bool> predicate)
                {
                    System.Collections.Generic.IEnumerable<int> Values()
                    {
                        yield return 0;
                        yield return 0;
                        sortingParameters = SortingParameters.None;
                        yield return 1;
                    }
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Alternative callbacks have independent effects and return origins")]
    [InlineData("Func<SortingParameters, SortingParameters> select = flag ? v => v : v => SortingParameters.None; sortingParameters = values.Select(select).First();", 1)]
    [InlineData("Func<SortingParameters, SortingParameters> select = flag ? v => SortingParameters.None : v => v; sortingParameters = values.Select(select).First();", 1)]
    [InlineData("Func<SortingParameters, SortingParameters> select = flag ? v => v : v => saved; sortingParameters = values.Select(select).First();", 0)]
    [InlineData("Func<SortingParameters, bool> p = flag ? v => { sortingParameters = SortingParameters.None; return true; } : v => { sortingParameters = saved; return true; }; _ = values.Any(p);", 1)]
    [InlineData("Func<SortingParameters, bool> p = flag ? v => true : v => false; p += v => { sortingParameters = SortingParameters.None; return true; }; _ = values.Any(p);", 1)]
    public async Task Analyze_WhenChoosingADelegate_MergesBranchesAfterInvocation(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var values = new[] { sortingParameters };
                    var saved = sortingParameters;
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Nonlocal helper selectors follow call forwarding and unknown keys merge possible origins")]
    [InlineData("new[] { sortingParameters }.Select(Normalize).First()", 0)]
    [InlineData("new[] { SortingParameters.None }.Select(Normalize).First()", 1)]
    [InlineData("values.OrderBy(value => value == SortingParameters.None ? 0 : 1).First()", 1)]
    [InlineData("values.OrderBy(value => value == SortingParameters.None ? 0 : 1).ThenBy(value => 0).First()", 1)]
    [InlineData("values.OrderBy(value => 0).ThenBy(value => value == SortingParameters.None ? 0 : 1).First()", 1)]
    [InlineData("values.OrderBy(value => (string?)null).First()", 0)]
    [InlineData("new[] { sortingParameters, sortingParameters }.OrderBy(value => Marker(value)).First()", 0)]
    public async Task Analyze_WhenSelectingByAnUnknownOrder_PreservesEveryCandidate(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                private static SortingParameters Normalize(SortingParameters sortingParameters) => sortingParameters;
                private static int Marker(SortingParameters sortingParameters) => sortingParameters.GetHashCode();
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var values = new[] { sortingParameters, SortingParameters.None };
                    var result = {{statement}};
                    return new PageQuery(paginationParameters, result);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Spreads and range additions merge alternatives before publishing contents")]
    [InlineData("SortingParameters[] copy = [.. selection]; sortingParameters = copy.Last();", 1)]
    [InlineData("SortingParameters[] copy = [.. (flag ? Other() : Input())]; sortingParameters = copy.Last();", 1)]
    [InlineData("SortingParameters[] copy = [.. (flag ? Change() : Input())];", 1)]
    [InlineData("SortingParameters[] copy = [.. (flag ? new[] { sortingParameters } : Other())]; sortingParameters = copy.Last();", 1)]
    [InlineData("var copy = new System.Collections.Generic.List<SortingParameters>(selection); sortingParameters = copy.First();", 1)]
    [InlineData("var copy = new System.Collections.Generic.List<SortingParameters>(); copy.AddRange(selection); sortingParameters = copy.Last();", 1)]
    [InlineData("SortingParameters[] copy = [.. Input().Concat(Other())]; sortingParameters = copy.First();", 0)]
    [InlineData("SortingParameters[] copy = [.. Input().Concat(Other())]; sortingParameters = copy.Last();", 1)]
    public async Task Analyze_WhenExpandingAnAlternative_ExecutesOnlyOneOriginPerBranch(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    System.Collections.Generic.IEnumerable<SortingParameters> Input() { yield return sortingParameters; }
                    System.Collections.Generic.IEnumerable<SortingParameters> Other() { yield return SortingParameters.None; }
                    System.Collections.Generic.IEnumerable<SortingParameters> Change() { sortingParameters = SortingParameters.None; yield return sortingParameters; }
                    var selection = flag ? Input() : Other();
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "An unresolved last predicate keeps all potentially selected elements")]
    [InlineData("values.Last(value => value == SortingParameters.None)", 1)]
    [InlineData("values.Last(predicate)", 1)]
    [InlineData("values.LastOrDefault(predicate, sortingParameters)", 1)]
    [InlineData("values.Last(value => true)", 0)]
    [InlineData("values.Last()", 0)]
    [InlineData("new[] { sortingParameters, sortingParameters }.Last(predicate)", 0)]
    [InlineData("new[] { sortingParameters }.LastOrDefault(predicate, SortingParameters.None)", 1)]
    public async Task Analyze_WhenTakingTheLastMatch_PreservesEarlierCandidates(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, Func<SortingParameters, bool> predicate)
                {
                    var values = new[] { SortingParameters.None, sortingParameters };
                    sortingParameters = {{statement}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Unknown concatenation operands may contribute elements to either end")]
    [InlineData("known.Concat(external).Last()", 1)]
    [InlineData("known.Concat(external).First()", 0)]
    [InlineData("external.Concat(known).First()", 1)]
    [InlineData("external.Concat(known).Last()", 0)]
    [InlineData("known.Concat(external.Take(0)).Last()", 0)]
    [InlineData("known.Concat(external.Take(count)).Last()", 1)]
    [InlineData("known.Concat(external.Where(x => true)).Last()", 1)]
    [InlineData("known.Concat(Enumerable.Empty<SortingParameters>()).Last()", 0)]
    public async Task Analyze_WhenConcatenatingExternalSources_KeepsPossibleUnknownElements(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, SortingParameters[] external, int count)
                {
                    var known = new[] { sortingParameters };
                    sortingParameters = {{statement}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "An uncertain predicate preserves the explicit fallback until a match is known")]
    [InlineData("sortingParameters = values.FirstOrDefault(value => flag, SortingParameters.None);", 1)]
    [InlineData("sortingParameters = values.FirstOrDefault(value => flag, sortingParameters);", 0)]
    [InlineData("sortingParameters = values.SingleOrDefault(value => flag, SortingParameters.None);", 1)]
    [InlineData("sortingParameters = values.SingleOrDefault(value => true, SortingParameters.None);", 0)]
    [InlineData("sortingParameters = values.FirstOrDefault(value => true, SortingParameters.None);", 0)]
    public async Task Analyze_WhenChoosingWithAPredicate_ConsidersNoMatch(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var values = new[] { sortingParameters };
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "DefaultIfEmpty emits one fallback for the entire sequence")]
    [InlineData("sortingParameters = empty.DefaultIfEmpty(SortingParameters.None).Concat(input).First();", 1)]
    [InlineData("sortingParameters = empty.DefaultIfEmpty(sortingParameters).First();", 0)]
    [InlineData("sortingParameters = input.DefaultIfEmpty(SortingParameters.None).Last();", 0)]
    [InlineData("sortingParameters = input.Where(_ => false).DefaultIfEmpty(sortingParameters).First();", 0)]
    [InlineData("sortingParameters = empty.Concat(input).DefaultIfEmpty(SortingParameters.None).Last();", 0)]
    [InlineData("sortingParameters = empty.DefaultIfEmpty().Concat(input).First();", 1)]
    [InlineData("sortingParameters = Enumerable.Empty<SortingParameters>().DefaultIfEmpty(sortingParameters).First();", 0)]
    [InlineData("var e = empty.DefaultIfEmpty(sortingParameters).GetEnumerator(); e.MoveNext(); sortingParameters = e.Current;", 0)]
    [InlineData("var e = input.DefaultIfEmpty(SortingParameters.None).Concat(input).GetEnumerator(); e.MoveNext(); e.MoveNext(); sortingParameters = e.Current;", 0)]
    public async Task Analyze_WhenChoosingAnEmptyDefault_UsesTheFallbackOnlyWhenEmpty(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var empty = new SortingParameters[0];
                    var input = new[] { sortingParameters };
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "An optional element can still leave a sequence empty")]
    [InlineData("input.Where(_ => flag).DefaultIfEmpty(SortingParameters.None).First()", 1)]
    [InlineData("input.Where(_ => flag).DefaultIfEmpty(sortingParameters).First()", 0)]
    [InlineData("input.Where(_ => flag).DefaultIfEmpty(SortingParameters.None).Last()", 1)]
    [InlineData("input.Where(_ => flag).Concat(input).DefaultIfEmpty(SortingParameters.None).Last()", 0)]
    [InlineData("input.Concat(input.Where(_ => flag)).DefaultIfEmpty(SortingParameters.None).Last()", 0)]
    public async Task Analyze_WhenApplyingAnOptionalDefault_MergesTheFallback(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var input = new[] { sortingParameters };
                    sortingParameters = {{statement}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "An optional reduction preserves the accumulator when the element is absent")]
    [InlineData("input.Where(_ => flag).Aggregate(SortingParameters.None, (acc, value) => value)", 1)]
    [InlineData("input.Where(_ => flag).Aggregate(sortingParameters, (acc, value) => value)", 0)]
    [InlineData("replacement.Where(_ => flag).Aggregate(sortingParameters, (acc, value) => value)", 1)]
    [InlineData("input.Where(_ => flag).Concat(replacement).Aggregate((acc, value) => acc)", 1)]
    [InlineData("input.Concat(replacement.Where(_ => flag)).Aggregate((acc, value) => acc)", 0)]
    [InlineData("replacement.Where(_ => flag).Concat(input).Aggregate((acc, value) => value)", 0)]
    public async Task Analyze_WhenReducingOptionalInputs_RetainsTheSkippedValue(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var input = new[] { sortingParameters };
                    var replacement = new[] { SortingParameters.None };
                    sortingParameters = {{statement}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "ElementAt tracks all possible positions after optional inputs")]
    [InlineData("optional.Concat(replacement).ElementAt(0)", 1)]
    [InlineData("optional.Concat(replacement).ElementAtOrDefault(0)!", 1)]
    [InlineData("optional.Concat(replacement).ElementAt(1)", 1)]
    [InlineData("optional.Concat(new[] { sortingParameters }).ElementAt(0)", 0)]
    [InlineData("optional.Concat(new[] { sortingParameters }).ElementAtOrDefault(1)!", 1)]
    [InlineData("replacement.Concat(optional).ElementAt(^1)", 1)]
    [InlineData("replacement.Concat(optional).ElementAt(^2)", 1)]
    [InlineData("optional.Concat(new[] { sortingParameters }).ElementAt(^1)", 0)]
    [InlineData("optional.ElementAtOrDefault(^1)!", 1)]
    [InlineData("optional.ElementAtOrDefault(index)!", 1)]
    [InlineData("optional.ElementAtOrDefault(^index)!", 1)]
    [InlineData("optional.ElementAtOrDefault(-1)!", 1)]
    public async Task Analyze_WhenIndexingAnOptionalSequence_MergesPossibleValues(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag, int index)
                {
                    var optional = new[] { sortingParameters }.Where(_ => flag);
                    var replacement = new[] { SortingParameters.None };
                    sortingParameters = {{statement}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Materialized indexers use the possible runtime positions of optional members")]
    [InlineData("source.ToArray()[0]", 1)]
    [InlineData("source.ToList()[0]", 1)]
    [InlineData("source.ToArray()[1]", 1)]
    [InlineData("new[] { sortingParameters }.Where(_ => flag).Append(sortingParameters).ToArray()[0]", 0)]
    [InlineData("source.Append(sortingParameters).ToArray()[1]", 1)]
    public async Task Analyze_WhenIndexingMaterializedResults_ConsidersMissingMembers(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var source = new[] { sortingParameters }.Where(_ => flag).Concat(new[] { SortingParameters.None });
                    sortingParameters = {{statement}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Optional inputs contribute a range of consumed positions to Skip and Take")]
    [InlineData("optional.Concat(new[] { 1 }).Skip(1)", 1)]
    [InlineData("optional.Concat(new[] { 1, 2 }).Skip(1)", 0)]
    [InlineData("optional.Concat(new[] { 1, 2 }).Skip(2)", 1)]
    [InlineData("optional.Concat(new[] { 1 }).Skip(0)", 0)]
    [InlineData("optional.Concat(new[] { 1 }).Take(1).Where(x => x == 1)", 1)]
    public async Task Analyze_WhenLimitingAnOptionalSequence_PreservesSkippedAlternatives(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var saved = sortingParameters;
                    sortingParameters = SortingParameters.None;
                    var optional = new[] { 0 }.Where(_ => flag);
                    _ = {{statement}}.Select(x => { sortingParameters = saved; return x; }).ToArray();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "An absent Zip source item leaves its counterpart available for the next pair")]
    [InlineData("optional.Concat(replacement).Zip(one, (a,b) => a).First()", 1)]
    [InlineData("one.Zip(optional.Concat(replacement), (a,b) => b).First()", 1)]
    [InlineData("optional.Concat(input).Zip(one, (a,b) => a).First()", 0)]
    [InlineData("optional.Concat(input).Zip(one.Concat(one), (a,b) => a).Last()", 0)]
    [InlineData("optional.Concat(replacement).Zip(one).First().First", 1)]
    [InlineData("one.Zip(one, optional.Concat(replacement)).First().Third", 1)]
    [InlineData("optional.Concat(input).Zip(optional.Concat(input), (a,b) => a).First()", 0)]
    [InlineData("optional.Concat(optional).Concat(optional).Concat(optional).Concat(input).Zip(one,(a,b) => a).First()", 0)]
    [InlineData("optional.Concat(optional).Concat(optional).Concat(optional).Concat(optional).Concat(input).Zip(one,(a,b) => a).First()", 0)]
    public async Task Analyze_WhenPairingOptionalInputs_ConsidersAlternativePositions(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var input = new[] { sortingParameters };
                    var optional = input.Where(_ => flag);
                    var replacement = new[] { SortingParameters.None };
                    var one = new[] { 0 };
                    sortingParameters = {{statement}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Unseeded Aggregate skips its callback when the first candidate was absent")]
    [InlineData("prefix.Concat(new[] { 1 })", 1)]
    [InlineData("prefix.Concat(new[] { 1, 2 })", 0)]
    [InlineData("new[] { 0, 1 }", 0)]
    [InlineData("prefix.Append(1)", 1)]
    public async Task Analyze_WhenReducingAnOptionalPrefix_PreservesSkippedWrites(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var saved = sortingParameters;
                    sortingParameters = SortingParameters.None;
                    var prefix = new[] { 0 }.Where(_ => flag);
                    _ = {{statement}}.Aggregate((x,y) => { sortingParameters = saved; return x; });
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
