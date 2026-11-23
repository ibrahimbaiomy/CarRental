using CarRental.Core.Common;

namespace CarRental.Core.Tests.Common;

public class ResultAndPagingTests
{
    [Fact]
    public void Failure_carries_error_code_and_has_no_value()
    {
        var result = Result<int>.Failure("Some.Code", "Field");

        Assert.True(result.IsFailure);
        Assert.Equal(new Error("Some.Code", "Field"), result.Errors.Single());
        Assert.Throws<InvalidOperationException>(() => result.Value);
    }

    [Fact]
    public void Success_has_value_and_no_errors()
    {
        Result<string> result = "ok";

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Errors);
        Assert.Equal("ok", result.Value);
    }

    [Fact]
    public void FromFailure_copies_errors()
    {
        var failed = Result.Failure("A");

        var typed = Result<int>.FromFailure(failed);

        Assert.Equal("A", typed.Errors.Single().Code);
    }

    [Theory]
    [InlineData(0, 0, 1, 1, 0)]
    [InlineData(3, 20, 3, 20, 40)]
    [InlineData(2, 500, 2, 100, 100)]
    public void PageRequest_clamps_values(int page, int size, int safePage, int safeSize, int skip)
    {
        var request = new PageRequest(page, size);

        Assert.Equal(safePage, request.SafePage);
        Assert.Equal(safeSize, request.SafePageSize);
        Assert.Equal(skip, request.Skip);
    }

    [Fact]
    public void PagedResult_computes_pages()
    {
        var page = new PagedResult<int>([1, 2], totalCount: 41, page: 2, pageSize: 20);

        Assert.Equal(3, page.TotalPages);
        Assert.True(page.HasPrevious);
        Assert.True(page.HasNext);
    }
}
