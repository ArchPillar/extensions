namespace ArchPillar.Extensions.Operations;

public class OperationStatusExtensionsTests
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(199, false)]
    [InlineData(200, true)]
    [InlineData(204, true)]
    [InlineData(304, true)]
    [InlineData(399, true)]
    [InlineData(400, false)]
    [InlineData(500, false)]
    public void IsSuccess_StatusFrom200Through399_ReturnsTrue(int code, bool expected)
    {
        var status = (OperationStatus)code;

        Assert.Equal(expected, status.IsSuccess());
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(304, false)]
    [InlineData(399, false)]
    [InlineData(400, true)]
    [InlineData(422, true)]
    [InlineData(499, true)]
    [InlineData(500, false)]
    public void IsClientError_StatusFrom400Through499_ReturnsTrue(int code, bool expected)
    {
        var status = (OperationStatus)code;

        Assert.Equal(expected, status.IsClientError());
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(499, false)]
    [InlineData(500, true)]
    [InlineData(503, true)]
    [InlineData(599, true)]
    [InlineData(600, false)]
    public void IsServerError_StatusFrom500Through599_ReturnsTrue(int code, bool expected)
    {
        var status = (OperationStatus)code;

        Assert.Equal(expected, status.IsServerError());
    }

    [Fact]
    public void TypeAndTitle_NotModified_ReturnCanonicalStrings()
    {
        Assert.Equal("not_modified", OperationStatus.NotModified.Type());
        Assert.Equal("Not Modified", OperationStatus.NotModified.Title());
    }
}
