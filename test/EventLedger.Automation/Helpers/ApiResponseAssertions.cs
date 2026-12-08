using System.Net;
using EventLedger.Automation.Clients;
using EventLedger.Automation.Models;
using FluentAssertions;

namespace EventLedger.Automation.Helpers;

/// <summary>
/// Assertion helpers that always attach the full request/response description to the failure message,
/// so a red test explains itself without re-running anything.
/// </summary>
public static class ApiResponseAssertions
{
    public static ApiResponse ShouldHaveStatus(this ApiResponse response, HttpStatusCode expected)
    {
        response.StatusCode.Should().Be(expected, "the response was: {0}", response.Describe());
        return response;
    }

    public static ApiResponse ShouldHaveStatusIn(this ApiResponse response, params HttpStatusCode[] expected)
    {
        expected.Should().Contain(response.StatusCode, "the response was: {0}", response.Describe());
        return response;
    }

    /// <summary>Asserts HTTP status AND the error body: code, non-empty message, traceId, and (optionally) the offending fields.</summary>
    public static ErrorDto ShouldBeError(this ApiResponse response, HttpStatusCode status, string code, params string[] expectedFields)
    {
        response.ShouldHaveStatus(status);
        var error = response.Body<ErrorDto>();
        error.Code.Should().Be(code, "the response was: {0}", response.Describe());
        error.Message.Should().NotBeNullOrWhiteSpace("the response was: {0}", response.Describe());
        error.TraceId.Should().NotBeNullOrWhiteSpace("every error must carry a traceId: {0}", response.Describe());
        if (expectedFields.Length > 0)
        {
            error.Errors.Should().NotBeNull("the response was: {0}", response.Describe());
            error.Errors!.Select(e => e.Field).Should().Contain(expectedFields, "the response was: {0}", response.Describe());
            error.Errors.Should().OnlyContain(e => !string.IsNullOrWhiteSpace(e.Message));
        }
        return error;
    }

    public static ApiResponse ShouldMatchShape(this ApiResponse response, string shapeFile)
    {
        var problems = JsonShape.ValidateFile(response.Content, shapeFile);
        problems.Should().BeEmpty("the body must satisfy contract '{0}'. Response: {1}", shapeFile, response.Describe());
        return response;
    }

    public static ApiResponse ShouldContainNoStackTrace(this ApiResponse response)
    {
        var content = response.Content ?? string.Empty;
        content.Should().NotContain(" at System.", "internal exception details must never leak: {0}", response.Describe());
        content.Should().NotContain("Exception", "internal exception details must never leak: {0}", response.Describe());
        return response;
    }
}
