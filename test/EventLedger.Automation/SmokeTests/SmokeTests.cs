using EventLedger.Automation.Helpers;
using EventLedger.Automation.Models;
using EventLedger.Automation.Tests;
using FluentAssertions;

namespace EventLedger.Automation.SmokeTests;

/// <summary>Fast "is the environment alive and documented?" checks. Run first with: --filter TestCategory=Smoke</summary>
[TestClass]
[TestCategory("Smoke")]
public class SmokeTests : ApiTestBase
{
    [TestMethod]
    public async Task Gateway_Health_ReturnsHealthy()
    {
        // Arrange / Act
        var response = await Gateway.GetHealthAsync();

        // Assert
        response.ShouldHaveStatus(System.Net.HttpStatusCode.OK).ShouldMatchShape("health-response.json");
        response.Body<HealthDto>().Service.Should().Be("event-gateway");
        response.Body<HealthDto>().Status.Should().Be("Healthy");
    }

    [TestMethod]
    public async Task AccountService_Health_ReturnsHealthy()
    {
        // Arrange / Act
        var response = await Accounts.GetHealthAsync();

        // Assert
        response.ShouldHaveStatus(System.Net.HttpStatusCode.OK).ShouldMatchShape("health-response.json");
        response.Body<HealthDto>().Service.Should().Be("account-service");
    }

    [TestMethod]
    public async Task Gateway_Swagger_DocumentsAllEndpoints()
    {
        // Arrange / Act
        var response = await Gateway.GetSwaggerAsync();

        // Assert
        response.ShouldHaveStatus(System.Net.HttpStatusCode.OK);
        var paths = response.JsonBody().GetProperty("paths").EnumerateObject().Select(p => p.Name).ToList();
        paths.Should().Contain(["/events", "/events/{id}", "/accounts/{accountId}/balance", "/health"]);
    }

    [TestMethod]
    public async Task AccountService_Swagger_DocumentsAllEndpoints()
    {
        // Arrange / Act
        var response = await Accounts.GetSwaggerAsync();

        // Assert
        response.ShouldHaveStatus(System.Net.HttpStatusCode.OK);
        var paths = response.JsonBody().GetProperty("paths").EnumerateObject().Select(p => p.Name).ToList();
        paths.Should().Contain(["/accounts/{accountId}/transactions", "/accounts/{accountId}/balance", "/accounts/{accountId}", "/health"]);
    }

    [TestMethod]
    public async Task AccountService_TestSupportEndpoints_AreEnabledInTheTestEnvironment()
    {
        // Arrange / Act
        var response = await Accounts.GetRecordedRequestsAsync("smoke-check");

        // Assert
        response.ShouldHaveStatus(System.Net.HttpStatusCode.OK);
    }

    [TestMethod]
    public async Task Gateway_CircuitAdminEndpoint_IsEnabledInTheTestEnvironment()
    {
        // Arrange / Act
        var response = await Gateway.GetCircuitAsync();

        // Assert
        response.ShouldHaveStatus(System.Net.HttpStatusCode.OK);
    }
}
