namespace ArchPillar.Extensions.Operations;

public class WithResultTests
{
    [Fact]
    public void WithResult_SameType_ReturnsTheSameInstance()
    {
        OperationResult result = OperationResult.Created(42);

        OperationResult<int> typed = result.WithResult<int>();

        Assert.Same(result, typed);
    }

    [Fact]
    public void WithResult_FailureOfAnotherType_KeepsStatusProblemAndException()
    {
        var cause = new InvalidOperationException("boom");
        var failure = new OperationResult<string>
        {
            Status = OperationStatus.Conflict,
            Problem = new OperationProblem { Type = "conflict", Title = "Conflict", Detail = "Already archived." },
            Exception = cause,
        };

        OperationResult<int> typed = failure.WithResult<int>();

        Assert.Equal(OperationStatus.Conflict, typed.Status);
        Assert.Same(failure.Problem, typed.Problem);
        Assert.Same(cause, typed.Exception);
        Assert.Equal(default, typed.Value);
    }

    [Fact]
    public void WithResult_PlainFailure_Converts()
    {
        var failure = new OperationResult { Status = OperationStatus.Forbidden };

        OperationResult<int> typed = failure.WithResult<int>();

        Assert.Equal(OperationStatus.Forbidden, typed.Status);
        Assert.True(typed.IsFailure);
    }

    [Fact]
    public void WithResult_SuccessOfAnotherType_Throws()
    {
        OperationResult result = OperationResult.Ok("text");

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => result.WithResult<int>());

        Assert.Contains("OperationResult<String>", exception.Message, StringComparison.Ordinal);
        Assert.Contains("OperationResult<Int32>", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WithResult_PlainSuccess_Throws()
    {
        var result = OperationResult.NoContent();

        Assert.Throws<InvalidOperationException>(() => result.WithResult<int>());
    }

    [Fact]
    public void WithResult_SuccessfulNotModified_Throws()
    {
        var result = OperationResult.NotModified();

        Assert.Throws<InvalidOperationException>(() => result.WithResult<int>());
    }
}
