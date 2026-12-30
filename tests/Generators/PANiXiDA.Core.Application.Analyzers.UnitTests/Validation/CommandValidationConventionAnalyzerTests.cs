using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

using PANiXiDA.Core.Application.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Application.Analyzers.Validation;

namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Validation;

public sealed class CommandValidationConventionAnalyzerTests
{
    private const string DiagnosticId = "PAPPLICATION028";

    private const string Validator = """
        using System;
        using System.Threading.Tasks;
        using FluentValidation;

        public enum Kind { First }
        public sealed record Sample(string Text, decimal Amount, int Count, Kind Kind, Kind? OptionalKind);
        public sealed class SampleCommandValidator : AbstractValidator<Sample>
        {
            public SampleCommandValidator()
            {
                RuleFor(x => x.Text).CreditCard().EmailAddress().Equal("A").NotEqual("B")
                    .Length(1, 5).MinimumLength(1).MaximumLength(5).Matches("[A-Z]")
                    .IsEnumName(typeof(Kind)).Must(_ => true).MustAsync((_, _) => Task.FromResult(true));
                RuleFor(x => x.Count).GreaterThan(0).GreaterThanOrEqualTo(0)
                    .LessThan(5).LessThanOrEqualTo(5).InclusiveBetween(0, 5).ExclusiveBetween(0, 5);
                RuleFor(x => x.Amount).PrecisionScale(10, 2, true);
                RuleFor(x => x.Kind).IsInEnum();
                RuleFor(x => x.OptionalKind).IsInEnum();
                RuleFor(x => x.Text).Custom((_, _) => {});
                DefaultValidatorExtensions.CustomAsync(RuleFor(x => x.Text), (_, _, _) => Task.CompletedTask);
            }
        }
        """;

    [Fact(DisplayName = "Direct calls bind to FluentValidation constraints across production layers")]
    public async Task Analyze_CommandValidatorFile_ReportsTheFluentValidationConstraintList()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Infrastructure");
        var document = workspace.AddDocument(project, "SampleCommandValidator.cs", Validator);
        var analyzer = new CommandValidationConventionAnalyzer();
        var compilation = await document.Project.GetCompilationAsync(ApplicationWorkspace.CancellationToken);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project, analyzer);

        compilation!.GetDiagnostics(ApplicationWorkspace.CancellationToken).ShouldNotContain(item => item.Severity == DiagnosticSeverity.Error);
        analyzer.SupportedDiagnostics.ShouldHaveSingleItem().IsEnabledByDefault.ShouldBeTrue();
        diagnostics.ShouldAllBe(item => item.Id == DiagnosticId && item.Severity == DiagnosticSeverity.Warning);
        diagnostics.Select(item => item.GetMessage().Split('\'')[1]).Order(StringComparer.Ordinal).ShouldBe(
            ["CreditCard", "Custom", "CustomAsync", "EmailAddress", "Equal", "ExclusiveBetween", "GreaterThan",
                "GreaterThanOrEqualTo", "InclusiveBetween", "IsEnumName", "Length", "LessThan",
                "LessThanOrEqualTo", "Matches", "MaximumLength", "MinimumLength", "Must", "MustAsync", "NotEqual", "PrecisionScale"]);
    }

    [Theory(DisplayName = "Command constraint diagnostics respect the production file scope")]
    [InlineData("SampleQueryValidator.cs", true, false)]
    [InlineData("SampleCommandValidator.g.cs", true, false)]
    [InlineData("bin/SampleCommandValidator.cs", true, false)]
    [InlineData("obj/SampleCommandValidator.cs", true, false)]
    [InlineData("SampleCommandValidator.cs", false, false)]
    [InlineData("SampleCommandValidator.cs", true, true)]
    public async Task Analyze_OutsideTheProductionScope_LeavesDeclarationsAlone(string path, bool hasFluentValidation, bool isTest)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, path, Validator);
        project = document.Project;
        if (isTest)
        {
            project = project.AddAnalyzerConfigDocument("Test.globalconfig",
                SourceText.From("is_global = true\nbuild_property.IsTestProject = true"), filePath: "/Test.globalconfig").Project;
        }

        if (!hasFluentValidation)
        {
            project = project.WithMetadataReferences(project.MetadataReferences
                .Where(reference => Path.GetFileName(reference.Display) != "FluentValidation.dll"));
        }

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(project, new CommandValidationConventionAnalyzer());

        diagnostics.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Other methods with the same names and unrelated FluentValidation rules pass")]
    public async Task Analyze_SameNamedCallsAndRequiredChecks_AreAllowed()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "SampleCommandValidator.cs", """
            using FluentValidation;

            public sealed class SampleCommandValidator : AbstractValidator<string>
            {
                public SampleCommandValidator()
                {
                    Must();
                    "value".CustomAsync();
                    RuleFor(x => x).NotEmpty().NotNull();
                }

                private static void Must() { }
            }

            internal static class Other
            {
                internal static void CustomAsync(this string value) { }
            }
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project, new CommandValidationConventionAnalyzer());

        diagnostics.ShouldBeEmpty();
    }
}
