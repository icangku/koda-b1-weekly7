using Ewallet.Application.Dtos.TopUps;
using Ewallet.Application.Exceptions;
using Ewallet.Application.Interfaces;
using Ewallet.Application.Services;
using Ewallet.Domain.Entities;
using Microsoft.Extensions.Logging;
using Moq;

namespace Ewallet.Tests;

public class TopUpServiceTests
{
    private readonly Mock<IWalletRepository> _wallets = new();
    private readonly Mock<IUserRepository> _users = new();
    private readonly Mock<IPaymentMethodRepository> _paymentMethods = new();
    private readonly Mock<ITransactionRepository> _transactions = new();
    private readonly Mock<ITopUpRequestRepository> _topUps = new();
    private readonly Mock<IWalletMutationRepository> _mutations = new();
    private readonly Mock<IAuditLogService> _audit = new();
    private readonly Mock<IUnitOfWork> _uow = new();
    private readonly Mock<IDbTransaction> _dbTx = new();
    private readonly Mock<ICurrentUser> _currentUser = new();
    private readonly Mock<ICacheService> _cache = new();
    private readonly Mock<ILogger<TopUpService>> _logger = new();
    private readonly TopUpService _sut;

    public TopUpServiceTests()
    {
        _uow.Setup(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(_dbTx.Object);
        _currentUser.SetupGet(c => c.UserId).Returns(10);
        _currentUser.SetupGet(c => c.IsAdmin).Returns(false);

        _sut = new TopUpService(
            _wallets.Object,
            _users.Object,
            _paymentMethods.Object,
            _transactions.Object,
            _topUps.Object,
            _mutations.Object,
            _audit.Object,
            _uow.Object,
            _currentUser.Object,
            _cache.Object,
            _logger.Object);
    }

    [Fact]
    public async Task RequestAsync_ValidRequest_CreatesPendingTopUp()
    {
        // Arrange
        var wallet = new Wallet { Id = 1, UserId = 10, WalletNumber = "EW1000000010", Balance = 50_000m, Status = WalletStatus.Active };
        var method = new PaymentMethod { Id = 1, Code = "QRIS", Name = "QRIS", IsActive = true };

        _wallets.Setup(w => w.GetByUserIdAsync(10, It.IsAny<CancellationToken>())).ReturnsAsync(wallet);
        _users.Setup(u => u.GetStatusByIdAsync(10, It.IsAny<CancellationToken>())).ReturnsAsync(UserStatus.Active);
        _paymentMethods.Setup(p => p.GetActiveByIdAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync(method);

        var request = new CreateTopUpRequest(1, 1, 200_000m, "topup-key-1");

        // Act
        var response = await _sut.RequestAsync(request);

        // Assert
        Assert.Equal(TopUpStatus.Pending, response.Status);
        Assert.Equal(TransactionStatus.Pending, response.TransactionStatus);
        Assert.Equal(200_000m, response.Amount);
        Assert.Equal("QRIS", response.PaymentMethodCode);
        _transactions.Verify(t => t.Add(It.IsAny<Transaction>()), Times.Once);
        _topUps.Verify(t => t.Add(It.Is<TopUpRequest>(r => r.IdempotencyKey == "topup-key-1")), Times.Once);
        _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
        _dbTx.Verify(t => t.CommitAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RequestAsync_DuplicateIdempotencyKey_ReturnsExistingTopUp()
    {
        // Arrange
        var wallet = new Wallet { Id = 1, UserId = 10, WalletNumber = "EW1000000010", Balance = 50_000m, Status = WalletStatus.Active };
        var method = new PaymentMethod { Id = 1, Code = "QRIS", Name = "QRIS", IsActive = true };
        var existingTrx = new Transaction { Id = 99, ReferenceNo = "TOP-OLD-01", Amount = 200_000m, Status = TransactionStatus.Pending };
        var existingTopUp = new TopUpRequest
        {
            Id = 55,
            TransactionId = 99,
            WalletId = 1,
            PaymentMethodId = 1,
            Amount = 200_000m,
            Status = TopUpStatus.Pending,
            ProviderReference = "SIM-QRIS-OLD",
            IdempotencyKey = "topup-key-1",
            Transaction = existingTrx,
            Wallet = wallet,
            PaymentMethod = method
        };

        _wallets.Setup(w => w.GetByUserIdAsync(10, It.IsAny<CancellationToken>())).ReturnsAsync(wallet);
        _users.Setup(u => u.GetStatusByIdAsync(10, It.IsAny<CancellationToken>())).ReturnsAsync(UserStatus.Active);
        _paymentMethods.Setup(p => p.GetActiveByIdAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync(method);
        _topUps.Setup(t => t.GetByIdempotencyKeyAsync(1, "topup-key-1", It.IsAny<CancellationToken>())).ReturnsAsync(existingTopUp);

        var request = new CreateTopUpRequest(1, 1, 200_000m, "topup-key-1");

        // Act
        var response = await _sut.RequestAsync(request);

        // Assert
        Assert.Equal(55, response.Id);
        Assert.Equal("TOP-OLD-01", response.ReferenceNo);
        _topUps.Verify(t => t.Add(It.IsAny<TopUpRequest>()), Times.Never);
        _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ConfirmAsync_PendingTopUp_AddsBalanceAndRecordsMutation()
    {
        // Arrange
        var wallet = new Wallet { Id = 1, UserId = 10, WalletNumber = "EW1000000010", Balance = 100_000m, Status = WalletStatus.Active };
        var method = new PaymentMethod { Id = 1, Code = "BANK_TRANSFER", Name = "Bank Transfer", IsActive = true };
        var trx = new Transaction
        {
            Id = 20,
            ReferenceNo = "TOP-001",
            SenderWalletId = null,
            ReceiverWalletId = 1,
            Type = TransactionType.TopUp,
            Amount = 250_000m,
            Status = TransactionStatus.Pending
        };
        var topUp = new TopUpRequest
        {
            Id = 15,
            TransactionId = 20,
            WalletId = 1,
            PaymentMethodId = 1,
            Amount = 250_000m,
            Status = TopUpStatus.Pending,
            ExpiresAtUtc = DateTime.UtcNow.AddHours(12),
            Transaction = trx,
            Wallet = wallet,
            PaymentMethod = method
        };

        _topUps.Setup(t => t.GetForUpdateAsync(15, It.IsAny<CancellationToken>())).ReturnsAsync(topUp);
        _users.Setup(u => u.GetStatusByIdAsync(10, It.IsAny<CancellationToken>())).ReturnsAsync(UserStatus.Active);

        // Act
        var response = await _sut.ConfirmAsync(15);

        // Assert
        Assert.Equal(TopUpStatus.Paid, response.Status);
        Assert.Equal(TransactionStatus.Success, response.TransactionStatus);
        Assert.Equal(350_000m, wallet.Balance);
        Assert.Equal(350_000m, response.WalletBalance);
        _mutations.Verify(m => m.Add(It.Is<WalletMutation>(mu =>
            mu.WalletId == 1 &&
            mu.Direction == MutationDirection.In &&
            mu.BalanceBefore == 100_000m &&
            mu.BalanceAfter == 350_000m)), Times.Once);
        _dbTx.Verify(t => t.CommitAsync(It.IsAny<CancellationToken>()), Times.Once);
        _cache.Verify(c => c.RemoveAsync("wallet:info:1", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ConfirmAsync_AlreadyPaid_ThrowsConflictException()
    {
        // Arrange
        var wallet = new Wallet { Id = 1, UserId = 10, WalletNumber = "EW1000000010", Balance = 350_000m, Status = WalletStatus.Active };
        var method = new PaymentMethod { Id = 1, Code = "QRIS", Name = "QRIS", IsActive = true };
        var trx = new Transaction { Id = 20, Type = TransactionType.TopUp, ReceiverWalletId = 1, Amount = 250_000m, Status = TransactionStatus.Success };
        var topUp = new TopUpRequest
        {
            Id = 15,
            TransactionId = 20,
            WalletId = 1,
            Amount = 250_000m,
            Status = TopUpStatus.Paid,
            Transaction = trx,
            Wallet = wallet,
            PaymentMethod = method
        };

        _topUps.Setup(t => t.GetForUpdateAsync(15, It.IsAny<CancellationToken>())).ReturnsAsync(topUp);

        // Act & Assert
        await Assert.ThrowsAsync<ConflictException>(() => _sut.ConfirmAsync(15));
    }

    [Fact]
    public async Task ConfirmAsync_ExpiredTopUp_MarksExpiredAndThrowsWalletException()
    {
        // Arrange
        var wallet = new Wallet { Id = 1, UserId = 10, WalletNumber = "EW1000000010", Balance = 100_000m, Status = WalletStatus.Active };
        var method = new PaymentMethod { Id = 1, Code = "QRIS", Name = "QRIS", IsActive = true };
        var trx = new Transaction { Id = 20, Type = TransactionType.TopUp, ReceiverWalletId = 1, Amount = 250_000m, Status = TransactionStatus.Pending };
        var topUp = new TopUpRequest
        {
            Id = 15,
            TransactionId = 20,
            WalletId = 1,
            Amount = 250_000m,
            Status = TopUpStatus.Pending,
            ExpiresAtUtc = DateTime.UtcNow.AddMinutes(-5),
            Transaction = trx,
            Wallet = wallet,
            PaymentMethod = method
        };

        _topUps.Setup(t => t.GetForUpdateAsync(15, It.IsAny<CancellationToken>())).ReturnsAsync(topUp);

        // Act & Assert
        await Assert.ThrowsAsync<WalletException>(() => _sut.ConfirmAsync(15));
        Assert.Equal(TopUpStatus.Expired, topUp.Status);
        Assert.Equal(TransactionStatus.Failed, trx.Status);
        Assert.Equal(100_000m, wallet.Balance);
        _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        _dbTx.Verify(t => t.CommitAsync(It.IsAny<CancellationToken>()), Times.Once);
    }
}
