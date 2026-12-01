using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Ewallet.Application.Dtos.Auth;
using Ewallet.Application.Dtos.Wallets;

namespace Ewallet.IntegrationTests;

public class AuthAndRbacTests(CustomWebApplicationFactory factory) : IClassFixture<CustomWebApplicationFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task HealthEndpoint_ReturnsOkWithCorrelationIdHeader()
    {
        // Arrange & Act
        var response = await _client.GetAsync("/health");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.Contains("X-Correlation-ID"));
    }

    [Fact]
    public async Task Register_NewCustomer_CreatesWalletWithZeroBalance()
    {
        // Arrange
        var unique = Guid.NewGuid().ToString("N")[..8];
        var request = new RegisterRequest("Budi Test", $"budi_{unique}", $"budi_{unique}@test.com", $"0812{unique[..6]}", "Password123!");

        // Act
        var registerRes = await _client.PostAsJsonAsync("/api/auth/register", request);
        var auth = await registerRes.Content.ReadFromJsonAsync<ClientAuthResponse>(CustomWebApplicationFactory.JsonOptions);

        // Assert
        Assert.Equal(HttpStatusCode.Created, registerRes.StatusCode);
        Assert.NotNull(auth);
        Assert.False(string.IsNullOrWhiteSpace(auth.AccessToken));

        using var authedClient = factory.CreateClient();
        authedClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        var wallet = await authedClient.GetFromJsonAsync<WalletResponse>("/api/wallets/me", CustomWebApplicationFactory.JsonOptions);

        Assert.NotNull(wallet);
        Assert.Equal(0m, wallet.Balance);
    }

    [Fact]
    public async Task Login_ValidAdminCredentials_ReturnsJwtToken()
    {
        // Arrange
        var request = new LoginRequest("admin@test.com", "Admin123!");

        // Act
        var response = await _client.PostAsJsonAsync("/api/auth/login", request);
        var auth = await response.Content.ReadFromJsonAsync<ClientAuthResponse>(CustomWebApplicationFactory.JsonOptions);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(auth);
        Assert.False(string.IsNullOrWhiteSpace(auth.AccessToken));
        Assert.Contains("ADMIN", auth.User.Roles);
    }

    [Fact]
    public async Task ProtectedEndpoint_WithoutToken_ReturnsUnauthorized()
    {
        // Arrange & Act
        var response = await _client.GetAsync("/api/wallets/me");

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task AdminEndpoints_AccessedByCustomer_ReturnsForbidden()
    {
        // Arrange
        var unique = Guid.NewGuid().ToString("N")[..8];
        var registerRes = await _client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest("Cust Rbac", $"cust_{unique}", $"cust_{unique}@test.com", $"0813{unique[..6]}", "Password123!"));
        var auth = await registerRes.Content.ReadFromJsonAsync<ClientAuthResponse>(CustomWebApplicationFactory.JsonOptions);

        using var customerClient = factory.CreateClient();
        customerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);

        // Act
        var usersRes = await customerClient.GetAsync("/api/users");
        var auditRes = await customerClient.GetAsync("/api/audit-logs");

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, usersRes.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, auditRes.StatusCode);
    }

    [Fact]
    public async Task AdminEndpoints_AccessedByAdmin_ReturnsOk()
    {
        // Arrange
        var loginRes = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest("admin@test.com", "Admin123!"));
        var auth = await loginRes.Content.ReadFromJsonAsync<ClientAuthResponse>(CustomWebApplicationFactory.JsonOptions);

        using var adminClient = factory.CreateClient();
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);

        // Act
        var usersRes = await adminClient.GetAsync("/api/users");
        var auditRes = await adminClient.GetAsync("/api/audit-logs");

        // Assert
        Assert.Equal(HttpStatusCode.OK, usersRes.StatusCode);
        Assert.Equal(HttpStatusCode.OK, auditRes.StatusCode);
    }

    [Fact]
    public async Task NonExistentWallet_TriggersGlobalExceptionMiddleware_ReturnsStructuredNotFound()
    {
        // Arrange
        var unique = Guid.NewGuid().ToString("N")[..8];
        var registerRes = await _client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest("Cust 404", $"cust404_{unique}", $"cust404_{unique}@test.com", $"0814{unique[..6]}", "Password123!"));
        var auth = await registerRes.Content.ReadFromJsonAsync<ClientAuthResponse>(CustomWebApplicationFactory.JsonOptions);

        using var customerClient = factory.CreateClient();
        customerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);

        // Act
        var response = await customerClient.GetAsync("/api/wallets/999999");
        var body = await response.Content.ReadAsStringAsync();

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("correlationId", body);
        Assert.Contains("error", body);
    }
}
