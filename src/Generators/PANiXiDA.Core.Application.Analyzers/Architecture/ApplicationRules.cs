using System.Collections.Immutable;

using Microsoft.CodeAnalysis;

namespace PANiXiDA.Core.Application.Analyzers.Architecture;

internal static class ApplicationRules
{
    internal const string ExpectedName = "ExpectedName";
    internal const string ExpectedNamespace = "ExpectedNamespace";
    internal const string GeneratedCode = "GeneratedCode";

    private const string ValidatorVisibilityTitle = "Expose Application validator";
    private const string ValidatorVisibilityMessage = "Validator '{0}' must be public and visible from outside the assembly";

    private const string SealHandlerTitle = "Seal Application handler";
    private const string SealHandlerMessage = "Handler '{0}' must be sealed";

    private const string RoleSuffixTitle = "Use the Application role suffix";
    private const string RoleSuffixMessage = "Type '{0}' must end with '{1}'";

    private const string ReadModelMarkerTitle = "Implement IReadModel";
    private const string ReadModelMarkerMessage = "Type '{0}' must implement IReadModel";

    private const string RecordShapeTitle = "Use a sealed record";
    private const string RecordShapeMessage = "{0} '{1}' must be a sealed record";

    private const string RepositoryIdentifierTitle = "Use a primitive read repository identifier";
    private const string RepositoryIdentifierMessage = "Read repository '{0}' must use a primitive identifier; found '{1}'";

    private const string RepositoryInputTitle = "Use primitive read repository inputs";
    private const string RepositoryInputMessage = "Parameter '{0}' in '{1}' contains unsupported input type '{2}'";

    private const string RepositoryResultTitle = "Use a read repository result type";
    private const string RepositoryResultMessage = "Read repository member '{0}' must return a read model, its repository identifier, or a predicate; found '{1}' in '{2}'";

    private const string QueryResultTitle = "Use a query handler result type";
    private const string QueryResultMessage = "Query handler '{0}' must return a read model or a Core Application type; found '{1}' in '{2}'";

    private const string FeatureLayoutTitle = "Use the Application feature layout";
    private const string FeatureLayoutMessage = "'{0}' must be declared under {1} with a matching namespace{2}";

    private const string UseCasePartsTitle = "Keep Application use case parts together";
    private const string UseCasePartsMessage = "Use case '{0}' {1}";

    private const string AbstractionsTitle = "Keep Application abstractions together";
    private const string AbstractionsMessage = "'{0}' must be an interface, abstract type or delegate in Abstractions with a matching namespace and file";

    private const string RepositoryLocationTitle = "Place read repositories in Abstractions";
    private const string RepositoryLocationMessage = "Read repository '{0}' must be in Abstractions with a matching namespace and file";

    private const string RepositoryNameTitle = "Name read repository after its aggregate feature";
    private const string RepositoryNameMessage = "Read repository '{0}' must use a plural aggregate feature and a corresponding name: {1}";

    private const string InjectedRepositoryNameTitle = "Name injected read repository after its type";
    private const string InjectedRepositoryNameMessage = "Constructor parameter '{0}' of type '{1}' must be named '{2}'";

    private const string HandlerValidatorTitle = "Validate command and query requests";
    private const string HandlerValidatorMessage = "Handler '{0}' requires a validator implementing IValidator<{1}> in this Application project";

    private const string RecordKeywordTitle = "Omit class from record declarations";
    private const string RecordKeywordMessage = "Record '{0}' must omit the explicit 'class' keyword";

    private const string SealValidatorTitle = "Seal Application validator";
    private const string SealValidatorMessage = "Validator '{0}' must be sealed";

    private const string GeneratedCodeValue = "true";

    internal static ImmutableDictionary<string, string?> GeneratedProperties { get; } =
        ImmutableDictionary<string, string?>.Empty.Add(GeneratedCode, GeneratedCodeValue);

    internal static readonly DiagnosticDescriptor ValidatorVisibility = Create(
        ApplicationDiagnosticIds.ValidatorVisibility, ValidatorVisibilityTitle, ValidatorVisibilityMessage);
    internal static readonly DiagnosticDescriptor SealHandler = Create(
        ApplicationDiagnosticIds.SealHandler, SealHandlerTitle, SealHandlerMessage);
    internal static readonly DiagnosticDescriptor RoleSuffix = Create(
        ApplicationDiagnosticIds.RoleSuffix, RoleSuffixTitle, RoleSuffixMessage);
    internal static readonly DiagnosticDescriptor ReadModelMarker = Create(
        ApplicationDiagnosticIds.ReadModelMarker, ReadModelMarkerTitle, ReadModelMarkerMessage);
    internal static readonly DiagnosticDescriptor RecordShape = Create(
        ApplicationDiagnosticIds.RecordShape, RecordShapeTitle, RecordShapeMessage);
    internal static readonly DiagnosticDescriptor RepositoryIdentifier = Create(
        ApplicationDiagnosticIds.RepositoryIdentifier, RepositoryIdentifierTitle, RepositoryIdentifierMessage);
    internal static readonly DiagnosticDescriptor RepositoryInput = Create(
        ApplicationDiagnosticIds.RepositoryInput, RepositoryInputTitle, RepositoryInputMessage);
    internal static readonly DiagnosticDescriptor RepositoryResult = Create(
        ApplicationDiagnosticIds.RepositoryResult, RepositoryResultTitle, RepositoryResultMessage);
    internal static readonly DiagnosticDescriptor QueryResult = Create(
        ApplicationDiagnosticIds.QueryResult, QueryResultTitle, QueryResultMessage);
    internal static readonly DiagnosticDescriptor FeatureLayout = Create(
        ApplicationDiagnosticIds.FeatureLayout, FeatureLayoutTitle, FeatureLayoutMessage);
    internal static readonly DiagnosticDescriptor UseCaseParts = Create(
        ApplicationDiagnosticIds.UseCaseParts, UseCasePartsTitle, UseCasePartsMessage);
    internal static readonly DiagnosticDescriptor Abstractions = Create(
        ApplicationDiagnosticIds.Abstractions, AbstractionsTitle, AbstractionsMessage);
    internal static readonly DiagnosticDescriptor RepositoryLocation = Create(
        ApplicationDiagnosticIds.RepositoryLocation, RepositoryLocationTitle, RepositoryLocationMessage);
    internal static readonly DiagnosticDescriptor RepositoryName = Create(
        ApplicationDiagnosticIds.RepositoryName, RepositoryNameTitle, RepositoryNameMessage);
    internal static readonly DiagnosticDescriptor InjectedRepositoryName = Create(
        ApplicationDiagnosticIds.InjectedRepositoryName, InjectedRepositoryNameTitle, InjectedRepositoryNameMessage);
    internal static readonly DiagnosticDescriptor HandlerValidator = Create(
        ApplicationDiagnosticIds.HandlerValidator, HandlerValidatorTitle, HandlerValidatorMessage);
    internal static readonly DiagnosticDescriptor RecordKeyword = Create(
        ApplicationDiagnosticIds.RecordKeyword, RecordKeywordTitle, RecordKeywordMessage);
    internal static readonly DiagnosticDescriptor SealValidator = Create(
        ApplicationDiagnosticIds.SealValidator, SealValidatorTitle, SealValidatorMessage);

    internal static ImmutableArray<DiagnosticDescriptor> All { get; } =
    [
        ValidatorVisibility, SealHandler, RoleSuffix, ReadModelMarker, RecordShape, RepositoryIdentifier, RepositoryInput,
        RepositoryResult, QueryResult, FeatureLayout, UseCaseParts, Abstractions, RepositoryLocation, RepositoryName,
        InjectedRepositoryName, HandlerValidator, RecordKeyword, SealValidator
    ];

    private static DiagnosticDescriptor Create(string id, string title, string message)
    {
        return new DiagnosticDescriptor(id, title, message, ApplicationConventions.DiagnosticCategory, DiagnosticSeverity.Warning, isEnabledByDefault: true);
    }
}
