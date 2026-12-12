using ArchPillar.Extensions.Operations;

namespace ArchPillar.Extensions.Commands.Validation;

public class ValidationContextTests
{
    [Theory]
    [InlineData(OperationStatus.None)]
    [InlineData(OperationStatus.Ok)]
    [InlineData(OperationStatus.NoContent)]
    [InlineData(OperationStatus.NotModified)]
    [InlineData((OperationStatus)399)]
    [InlineData((OperationStatus)600)]
    public void AddError_NotAnErrorStatus_Throws(OperationStatus status)
    {
        var validation = new ValidationContext();

        ArgumentException ex = Assert.Throws<ArgumentException>(() => validation.AddError("Title", new OperationError("odd", "Not a failure.", status)));

        Assert.Equal("error", ex.ParamName);
        Assert.False(validation.HasErrors);
    }

    [Fact]
    public void AddError_BadRequest_Records()
    {
        var validation = new ValidationContext();

        validation.AddError("Title", new OperationError("blank", "Title cannot be blank.", OperationStatus.BadRequest));

        ValidationEntry entry = Assert.Single(validation.Entries);
        Assert.Equal("Title", entry.Field);
    }
}
