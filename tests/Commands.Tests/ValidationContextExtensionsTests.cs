using ArchPillar.Extensions.Operations;

namespace ArchPillar.Extensions.Commands.Validation;

public class ValidationContextExtensionsTests
{
    [Fact]
    public void ToFailureResult_FieldlessError_PromotesItsTypeAndDetail()
    {
        var validation = new ValidationContext();
        validation.Require(false, OperationStatus.Forbidden, "not_owner", "Only the owner may do this.");

        OperationFailure? failure = validation.ToFailureResult();

        Assert.NotNull(failure);
        Assert.Equal(OperationStatus.Forbidden, failure.Status);
        Assert.Equal("not_owner", failure.Problem?.Type);
        Assert.Equal("Only the owner may do this.", failure.Problem?.Detail);
        Assert.Null(failure.Problem?.Errors);
    }

    [Theory]
    [InlineData(OperationStatus.Unauthorized, OperationStatus.Forbidden)]
    [InlineData(OperationStatus.Forbidden, OperationStatus.NotFound)]
    [InlineData(OperationStatus.NotFound, OperationStatus.Conflict)]
    [InlineData(OperationStatus.Conflict, OperationStatus.PreconditionFailed)]
    [InlineData(OperationStatus.PreconditionFailed, OperationStatus.BadRequest)]
    [InlineData(OperationStatus.BadRequest, OperationStatus.UnprocessableEntity)]
    [InlineData(OperationStatus.UnprocessableEntity, OperationStatus.Gone)]
    public void ToFailureResult_TwoFieldlessErrors_TheHigherPrecedenceOneDrivesTheProblem(OperationStatus higher, OperationStatus lower)
    {
        var validation = new ValidationContext();
        validation
            .Require(false, lower, "lower", "The lower-precedence error.")
            .Require(false, higher, "higher", "The higher-precedence error.");

        OperationFailure? failure = validation.ToFailureResult();

        Assert.Equal("higher", failure?.Problem?.Type);
        Assert.Equal("The higher-precedence error.", failure?.Problem?.Detail);
    }
}
