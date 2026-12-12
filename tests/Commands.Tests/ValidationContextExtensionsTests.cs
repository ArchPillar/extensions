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

    [Fact]
    public void ToFailureResult_SingleFieldError_TakesItsTypeAndDetailAndListsIt()
    {
        var validation = new ValidationContext();
        validation.AddError("Title", new OperationError("blank", "Title cannot be blank.", OperationStatus.BadRequest));

        OperationFailure? failure = validation.ToFailureResult();

        Assert.NotNull(failure);
        Assert.Equal(OperationStatus.BadRequest, failure.Status);
        Assert.Equal("blank", failure.Problem?.Type);
        Assert.Equal("Title cannot be blank.", failure.Problem?.Detail);
        Assert.NotNull(failure.Problem?.Errors);
        Assert.Equal("blank", Assert.Single(failure.Problem.Errors["Title"]).Type);
    }

    [Fact]
    public void ToFailureResult_SeveralErrors_StatesAGenericProblemListingEveryError()
    {
        var validation = new ValidationContext();
        validation.AddError("Title", new OperationError("blank", "Title cannot be blank.", OperationStatus.BadRequest));
        validation.AddError(null, new OperationError("not_found", "Note not found.", OperationStatus.NotFound));

        OperationFailure? failure = validation.ToFailureResult();

        Assert.NotNull(failure);
        Assert.Equal(OperationStatus.BadRequest, failure.Status);
        Assert.Equal("validation", failure.Problem?.Type);
        Assert.Equal("One or more validation errors occurred.", failure.Problem?.Detail);
        Assert.Null(failure.Problem?.Extensions);
        Assert.NotNull(failure.Problem?.Errors);
        Assert.Equal("blank", Assert.Single(failure.Problem.Errors["Title"]).Type);
        Assert.Equal("not_found", Assert.Single(failure.Problem.Errors[""]).Type);
    }

    [Theory]
    [InlineData(OperationStatus.Forbidden)]
    [InlineData(OperationStatus.Unauthorized)]
    public void ToFailureResult_AccessFailure_DiscardsTheOtherErrors(OperationStatus access)
    {
        var validation = new ValidationContext();
        validation.AddError("Title", new OperationError("blank", "Title cannot be blank.", OperationStatus.BadRequest));
        validation.Require(false, access, "denied", "Access denied.");
        validation.AddError(null, new OperationError("not_found", "Note not found.", OperationStatus.NotFound));

        OperationFailure? failure = validation.ToFailureResult();

        Assert.NotNull(failure);
        Assert.Equal(access, failure.Status);
        Assert.Equal("denied", failure.Problem?.Type);
        Assert.Equal("Access denied.", failure.Problem?.Detail);
        Assert.Null(failure.Problem?.Errors);
    }

    // 401 and 403 win; otherwise the smaller status wins — whatever order the errors were recorded in.
    [Theory]
    [InlineData(OperationStatus.Unauthorized, OperationStatus.Forbidden)]
    [InlineData(OperationStatus.Forbidden, OperationStatus.BadRequest)]
    [InlineData(OperationStatus.Forbidden, OperationStatus.NotFound)]
    [InlineData(OperationStatus.BadRequest, OperationStatus.NotFound)]
    [InlineData(OperationStatus.NotFound, OperationStatus.Conflict)]
    [InlineData(OperationStatus.Conflict, OperationStatus.Gone)]
    [InlineData(OperationStatus.Gone, OperationStatus.PreconditionFailed)]
    [InlineData(OperationStatus.PreconditionFailed, OperationStatus.UnprocessableEntity)]
    [InlineData(OperationStatus.UnprocessableEntity, OperationStatus.TooManyRequests)]
    [InlineData(OperationStatus.TooManyRequests, OperationStatus.InternalServerError)]
    public void ToFailureResult_TwoErrors_TakeTheLeadingStatusInEitherOrder(OperationStatus leading, OperationStatus other)
    {
        var otherFirst = new ValidationContext();
        otherFirst.AddError("A", new OperationError("other", "The other error.", other));
        otherFirst.AddError("B", new OperationError("leading", "The leading error.", leading));

        var leadingFirst = new ValidationContext();
        leadingFirst.AddError("B", new OperationError("leading", "The leading error.", leading));
        leadingFirst.AddError("A", new OperationError("other", "The other error.", other));

        Assert.Equal(leading, otherFirst.ToFailureResult()?.Status);
        Assert.Equal(leading, leadingFirst.ToFailureResult()?.Status);
    }

    [Fact]
    public void ToFailureResult_OnlyUnprocessableEntityErrors_Returns422()
    {
        var validation = new ValidationContext();
        validation.AddError("Start", new OperationError("in_past", "Start is in the past.", OperationStatus.UnprocessableEntity));
        validation.AddError("End", new OperationError("before_start", "End is before start.", OperationStatus.UnprocessableEntity));

        OperationFailure? failure = validation.ToFailureResult();

        Assert.Equal(OperationStatus.UnprocessableEntity, failure?.Status);
    }

    [Fact]
    public void ToFailureResult_OnlyGone_ReturnsGone()
    {
        var validation = new ValidationContext();
        validation.Require(false, OperationStatus.Gone, "archived", "The note was deleted.");

        OperationFailure? failure = validation.ToFailureResult();

        Assert.Equal(OperationStatus.Gone, failure?.Status);
        Assert.Equal("archived", failure?.Problem?.Type);
    }
}
