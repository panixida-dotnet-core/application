using FluentValidation;
using PANiXiDA.Core.Application.Messaging.Mediator.Behaviors;
using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
using PANiXiDA.Core.Application.Querying.Sorting;
using PANiXiDA.Core.Application.UnitTests.Messaging.Mediator.Behaviors.Fakes;
using PANiXiDA.Core.ResultPattern;
using SortDirection = PANiXiDA.Core.Application.Querying.Sorting.SortDirection;

namespace PANiXiDA.Core.Application.UnitTests.Querying.Sorting;

public sealed class SortingParametersValidatorTests
{
    private static readonly IReadOnlySet<string> SupportedFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "name", "email", "createdAt", "isActive", "role", "department.name"
    };

    [Theory(DisplayName = "Validate accepts empty sorting and distinct criteria without a count limit")]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(6)]
    public void Validate_WhenCriteriaAreValid_Succeeds(int count)
    {
        var parameters = new SortingParameters([.. SupportedFields.Take(count).Select(field => new SortField(field))]);
        var validator = new TestSortingValidator(SupportedFields);

        var result = validator.Validate(parameters);

        result.IsValid.ShouldBeTrue();
        parameters.Fields.Length.ShouldBe(count);
    }

    [Fact(DisplayName = "Validate reports null criteria arrays through FluentValidation")]
    public void Validate_WhenArrayIsNull_ReturnsFieldFailure()
    {
        var parameters = new SortingParameters(null!);
        var validator = new TestSortingValidator(SupportedFields);

        var result = validator.Validate(parameters);

        var failure = result.Errors.ShouldHaveSingleItem();
        failure.PropertyName.ShouldBe("Fields");
        failure.ErrorCode.ShouldBe("NotNullValidator");
    }

    [Fact(DisplayName = "Validate reports null criteria and preserves subsequent field indexes")]
    public void Validate_WhenCriterionIsNull_ReturnsIndexedFailures()
    {
        var parameters = new SortingParameters([new SortField("name"), null!, new SortField("NAME")]);
        var validator = new TestSortingValidator(SupportedFields);

        var result = validator.Validate(parameters);

        result.Errors.Select(failure => failure.PropertyName).ShouldBe(["Fields[1]", "Fields[2].Field"]);
        result.Errors[0].ErrorCode.ShouldBe("NotNullValidator");
    }

    [Theory(DisplayName = "Validate reports invalid field paths without changing the input")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(" name")]
    [InlineData("name:asc")]
    [InlineData("department..name")]
    [InlineData("name,age")]
    public void Validate_WhenPathIsInvalid_ReturnsIndexedFailure(string? field)
    {
        var parameters = SortingParameters.Of(new SortField(field!));
        var validator = new TestSortingValidator(SupportedFields);

        var result = validator.Validate(parameters);

        result.Errors.ShouldHaveSingleItem().PropertyName.ShouldBe("Fields[0].Field");
        parameters.Fields[0].Field.ShouldBe(field);
    }

    [Theory(DisplayName = "Validate rejects invalid enum values instead of treating them as ascending")]
    [InlineData(-1)]
    [InlineData(2)]
    [InlineData(99)]
    public void Validate_WhenOrderIsInvalid_ReturnsIndexedFailure(int order)
    {
        var validator = new TestSortingValidator(SupportedFields);
        var parameters = SortingParameters.Of(new SortField("name", (SortDirection)order));

        var result = validator.Validate(parameters);

        var failure = result.Errors.ShouldHaveSingleItem();
        failure.PropertyName.ShouldBe("Fields[0].Order");
        failure.ErrorMessage.ShouldBe("Sort order must be Asc or Desc.");
    }

    [Fact(DisplayName = "Validate rejects repeated field paths regardless of casing or direction")]
    public void Validate_WhenFieldIsRepeated_ReturnsDuplicateFailure()
    {
        var parameters = SortingParameters.Of(new SortField("department.name"), new SortField("DEPARTMENT.Name", SortDirection.Desc));
        var validator = new TestSortingValidator(SupportedFields);

        var result = validator.Validate(parameters);

        var failure = result.Errors.ShouldHaveSingleItem();
        failure.PropertyName.ShouldBe("Fields[1].Field");
        failure.ErrorMessage.ShouldBe("Sorting field 'DEPARTMENT.Name' must not occur more than once.");
    }

    [Fact(DisplayName = "Sorting validator requires a field set")]
    public void Constructor_WhenFieldSetIsMissing_Throws()
    {
        var action = () => new TestSortingValidator(null!);

        action.ShouldThrow<ArgumentNullException>().ParamName.ShouldBe("fields");
    }

    [Fact(DisplayName = "SetValidator preserves nested paths for unsupported and repeated fields")]
    public void SetValidator_WhenFieldsAreInvalid_ReturnsNestedPaths()
    {
        var validator = new SortQueryValidator();
        var query = new SortQuery(SortingParameters.Of(new SortField("name"), new SortField("NAME"), new SortField("id")));

        var result = validator.Validate(query);

        result.Errors.Select(failure => failure.PropertyName).ShouldBe(["Sorting.Fields[1].Field", "Sorting.Fields[2].Field"]);
        validator.Validate(new SortQuery(null!)).Errors.ShouldHaveSingleItem().PropertyName.ShouldBe("Sorting");
    }

    [Fact(DisplayName = "ValidationBehavior exposes indexed sorting fields in validation errors")]
    public async Task BeforeAsync_WhenSortingIsUnsupported_ReturnsFieldMetadata()
    {
        var behavior = new ValidationBehavior<SortQuery, Result, TestRequestHandler<SortQuery, Result>>(
            [new SortQueryValidator()]);
        var query = new SortQuery(SortingParameters.Ascending("id"));

        var result = await behavior.BeforeAsync(query, TestContext.Current.CancellationToken);

        result.IsFailure.ShouldBeTrue();
        var error = result.Errors.ShouldHaveSingleItem();
        error.Type.ShouldBe(ErrorType.Validation);
        error.Metadata[Error.FieldMetadataKey].ShouldBe("Sorting.Fields[0].Field");
    }

    private sealed class TestSortingValidator(IReadOnlySet<string> fields) : SortingParametersValidator(fields);

    private sealed record SortQuery(SortingParameters Sorting) : IRequest<Result>;

    private sealed class SortQueryValidator : AbstractValidator<SortQuery>
    {
        public SortQueryValidator()
        {
            RuleFor(query => query.Sorting)
                .NotNull()
                .SetValidator(new TestSortingValidator(SupportedFields));
        }
    }
}
