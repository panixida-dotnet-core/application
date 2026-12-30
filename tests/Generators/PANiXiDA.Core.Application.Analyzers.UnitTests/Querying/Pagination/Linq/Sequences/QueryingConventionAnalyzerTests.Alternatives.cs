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
}
