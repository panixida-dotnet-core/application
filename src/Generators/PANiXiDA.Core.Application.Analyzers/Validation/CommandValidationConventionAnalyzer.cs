using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.Analyzers.Validation;

/// <summary>
/// Checks direct FluentValidation constraints in command validator files.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class CommandValidationConventionAnalyzer : DiagnosticAnalyzer
{
    private const string Title = "Delegate command constraints to domain validation";
    private const string Message = "Delegate the constraint declared with FluentValidation '{0}' to domain result validation";
    private const string FluentValidationAssemblyName = "FluentValidation";
    private const string DefaultValidatorExtensionsName = FluentValidationAssemblyName + ".DefaultValidatorExtensions";
    private const string CommandValidatorFileSuffix = "CommandValidator.cs";
    private const string BinaryFolder = "bin";
    private const string IntermediateFolder = "obj";

    private static readonly DiagnosticDescriptor Rule = new(ApplicationDiagnosticIds.DirectCommandConstraint, Title, Message,
        ApplicationConventions.DiagnosticCategory, DiagnosticSeverity.Warning, isEnabledByDefault: true);

    private static readonly ImmutableHashSet<string> DirectConstraints = ImmutableHashSet.Create(StringComparer.Ordinal,
        "CreditCard", "Custom", "CustomAsync", "EmailAddress", "Equal", "ExclusiveBetween", "GreaterThan", "GreaterThanOrEqualTo",
        "InclusiveBetween", "IsEnumName", "IsInEnum", "Length", "LessThan", "LessThanOrEqualTo", "Matches", "MaximumLength",
        "MinimumLength", "Must", "MustAsync", "NotEqual", "PrecisionScale", "ScalePrecision");

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Rule];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.RegisterCompilationStartAction(static start =>
        {
            if (ApplicationAnalyzerOptions.IsTestProject(start.Options))
            {
                return;
            }

            var fluentValidation = start.Compilation.SourceModule.ReferencedAssemblySymbols.FirstOrDefault(
                assembly => assembly.Name == FluentValidationAssemblyName);
            if (fluentValidation?.GetTypeByMetadataName(DefaultValidatorExtensionsName) is { } extensions)
            {
                start.RegisterSemanticModelAction(context => AnalyzeFile(context, extensions));
            }
        });
    }

    private static void AnalyzeFile(SemanticModelAnalysisContext context, INamedTypeSymbol extensions)
    {
        var model = context.SemanticModel;
        var path = ApplicationFilePaths.Normalize(model.SyntaxTree.FilePath);
        if (!path.EndsWith(CommandValidatorFileSuffix, StringComparison.Ordinal)
            || path.Split('/').Any(segment => string.Equals(segment, BinaryFolder, StringComparison.OrdinalIgnoreCase)
                || string.Equals(segment, IntermediateFolder, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        var calls = model.SyntaxTree.GetRoot(context.CancellationToken).DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Select(invocation => (Invocation: invocation, Symbol: model.GetSymbolInfo(invocation, context.CancellationToken).Symbol as IMethodSymbol))
            .Where(call => call.Symbol is { } method && ApplicationSymbolFacts.Same(method.ContainingType, extensions)
                && DirectConstraints.Contains(method.Name));
        foreach (var (invocation, method) in calls)
        {
            context.ReportDiagnostic(Diagnostic.Create(Rule, invocation.GetLocation(), method!.Name));
        }
    }
}
