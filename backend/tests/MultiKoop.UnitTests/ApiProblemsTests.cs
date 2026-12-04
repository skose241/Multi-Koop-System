using Microsoft.AspNetCore.Mvc;
using MultiKoop.Api.Common.Errors;

namespace MultiKoop.UnitTests;

public class ApiProblemsTests
{
    [Fact]
    public void Validation_exception_maps_to_400_with_field_errors_and_code()
    {
        var ex = new RequestValidationException(new Dictionary<string, string[]> { ["tc"] = ["Geçersiz."] });
        var problem = Assert.IsType<ValidationProblemDetails>(ApiProblems.FromException(ex));

        Assert.Equal(400, problem.Status);
        Assert.Equal(ApiErrorCodes.ValidationFailed, problem.Extensions["code"]);
        Assert.Equal(["Geçersiz."], problem.Errors["tc"]);
    }

    [Fact]
    public void Api_exception_keeps_code_status_and_message()
    {
        var problem = ApiProblems.FromException(new ApiException(ApiErrorCodes.Conflict, "Kayıt zaten var.", 409));
        Assert.Equal(409, problem.Status);
        Assert.Equal("Kayıt zaten var.", problem.Detail);
        Assert.Equal(ApiErrorCodes.Conflict, problem.Extensions["code"]);
    }

    [Fact]
    public void Unexpected_exception_maps_to_500_without_leaking_details()
    {
        var problem = ApiProblems.FromException(new InvalidOperationException("gizli ayrıntı"));
        Assert.Equal(500, problem.Status);
        Assert.Equal(ApiErrorCodes.InternalError, problem.Extensions["code"]);
        Assert.DoesNotContain("gizli", problem.Detail);
    }

    [Theory]
    [InlineData(404, ApiErrorCodes.NotFound)]
    [InlineData(401, ApiErrorCodes.Unauthorized)]
    [InlineData(403, ApiErrorCodes.Forbidden)]
    public void Status_codes_map_to_error_codes(int status, string code) =>
        Assert.Equal(code, ApiProblems.CodeForStatus(status));
}
