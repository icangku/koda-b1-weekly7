using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Ewallet.Application.Dtos.Auth;
using Ewallet.Application.Dtos.PaymentMethods;
using Ewallet.Application.Dtos.TopUps;
using Ewallet.Application.Dtos.Transfers;
using Ewallet.Application.Dtos.Wallets;

namespace Ewallet.IntegrationTests;

public class WalletAndTransactionFlowTests(CustomWebApplicationFactory factory) : IClassFixture<CustomWebApplicationFactory>
{
    private async Task<(HttpClient Client, WalletResponse Wallet)> RegisterAndGetWalletAsync(string prefix)
    {
        var client = factory.CreateClient();
        var unique = Guid.NewGuid().ToString("N")[..8];
        var registerRes = await client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest($"{prefix} User", $"{prefix}_{unique}", $"{prefix}_{unique}@test.com", $"0815{unique[..6]}", "Password123!"));
        registerRes.EnsureSuccessStatusCode();

        var auth = await registerRes.Content.ReadFromJsonAsync<ClientAuthResponse>(CustomWebApplicationFactory.JsonOptions);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);

        var wallet = await client.GetFromJsonAsync<WalletResponse>("/api/wallets/me", CustomWebApplicationFactory.JsonOptions);
        return (client, wallet!);
    }

    [Fact]
    public async Task IdorProtection_CustomerACannotReadCustomerBWallet()
    {
        // Arrange
        var (clientA, _) = await RegisterAndGetWalletAsync("custA");
        var (clientB, walletB) = await RegisterAndGetWalletAsync("custB");
        using var _a = clientA;
        using var _b = clientB;

        // Act
        var response = await clientA.GetAsync($"/api/wallets/{walletB.Id}");

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task TopUpConfirmAndTransfer_UpdatesBalancesConsistently_AndIdempotencyPreventsDoubleDeduction()
    {
        // Arrange
        var (clientA, walletA) = await RegisterAndGetWalletAsync("sender");
        var (clientB, walletB) = await RegisterAndGetWalletAsync("receiver");
        using var _a = clientA;
        using var _b = clientB;

        var methods = await clientA.GetFromJsonAsync<List<PaymentMethodResponse>>("/api/payment-methods", CustomWebApplicationFactory.JsonOptions);
        Assert.NotNull(methods);
        Assert.NotEmpty(methods);
        var paymentMethodId = methods[0].Id;

        // Act 1: TopUp + Confirm for Customer A (500,000)
        var topUpRes = await clientA.PostAsJsonAsync("/api/topups", new CreateTopUpRequest(walletA.Id, paymentMethodId, 500_000m));
        Assert.Equal(HttpStatusCode.Created, topUpRes.StatusCode);
        var topUp = await topUpRes.Content.ReadFromJsonAsync<TopUpResponse>(CustomWebApplicationFactory.JsonOptions);

        var confirmRes = await clientA.PostAsync($"/api/topups/{topUp!.Id}/confirm", null);
        Assert.Equal(HttpStatusCode.OK, confirmRes.StatusCode);

        // Act 2: Transfer 150,000 from A to B with IdempotencyKey
        var transferReq = new TransferRequest(walletA.Id, walletB.WalletNumber, 150_000m, "Test transfer", null, "idem-int-001");
        var transferRes1 = await clientA.PostAsJsonAsync("/api/transfers", transferReq);
        var transferRes2 = await clientA.PostAsJsonAsync("/api/transfers", transferReq);

        // Assert
        Assert.Equal(HttpStatusCode.Created, transferRes1.StatusCode);
        Assert.Equal(HttpStatusCode.Created, transferRes2.StatusCode);

        var trx1 = await transferRes1.Content.ReadFromJsonAsync<TransferResponse>(CustomWebApplicationFactory.JsonOptions);
        var trx2 = await transferRes2.Content.ReadFromJsonAsync<TransferResponse>(CustomWebApplicationFactory.JsonOptions);
        Assert.Equal(trx1!.TransactionId, trx2!.TransactionId);
        Assert.Equal(trx1.ReferenceNo, trx2.ReferenceNo);

        var updatedWalletA = await clientA.GetFromJsonAsync<WalletResponse>("/api/wallets/me", CustomWebApplicationFactory.JsonOptions);
        var updatedWalletB = await clientB.GetFromJsonAsync<WalletResponse>("/api/wallets/me", CustomWebApplicationFactory.JsonOptions);

        Assert.Equal(350_000m, updatedWalletA!.Balance);
        Assert.Equal(150_000m, updatedWalletB!.Balance);
    }
}
