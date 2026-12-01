using Ewallet.Application.Dtos.PaymentMethods;
using Ewallet.Application.Interfaces;
using Ewallet.Application.Services;
using Moq;

namespace Ewallet.Tests;

public class PaymentMethodServiceTests
{
    private readonly Mock<IPaymentMethodRepository> _repo = new();
    private readonly Mock<ICacheService> _cache = new();
    private readonly PaymentMethodService _sut;

    public PaymentMethodServiceTests()
    {
        _sut = new PaymentMethodService(_repo.Object, _cache.Object);
    }

    [Fact]
    public async Task GetActiveAsync_CacheHit_ReturnsCachedWithoutCallingRepository()
    {
        // Arrange
        var cached = new List<PaymentMethodResponse>
        {
            new(1, "QRIS", "QRIS", "Simulated QRIS")
        };
        _cache.Setup(c => c.GetAsync<List<PaymentMethodResponse>>("payment-methods:active", It.IsAny<CancellationToken>()))
            .ReturnsAsync(cached);

        // Act
        var result = await _sut.GetActiveAsync();

        // Assert
        Assert.Single(result);
        Assert.Equal("QRIS", result[0].Code);
        _repo.Verify(r => r.GetActiveAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetActiveAsync_CacheMiss_FetchesFromRepositoryAndSetsCache()
    {
        // Arrange
        var dbItems = new List<PaymentMethodResponse>
        {
            new(1, "BANK_TRANSFER", "Bank Transfer", "Simulated Bank"),
            new(2, "QRIS", "QRIS", "Simulated QRIS")
        };
        _cache.Setup(c => c.GetAsync<List<PaymentMethodResponse>>("payment-methods:active", It.IsAny<CancellationToken>()))
            .ReturnsAsync((List<PaymentMethodResponse>?)null);
        _repo.Setup(r => r.GetActiveAsync(It.IsAny<CancellationToken>())).ReturnsAsync(dbItems);

        // Act
        var result = await _sut.GetActiveAsync();

        // Assert
        Assert.Equal(2, result.Count);
        _repo.Verify(r => r.GetActiveAsync(It.IsAny<CancellationToken>()), Times.Once);
        _cache.Verify(c => c.SetAsync("payment-methods:active", dbItems, It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()), Times.Once);
    }
}
