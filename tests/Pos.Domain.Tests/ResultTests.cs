using Pos.Domain.Common;

namespace Pos.Domain.Tests;

public class ResultTests
{
    private static readonly Error Failure = new(ErrorCode.OrderNotOpen, "Closed.");

    [Fact]
    public void Ok_NoData_IsSuccessWithNoError()
    {
        var result = Result.Ok();

        Assert.True(result.IsSuccess);
        Assert.Null(result.Error);
    }

    [Fact]
    public void Ok_WithData_HasTheDataAndNoError()
    {
        var result = Result.Ok(5);

        Assert.True(result.IsSuccess);
        Assert.Equal(5, result.Data);
        Assert.Null(result.Error);
    }

    [Fact]
    public void Ok_NullData_IsSuccess()
    {
        var result = Result.Ok<string?>(null);

        Assert.True(result.IsSuccess);
        Assert.Null(result.Data);
        Assert.Null(result.Error);
    }

    [Fact]
    public void Fail_NoDataType_HasTheError()
    {
        var result = Result.Fail(Failure);

        Assert.False(result.IsSuccess);
        Assert.Equal(Failure, result.Error);
    }

    [Fact]
    public void Fail_WithDataType_HasTheErrorAndNoData()
    {
        var result = Result.Fail<string>(Failure);

        Assert.False(result.IsSuccess);
        Assert.Equal(Failure, result.Error);
        Assert.Null(result.Data);
    }
}
