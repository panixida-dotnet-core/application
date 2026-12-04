using PANiXiDA.Core.Application.Querying;
using PANiXiDA.Core.Application.Querying.Sorting;
using SortDirection = PANiXiDA.Core.Application.Querying.Sorting.SortDirection;

namespace PANiXiDA.Core.Application.SourceGenerators.UnitTests.Querying.Sorting;

public sealed class GeneratedSortingParametersValidatorTests
{
    [Theory(DisplayName = "Read model validator accepts only fields from its generated property paths ignoring case")]
    [InlineData("name", true)]
    [InlineData(nameof(SortingTestReadModel.Name), true)]
    [InlineData("DEPARTMENT.Name", true)]
    [InlineData(nameof(SortingTestReadModel.Department) + "." + nameof(SortingDepartment.Name), true)]
    [InlineData("SortingTestReadModel.Name", false)]
    [InlineData("department", false)]
    [InlineData("id", false)]
    [InlineData("unknown", false)]
    public void Validate_WhenReadModelIsProvided_ChecksAllowedFields(string field, bool isValid)
    {
        var validator = new SortingTestReadModelSortingValidator();

        var result = validator.Validate(SortingParameters.Ascending(field));

        result.IsValid.ShouldBe(isValid);
        if (!isValid)
        {
            var failure = result.Errors.ShouldHaveSingleItem();
            failure.PropertyName.ShouldBe("Fields[0].Field");
            failure.ErrorMessage.ShouldBe($"Sorting field '{field}' is not supported.");
        }
    }

    [Fact(DisplayName = "Read model validator reports malformed paths once and retains structural rules")]
    public void Validate_WhenReadModelIsProvided_AppliesStructuralRules()
    {
        var validator = new SortingTestReadModelSortingValidator();
        var parameters = SortingParameters.Of(new SortField("", (SortDirection)99), new SortField("name"));

        var result = validator.Validate(parameters);

        result.Errors.Select(failure => failure.PropertyName).ShouldBe(["Fields[0].Field", "Fields[0].Order"]);
    }

    [Fact(DisplayName = "A generated validator with no supported fields only accepts empty sorting")]
    public void Validate_WhenReadModelHasNoFields_OnlyAcceptsEmptySorting()
    {
        var validator = new EmptySortingReadModelSortingValidator();

        validator.Validate(SortingParameters.None).IsValid.ShouldBeTrue();
        validator.Validate(SortingParameters.Ascending("id")).IsValid.ShouldBeFalse();
    }
}

internal sealed record SortingTestReadModel(
    string Name,
    string Email,
    DateTime CreatedAt,
    bool IsActive,
    string Role,
    SortingDepartment Department) : IReadModel;

internal sealed record SortingDepartment(string Name);

internal sealed record EmptySortingReadModel : IReadModel;
