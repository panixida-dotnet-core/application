namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Architecture;

public sealed partial class RequestTypeMatcherTests
{
    [Theory(DisplayName = "Matching a request recognizes inherited constraints and respects ref-like restrictions")]
    [InlineData("where T : IContract", "Derived", "", true)]
    [InlineData("where T : Base", "Derived", "", true)]
    [InlineData("where T : IContract", "U", "where U : IContract", true)]
    [InlineData("where T : IContract", "U", "where U : Base", true)]
    [InlineData("where T : Base", "U", "where U : IContract", false)]
    [InlineData("where T : U", "Derived", "", false)]
    [InlineData("", "RefLike", "", false)]
    [InlineData("", "U", "where U : allows ref struct", false)]
    [InlineData("where T : allows ref struct", "RefLike", "", true)]
    public async Task Matches_WhenParticipantHasATypeConstraint_ChecksTheArgument(string constraint, string request,
        string additionalConstraints, bool matches)
    {
        var source = $$"""
            public interface IContract;
            public class Base : IContract;
            public class Derived : Base;
            public ref struct RefLike;
            public class Cases<T, U> {{constraint}} {{additionalConstraints}}
            {
                public void Match(T pattern, {{request}} request) { }
            }
            """;

        var actual = await MatchAsync(source);

        actual.ShouldBe(matches);
    }

    [Fact(DisplayName = "Matching a request checks a common constraint base reached through two type parameters")]
    public async Task Matches_WhenConstraintBranchesShareABase_DoesNotAcceptAnUnrelatedInterface()
    {
        var source = """
            public interface IRequired;
            public class Common;
            public class Cases<T, U, V, W>
                where T : IRequired
                where U : V, W
                where V : Common
                where W : Common
            {
                public void Match(T pattern, U request) { }
            }
            """;

        var actual = await MatchAsync(source);

        actual.ShouldBeFalse();
    }

    [Theory(DisplayName = "Matching participant constraints respects variance without allowing user-defined conversions")]
    [InlineData("IEnumerable<object>", "List<string>", true)]
    [InlineData("IEnumerable<object>", "List<int>", false)]
    [InlineData("IComparer<string>", "IComparer<object>", true)]
    [InlineData("IList<object>", "List<string>", false)]
    [InlineData("IComparable<int>", "int", true)]
    [InlineData("IComparable<int>", "int?", false)]
    [InlineData("Required", "Convertible", false)]
    public async Task Matches_WhenConstraintUsesAnImplicitConversion_ChecksCSharpGenericRules(string constraint,
        string request, bool matches)
    {
        var source = $$"""
            using System;
            using System.Collections.Generic;
            public class Required;
            public class Convertible
            {
                public static implicit operator Required(Convertible source) => new();
            }
            public class Cases<T> where T : {{constraint}}
            {
                public void Match(T pattern, {{request}} request) { }
            }
            """;

        var actual = await MatchAsync(source);

        actual.ShouldBe(matches);
    }

    [Theory(DisplayName = "Constraint conversions use inferred types inside array and nested interface constraints")]
    [InlineData("IEnumerable<U[]>", "List<string[]>", "object", true)]
    [InlineData("IEnumerable<U?[]>", "List<string[]>", "object", true)]
    [InlineData("IEnumerable<U[]>", "List<string[]>", "int", false)]
    [InlineData("Outer<U>.IContract", "Implementation", "string", true)]
    [InlineData("Outer<U>.IContract", "Implementation", "object", false)]
    public async Task Matches_WhenConstraintUsesAnInferredType_ResolvesItBeforeCheckingConversion(string constraint,
        string candidate, string argument, bool matches)
    {
        var source = $$"""
            #nullable enable
            using System.Collections.Generic;
            public class Pair<T, U>;
            public class Outer<T> { public interface IContract; }
            public class Implementation : Outer<string>.IContract;
            public class Cases<T, U> where T : {{constraint}}
            {
                public void Match(Pair<T, U> pattern, Pair<{{candidate}}, {{argument}}> request) { }
            }
            """;

        var actual = await MatchAsync(source);

        actual.ShouldBe(matches);
    }

    [Fact(DisplayName = "A ref struct can meet an interface constraint that permits ref-like types")]
    public async Task Matches_WhenRefLikeArgumentImplementsAnAllowedInterface_AcceptsTheArgument()
    {
        var source = """
            public interface IContract;
            public ref struct RefLike : IContract;
            public class Cases<T> where T : IContract, allows ref struct
            {
                public void Match(T pattern, RefLike request) { }
            }
            public class ValidUsage
            {
                public Cases<RefLike> Create() => new();
            }
            """;

        var actual = await MatchAsync(source);

        actual.ShouldBeTrue();
    }
}
