using Ewallet.Application.Dtos.Common;
using Ewallet.Application.Dtos.History;
using Ewallet.Application.Dtos.Wallets;
using Ewallet.Application.Exceptions;
using Ewallet.Application.Interfaces;
using Ewallet.Application.Services;
using Ewallet.Domain.Entities;
using Moq;

namespace Ewallet.Tests;

public class WalletServiceTests
{
    private readonly Mock<IWalletRepository> _wallets = new();
    private readonly Mock<ITransactionRepository> _transactions = new();
    private readonly Mock<IWalletMutationRepository> _mutations = new();
    private readonly Mock<ICurrentUser> _currentUser = new();
    private readonly Mock<ICacheService> _cache = new();
    private readonly WalletService _sut;

    public WalletServiceTests()
    {
        _sut = new WalletService(_wallets.Object, _transactions.Object, _mutations.Object, _currentUser.Object, _cache.Object);
    }

    [Fact]
    public async Task GetInfoAsync_OwnerAccessesOwnWallet_ReturnsWalletResponse()
    {
        // Arrange
        _currentUser.SetupGet(c => c.IsAdmin).Returns(false);
        _currentUser.SetupGet(c => c.UserId).Returns(10);

        var wallet = new Wallet { Id = 1, UserId = 10, WalletNumber = "EW1000000010" };
        var expected = new WalletResponse(1, "EW1000000010", 10, "budi", "Budi", 100_000m, WalletStatus.Active, "AAAA", DateTime.UtcNow, null);

        _wallets.Setup(w => w.GetByIdAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync(wallet);
        _wallets.Setup(w => w.GetInfoAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync(expected);

        // Act
        var result = await _sut.GetInfoAsync(1);

        // Assert
        Assert.Equal(expected.Id, result.Id);
        Assert.Equal(expected.WalletNumber, result.WalletNumber);
    }

    [Fact]
    public async Task GetInfoAsync_NonAdminAccessesOtherWallet_ThrowsUnauthorizedException()
    {
        // Arrange
        _currentUser.SetupGet(c => c.IsAdmin).Returns(false);
        _currentUser.SetupGet(c => c.UserId).Returns(10);

        var otherWallet = new Wallet { Id = 2, UserId = 20, WalletNumber = "EW1000000020" };
        _wallets.Setup(w => w.GetByIdAsync(2, It.IsAny<CancellationToken>())).ReturnsAsync(otherWallet);

        // Act & Assert
        await Assert.ThrowsAsync<UnauthorizedException>(() => _sut.GetInfoAsync(2));
    }

    [Fact]
    public async Task GetTransactionsAsync_NonAdminAccessesOtherWallet_ThrowsUnauthorizedException()
    {
        // Arrange
        _currentUser.SetupGet(c => c.IsAdmin).Returns(false);
        _currentUser.SetupGet(c => c.UserId).Returns(10);

        var otherWallet = new Wallet { Id = 2, UserId = 20, WalletNumber = "EW1000000020" };
        _wallets.Setup(w => w.GetByIdAsync(2, It.IsAny<CancellationToken>())).ReturnsAsync(otherWallet);

        // Act & Assert
        await Assert.ThrowsAsync<UnauthorizedException>(() => _sut.GetTransactionsAsync(2, new HistoryQuery()));
    }

    [Fact]
    public async Task GetInfoAsync_AdminAccessesAnyWallet_ReturnsWalletResponse()
    {
        // Arrange
        _currentUser.SetupGet(c => c.IsAdmin).Returns(true);
        _currentUser.SetupGet(c => c.UserId).Returns(1);

        var expected = new WalletResponse(2, "EW1000000020", 20, "siti", "Siti", 250_000m, WalletStatus.Active, "AAAA", DateTime.UtcNow, null);
        _wallets.Setup(w => w.GetInfoAsync(2, It.IsAny<CancellationToken>())).ReturnsAsync(expected);

        // Act
        var result = await _sut.GetInfoAsync(2);

        // Assert
        Assert.Equal(2, result.Id);
        Assert.Equal(250_000m, result.Balance);
    }

    [Fact]
    public async Task GetInfoAsync_CacheHit_ReturnsCachedWalletWithoutCallingGetInfo()
    {
        // Arrange
        _currentUser.SetupGet(c => c.IsAdmin).Returns(true);
        var cached = new WalletResponse(1, "EW1000000010", 10, "budi", "Budi", 300_000m, WalletStatus.Active, "AAAA", DateTime.UtcNow, null);
        _cache.Setup(c => c.GetAsync<WalletResponse>("wallet:info:1", It.IsAny<CancellationToken>())).ReturnsAsync(cached);

        // Act
        var result = await _sut.GetInfoAsync(1);

        // Assert
        Assert.Equal(300_000m, result.Balance);
        _wallets.Verify(w => w.GetInfoAsync(It.IsAny<long>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
