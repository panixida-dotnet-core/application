using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using PANiXiDA.Core.Application.SourceGenerators.Querying.Sorting;

namespace PANiXiDA.Core.Application.SourceGenerators.UnitTests.Querying.Sorting;

public sealed partial class SortingValidatorGeneratorTests
{
    private static readonly ImmutableArray<MetadataReference> References =
    [
        .. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path))
    ];

    [Theory(DisplayName = "Generator exposes internal read model validators only when host visibility is enabled")]
    [InlineData(null, false)]
    [InlineData("false", false)]
    [InlineData("invalid", false)]
    [InlineData("true", true)]
    public void Generate_WhenHostVisibilityIsConfigured_UsesExpectedAccessibility(string? option, bool isPublic)
    {
        var compilation = CreateCompilation("internal sealed record ItemReadModel(int Id) : IReadModel;");
        var driver = CSharpGeneratorDriver.Create([new SortingValidatorGenerator().AsSourceGenerator()],
            optionsProvider: new GeneratorOptionsProvider(option));

        driver.RunGeneratorsAndUpdateCompilation(compilation, out var generated, out var diagnostics,
            TestContext.Current.CancellationToken);

        diagnostics.ShouldBeEmpty();
        generated.GetDiagnostics(TestContext.Current.CancellationToken).ShouldNotContain(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        var validator = generated.GetTypeByMetadataName("ItemReadModelSortingValidator");
        validator.ShouldNotBeNull();
        validator.DeclaredAccessibility.ShouldBe(isPublic ? Accessibility.Public : Accessibility.Internal);
        validator.IsSealed.ShouldBeTrue();
    }

    [Fact(DisplayName = "Generator emits one validator for partial records and ignores non-read-model types")]
    public void Generate_WhenDeclarationsArePartial_DeduplicatesSymbols()
    {
        var result = Generate("""
            public partial record Model(string Name) : IReadModel;
            public partial record Model { public int Age { get; init; } }
            public abstract record AbstractModel : IReadModel;
            public interface ICustomReadModel : IReadModel;
            public record Unrelated(string Name);
            """);

        Fields(result.GeneratedSources.ShouldHaveSingleItem()).ShouldBe(["Age", "Name"]);
    }

    [Fact(DisplayName = "Generator emits no output for unrelated declarations")]
    public void Generate_WhenNoReadModelsExist_ProducesNoSource()
    {
        var result = Generate("public class Unrelated { }");

        result.GeneratedSources.ShouldBeEmpty();
        result.Diagnostics.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Generator distinguishes same-named interfaces from different assemblies")]
    public void Generate_WhenAnotherAssemblyDefinesSameInterface_UsesResolvedContract()
    {
        var foreignAssembly = CreateCompilation("namespace PANiXiDA.Core.Application.Querying { public interface IReadModel; }")
            .WithAssemblyName("ForeignContracts");
        using var image = new MemoryStream();
        foreignAssembly.Emit(image, cancellationToken: TestContext.Current.CancellationToken).Success.ShouldBeTrue();
        var reference = MetadataReference.CreateFromImage(image.ToArray(),
            MetadataReferenceProperties.Assembly.WithAliases(["foreign"]));
        var foreignModel = CSharpSyntaxTree.ParseText("""
            extern alias foreign;
            public record ForeignModel(string Name) : foreign::PANiXiDA.Core.Application.Querying.IReadModel;
            """, cancellationToken: TestContext.Current.CancellationToken);
        var compilation = CreateCompilation("public record Model(string Name) : IReadModel;")
            .AddReferences(reference).AddSyntaxTrees(foreignModel);

        var result = Generate(compilation);

        result.GeneratedSources.ShouldHaveSingleItem().HintName.ShouldBe("ModelSortingValidator.g.cs");
        result.Diagnostics.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Generator emits no output when the application read model contract is unavailable")]
    public void Generate_WhenContractIsUnavailable_ProducesNoSource()
    {
        var tree = CSharpSyntaxTree.ParseText("public interface IReadModel; public record Model(string Name) : IReadModel;",
            cancellationToken: TestContext.Current.CancellationToken);
        var compilation = CSharpCompilation.Create("WithoutApplication", [tree],
            References.Where(reference => Path.GetFileName(reference.Display) != "PANiXiDA.Core.Application.dll"),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var result = Generate(compilation);

        result.GeneratedSources.ShouldBeEmpty();
        result.Diagnostics.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Generator respects namespaces, nested model names, and accessibility")]
    public void Generate_WhenModelNamesRepeatInDifferentScopes_EmitsDistinctValidators()
    {
        var result = Generate("""
            namespace One { public record Model(string Name) : IReadModel; }
            namespace Two { internal readonly record struct Model(int Number) : IReadModel; }
            namespace @event
            {
                public class Outer
                {
                    private record Model(string @class) : IReadModel;
                }
            }
            """);

        result.GeneratedSources.Length.ShouldBe(3);
        result.GeneratedSources[0].SourceText.ToString().ShouldContain("public sealed class ModelSortingValidator");
        result.GeneratedSources[1].SourceText.ToString().ShouldContain("internal sealed class ModelSortingValidator");
        result.GeneratedSources[2].SourceText.ToString().ShouldContain("internal sealed class Outer_ModelSortingValidator");
        Fields(result.GeneratedSources[2]).ShouldBe(["class"]);
        result.Diagnostics.ShouldBeEmpty();
    }

    private static GeneratorRunResult Generate(string source)
    {
        return Generate(CreateCompilation(source));
    }

    private static GeneratorRunResult Generate(CSharpCompilation input)
    {
        GeneratorDriver driver = CSharpGeneratorDriver.Create(new SortingValidatorGenerator());
        driver = driver.RunGeneratorsAndUpdateCompilation(input, out var compilation, out _, TestContext.Current.CancellationToken);
        compilation.GetDiagnostics(TestContext.Current.CancellationToken).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ShouldBeEmpty();
        var result = driver.GetRunResult().Results.ShouldHaveSingleItem();
        result.Exception.ShouldBeNull();
        return result;
    }

    private static CSharpCompilation CreateCompilation(string source)
    {
        var tree = CSharpSyntaxTree.ParseText("#nullable enable\nusing PANiXiDA.Core.Application.Querying;\n" + source,
            cancellationToken: TestContext.Current.CancellationToken);
        return CSharpCompilation.Create("GeneratorTests", [tree], References, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    private static string[] Fields(GeneratedSourceResult source)
    {
        return
        [
            .. source.SyntaxTree.GetRoot(TestContext.Current.CancellationToken).DescendantNodes()
                .OfType<LiteralExpressionSyntax>().Where(literal => literal.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(literal => literal.Token.ValueText)
        ];
    }

    private static void AssertError(Diagnostic diagnostic, string id)
    {
        diagnostic.Id.ShouldBe(id);
        diagnostic.Descriptor.Category.ShouldBe("PApplication");
        diagnostic.Severity.ShouldBe(DiagnosticSeverity.Error);
    }

    private sealed class GeneratorOptionsProvider(string? option) : AnalyzerConfigOptionsProvider
    {
        private static readonly GeneratorOptions Empty = new(null);

        public override AnalyzerConfigOptions GlobalOptions { get; } = new GeneratorOptions(option);

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => Empty;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => Empty;
    }

    private sealed class GeneratorOptions(string? option) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value)
        {
            value = option ?? "";
            return key == "panixida_application.public_validators" && option is not null;
        }
    }
}
