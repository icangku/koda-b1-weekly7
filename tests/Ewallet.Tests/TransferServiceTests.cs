using Ewallet.Application.Dtos.Transfers;
using Ewallet.Application.Exceptions;
using Ewallet.Application.Interfaces;
using Ewallet.Application.Services;
using Ewallet.Domain.Entities;
using Microsoft.Extensions.Logging;
using Moq;

namespace Ewallet.Tests;

public class TransferServiceTests
{
    private readonly Mock<IWalletRepository> _wallets = new();
    private readonly Mock<IUserRepository> _users = new();
    private readonly Mock<ITransactionRepository> _transactions = new();
    private readonly Mock<IAuditLogService> _audit = new();
    private readonly Mock<IUnitOfWork> _uow = new();
    private readonly Mock<IDbTransaction> _dbTx = new();
    private readonly Mock<ICacheService> _cache = new();
    private readonly Mock<ILogger<TransferService>> _logger = new();
    private readonly TransferService _sut;

    public TransferServiceTests()
    {
        _uow.Setup(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(_dbTx.Object);
        _sut = new TransferService(
            _wallets.Object,
            _users.Object,
            _transactions.Object,
            _audit.Object,
            _uow.Object,
            _cache.Object,
            _logger.Object);
    }

    private static Wallet CreateWallet(long id, long userId, string number, decimal balance, WalletStatus status = WalletStatus.Active) => new()
    {
        Id = id,
        UserId = userId,
        WalletNumber = number,
        Balance = balance,
        Status = status,
        RowVersion = new byte[8]
    };

    [Fact]
    public async Task TransferAsync_ValidRequest_UpdatesBalancesAndRecordsMutations()
    {
        // Arrange
        var sender = CreateWallet(1, 10, "EW1000000010", 500_000m);
        var receiver = CreateWallet(2, 20, "EW1000000020", 100_000m);
        Transaction? addedTrx = null;

        _wallets.Setup(w => w.GetByIdAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync(sender);
        _wallets.Setup(w => w.GetByWalletNumberAsync("EW1000000020", It.IsAny<CancellationToken>())).ReturnsAsync(receiver);
        _users.Setup(u => u.GetStatusByIdAsync(10, It.IsAny<CancellationToken>())).ReturnsAsync(UserStatus.Active);
        _users.Setup(u => u.GetStatusByIdAsync(20, It.IsAny<CancellationToken>())).ReturnsAsync(UserStatus.Active);
        _transactions.Setup(t => t.Add(It.IsAny<Transaction>())).Callback<Transaction>(t => addedTrx = t);

        var request = new TransferRequest(1, "EW1000000020", 150_000m, "Bayar makan", null);

        // Act
        var result = await _sut.TransferAsync(request);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(350_000m, sender.Balance);
        Assert.Equal(250_000m, receiver.Balance);
        Assert.Equal(500_000m, result.Value.SenderBalanceBefore);
        Assert.Equal(350_000m, result.Value.SenderBalanceAfter);
        Assert.NotNull(addedTrx);
        Assert.Equal(2, addedTrx.Mutations.Count);
        Assert.Contains(addedTrx.Mutations, m => m.WalletId == 1 && m.Direction == MutationDirection.Out && m.Amount == 150_000m);
        Assert.Contains(addedTrx.Mutations, m => m.WalletId == 2 && m.Direction == MutationDirection.In && m.Amount == 150_000m);
        _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
        _dbTx.Verify(t => t.CommitAsync(It.IsAny<CancellationToken>()), Times.Once);
        _cache.Verify(c => c.RemoveAsync("wallet:info:1", It.IsAny<CancellationToken>()), Times.Once);
        _cache.Verify(c => c.RemoveAsync("wallet:info:2", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task TransferAsync_InsufficientBalance_ReturnsFailureResult()
    {
        // Arrange
        var sender = CreateWallet(1, 10, "EW1000000010", 50_000m);
        var receiver = CreateWallet(2, 20, "EW1000000020", 100_000m);

        _wallets.Setup(w => w.GetByIdAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync(sender);
        _wallets.Setup(w => w.GetByWalletNumberAsync("EW1000000020", It.IsAny<CancellationToken>())).ReturnsAsync(receiver);
        _users.Setup(u => u.GetStatusByIdAsync(It.IsAny<long>(), It.IsAny<CancellationToken>())).ReturnsAsync(UserStatus.Active);

        var request = new TransferRequest(1, "EW1000000020", 100_000m, null, null);

        // Act
        var result = await _sut.TransferAsync(request);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.Equal("INSUFFICIENT_BALANCE", result.Error?.Code);
        Assert.Equal(50_000m, sender.Balance);
        _transactions.Verify(t => t.Add(It.IsAny<Transaction>()), Times.Never);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1000)]
    [InlineData(100.123)]
    public async Task TransferAsync_InvalidAmount_ThrowsInvalidAmountException(decimal amount)
    {
        // Arrange
        var sender = CreateWallet(1, 10, "EW1000000010", 500_000m);
        var receiver = CreateWallet(2, 20, "EW1000000020", 100_000m);

        _wallets.Setup(w => w.GetByIdAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync(sender);
        _wallets.Setup(w => w.GetByWalletNumberAsync("EW1000000020", It.IsAny<CancellationToken>())).ReturnsAsync(receiver);
        _users.Setup(u => u.GetStatusByIdAsync(It.IsAny<long>(), It.IsAny<CancellationToken>())).ReturnsAsync(UserStatus.Active);

        var request = new TransferRequest(1, "EW1000000020", amount, null, null);

        // Act & Assert
        await Assert.ThrowsAsync<InvalidAmountException>(() => _sut.TransferAsync(request));
    }

    [Fact]
    public async Task TransferAsync_SelfTransfer_ThrowsSelfTransferException()
    {
        // Arrange
        var sender = CreateWallet(1, 10, "EW1000000010", 500_000m);

        _wallets.Setup(w => w.GetByIdAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync(sender);
        _wallets.Setup(w => w.GetByWalletNumberAsync("EW1000000010", It.IsAny<CancellationToken>())).ReturnsAsync(sender);

        var request = new TransferRequest(1, "EW1000000010", 50_000m, null, null);

        // Act & Assert
        await Assert.ThrowsAsync<SelfTransferException>(() => _sut.TransferAsync(request));
    }

    [Fact]
    public async Task TransferAsync_SenderNotFound_ThrowsWalletNotFoundException()
    {
        // Arrange
        _wallets.Setup(w => w.GetByIdAsync(99, It.IsAny<CancellationToken>())).ReturnsAsync((Wallet?)null);
        var request = new TransferRequest(99, "EW1000000020", 50_000m, null, null);

        // Act & Assert
        await Assert.ThrowsAsync<WalletNotFoundException>(() => _sut.TransferAsync(request));
    }

    [Fact]
    public async Task TransferAsync_ReceiverNotFound_ThrowsWalletNotFoundException()
    {
        // Arrange
        var sender = CreateWallet(1, 10, "EW1000000010", 500_000m);
        _wallets.Setup(w => w.GetByIdAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync(sender);
        _wallets.Setup(w => w.GetByWalletNumberAsync("EW9999999999", It.IsAny<CancellationToken>())).ReturnsAsync((Wallet?)null);

        var request = new TransferRequest(1, "EW9999999999", 50_000m, null, null);

        // Act & Assert
        await Assert.ThrowsAsync<WalletNotFoundException>(() => _sut.TransferAsync(request));
    }

    [Fact]
    public async Task TransferAsync_InactiveWalletOrSuspendedUser_ThrowsWalletInactiveException()
    {
        // Arrange
        var sender = CreateWallet(1, 10, "EW1000000010", 500_000m, WalletStatus.Frozen);
        var receiver = CreateWallet(2, 20, "EW1000000020", 100_000m);

        _wallets.Setup(w => w.GetByIdAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync(sender);
        _wallets.Setup(w => w.GetByWalletNumberAsync("EW1000000020", It.IsAny<CancellationToken>())).ReturnsAsync(receiver);
        _users.Setup(u => u.GetStatusByIdAsync(It.IsAny<long>(), It.IsAny<CancellationToken>())).ReturnsAsync(UserStatus.Active);

        var request = new TransferRequest(1, "EW1000000020", 50_000m, null, null);

        // Act & Assert
        await Assert.ThrowsAsync<WalletInactiveException>(() => _sut.TransferAsync(request));
    }

    [Fact]
    public async Task TransferAsync_SuspendedUser_ThrowsWalletInactiveException()
    {
        // Arrange
        var sender = CreateWallet(1, 10, "EW1000000010", 500_000m);
        var receiver = CreateWallet(2, 20, "EW1000000020", 100_000m);

        _wallets.Setup(w => w.GetByIdAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync(sender);
        _wallets.Setup(w => w.GetByWalletNumberAsync("EW1000000020", It.IsAny<CancellationToken>())).ReturnsAsync(receiver);
        _users.Setup(u => u.GetStatusByIdAsync(10, It.IsAny<CancellationToken>())).ReturnsAsync(UserStatus.Suspended);
        _users.Setup(u => u.GetStatusByIdAsync(20, It.IsAny<CancellationToken>())).ReturnsAsync(UserStatus.Active);

        var request = new TransferRequest(1, "EW1000000020", 50_000m, null, null);

        // Act & Assert
        await Assert.ThrowsAsync<WalletInactiveException>(() => _sut.TransferAsync(request));
    }

    [Fact]
    public async Task TransferAsync_DuplicateIdempotencyKey_ReturnsExistingTransactionWithoutDeductingBalance()
    {
        // Arrange
        var sender = CreateWallet(1, 10, "EW1000000010", 400_000m);
        var receiver = CreateWallet(2, 20, "EW1000000020", 200_000m);
        var existingTrx = new Transaction
        {
            Id = 77,
            ReferenceNo = "TRF-EXISTING-001",
            SenderWalletId = 1,
            ReceiverWalletId = 2,
            Amount = 100_000m,
            Status = TransactionStatus.Success,
            IdempotencyKey = "idem-123",
            CreatedAtUtc = DateTime.UtcNow.AddMinutes(-1),
            CompletedAtUtc = DateTime.UtcNow.AddMinutes(-1)
        };

        _wallets.Setup(w => w.GetByIdAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync(sender);
        _wallets.Setup(w => w.GetByWalletNumberAsync("EW1000000020", It.IsAny<CancellationToken>())).ReturnsAsync(receiver);
        _users.Setup(u => u.GetStatusByIdAsync(It.IsAny<long>(), It.IsAny<CancellationToken>())).ReturnsAsync(UserStatus.Active);
        _transactions.Setup(t => t.GetByIdempotencyKeyAsync(1, "idem-123", It.IsAny<CancellationToken>())).ReturnsAsync(existingTrx);

        var request = new TransferRequest(1, "EW1000000020", 100_000m, null, null, "idem-123");

        // Act
        var result = await _sut.TransferAsync(request);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(77, result.Value!.TransactionId);
        Assert.Equal("TRF-EXISTING-001", result.Value.ReferenceNo);
        Assert.Equal(400_000m, sender.Balance);
        Assert.Equal(200_000m, receiver.Balance);
        _transactions.Verify(t => t.Add(It.IsAny<Transaction>()), Times.Never);
        _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }
}
