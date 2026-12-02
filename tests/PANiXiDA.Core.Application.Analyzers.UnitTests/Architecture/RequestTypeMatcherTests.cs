using Microsoft.CodeAnalysis;

using PANiXiDA.Core.Application.Analyzers.Architecture;
using PANiXiDA.Core.Application.Tests.Shared;

namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Architecture;

public sealed class RequestTypeMatcherTests
{
    [Theory(DisplayName = "Matching a generic request preserves array rank and consistent inference")]
    [InlineData("Pair<T[], T>", "Pair<int[], int>", true)]
    [InlineData("Pair<T[], T>", "Pair<int[,], int>", false)]
    [InlineData("Pair<T[], T>", "Pair<int, int>", false)]
    [InlineData("Pair<T[,], T>", "Pair<int[,], int>", true)]
    [InlineData("Pair<T[], T>", "Pair<int[], string>", false)]
    [InlineData("Outer<T>.Inner<T>", "Outer<int>.Inner<int>", true)]
    [InlineData("Outer<T>.Inner<T>", "Outer<int>.Inner<string>", false)]
    public async Task Matches_WhenTheRequestHasGenericArguments_ChecksTheFullType(string pattern, string request, bool matches)
    {
        var source = $$"""
            public class Pair<T, U>;
            public class Outer<T> { public class Inner<U>; }
            public class Cases<T>
            {
                public void Match({{pattern}} pattern, {{request}} request) { }
            }
            """;

        var actual = await MatchAsync(source);

        actual.ShouldBe(matches);
    }

    [Theory(DisplayName = "Matching a request enforces public parameterless constructor constraints")]
    [InlineData("int", "", true)]
    [InlineData("Public", "", true)]
    [InlineData("Private", "", false)]
    [InlineData("Parameterized", "", false)]
    [InlineData("Abstract", "", false)]
    [InlineData("U", "where U : new()", true)]
    [InlineData("U", "", false)]
    public async Task Matches_WhenParticipantNeedsAConstructor_ChecksTheArgument(string request, string constraints, bool matches)
    {
        var source = $$"""
            public class Public;
            public class Private { private Private() { } }
            public class Parameterized(int value) { public int Value => value; }
            public abstract class Abstract;
            public class Cases<T, U> where T : new() {{constraints}}
            {
                public void Match(T pattern, {{request}} request) { }
            }
            """;

        var actual = await MatchAsync(source);

        actual.ShouldBe(matches);
    }

    [Theory(DisplayName = "Matching a request enforces reference and value type nullability constraints")]
    [InlineData("notnull", "string", "", true)]
    [InlineData("notnull", "string?", "", false)]
    [InlineData("notnull", "int?", "", false)]
    [InlineData("notnull", "U", "", false)]
    [InlineData("notnull", "U", "where U : struct", true)]
    [InlineData("notnull", "U", "where U : notnull", true)]
    [InlineData("class", "U", "where U : class", true)]
    [InlineData("class", "U", "where U : class?", false)]
    [InlineData("class?", "string?", "", true)]
    [InlineData("notnull", "U", "where U : Base", true)]
    [InlineData("notnull", "U", "where U : Base?", false)]
    [InlineData("struct", "int?", "", false)]
    [InlineData("unmanaged", "Managed", "", false)]
    public async Task Matches_WhenParticipantRestrictsNullability_ChecksTheArgument(string constraint, string request,
        string additionalConstraints, bool matches)
    {
        var source = $$"""
            #nullable enable
            public class Base;
            public record struct Managed(string Value);
            public class Cases<T, U> where T : {{constraint}} {{additionalConstraints}}
            {
                public void Match(T pattern, {{request}} request) { }
            }
            """;

        var actual = await MatchAsync(source);

        actual.ShouldBe(matches);
    }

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

    private static async Task<bool> MatchAsync(string source)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Cases.cs", source);
        var compilation = await document.Project.GetCompilationAsync(ApplicationWorkspace.CancellationToken);
        var cases = compilation!.GlobalNamespace.GetTypeMembers("Cases").ShouldHaveSingleItem();
        compilation.GetDiagnostics(ApplicationWorkspace.CancellationToken)
            .ShouldNotContain(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        var match = cases.GetMembers("Match").OfType<IMethodSymbol>().ShouldHaveSingleItem();

        return RequestTypeMatcher.Matches(match.Parameters[0].Type, match.Parameters[1].Type);
    }
}
