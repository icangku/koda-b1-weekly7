using Ewallet.Application.Common;
using Ewallet.Application.Dtos.Transfers;
using Ewallet.Application.Exceptions;
using Ewallet.Application.Interfaces;
using Ewallet.Application.Services;
using Ewallet.Application.Utils;
using Ewallet.Domain.Entities;
using Microsoft.Extensions.Logging;

namespace Ewallet.Application.Services;

public interface ITransferService
{
  Task<Result<TransferResponse>> TransferAsync(TransferRequest request, bool simulateFailure = false, CancellationToken ct = default);
}

public class TransferService(
    IWalletRepository wallets,
    IUserRepository users,
    ITransactionRepository transactions,
    IAuditLogService audit,
    IUnitOfWork uow,
    ICacheService cache,
    ILogger<TransferService> logger) : ITransferService
{

  private readonly ILogger<TransferService> _logger = logger;
  public async Task<Result<TransferResponse>> TransferAsync(TransferRequest request, bool simulateFailure = false, CancellationToken ct = default)
  {
    Wallet? sender = null;
    try
    {
      await using var dbTx = await uow.BeginTransactionAsync(ct);

      sender = await wallets.GetByIdAsync(request.SenderWalletId, ct)
        ?? throw new WalletNotFoundException("Wallet pengirim tidak ditemukan.");

      if (!string.IsNullOrWhiteSpace(request.SenderRowVersion))
      {
        var expected = new byte[8];
        if (!Convert.TryFromBase64String(request.SenderRowVersion, expected, out var written) || written != 8)
        {
          _logger.LogWarning("Concurrency conflict saat transfer dari WalletId {SenderWalletId} ke WalletId {ReceiverWalletNumber}", request.SenderWalletId, request.ReceiverWalletNumber);
          return Result<TransferResponse>.Fail("ROWVERSION_INVALID", "Row Version Duplikat.");
        }
        wallets.SetExpectedRowVersion(sender, expected);
      }

      var receiverNumber = request.ReceiverWalletNumber?.Trim();
      if (string.IsNullOrEmpty(receiverNumber)) {
        _logger.LogWarning("Wallet penerima tidak ditemukan");
        throw new WalletNotFoundException("Wallet penerima tidak ditemukan.");
      }
      var receiver = await wallets.GetByWalletNumberAsync(receiverNumber, ct) ?? throw new WalletNotFoundException("Wallet penerima tidak ditemukan.");

      if (sender.Id == receiver.Id) throw new SelfTransferException();
      var ownerStatusReceiver = await users.GetStatusByIdAsync(receiver.UserId, ct) ?? throw new UserNotFoundException();
      var ownerStatusSender = await users.GetStatusByIdAsync(sender.UserId, ct) ?? throw new UserNotFoundException();
      WalletGuard.EnsureValidAmount(request.Amount);
      WalletGuard.EnsureActive(sender, ownerStatusSender, "pengirim");
      WalletGuard.EnsureActive(receiver, ownerStatusReceiver, "penerima");

      if (sender.Balance < request.Amount)
      {
        _logger.LogInformation("Memulai transfer {UserId} ke Wallet {ReceiverWalletNumber} sebesar {Amount}", sender.Id, request.ReceiverWalletNumber, request.Amount);
        return Result<TransferResponse>.Fail("INSUFFICIENT_BALANCE", "Saldo tidak mencukupi.");
      }

      var now = DateTime.UtcNow;
      var idempotencyKey = string.IsNullOrWhiteSpace(request.IdempotencyKey) ? null : request.IdempotencyKey.Trim();

      if (idempotencyKey is not null)
      {
        var existingTrx = await transactions.GetByIdempotencyKeyAsync(sender.Id, idempotencyKey, ct);
        if (existingTrx is not null)
        {
          _logger.LogInformation("Duplicate transfer request untuk IdempotencyKey {IdempotencyKey}", idempotencyKey);
          return Result<TransferResponse>.Ok(new TransferResponse(
            existingTrx.Id,
            existingTrx.ReferenceNo,
            sender.WalletNumber,
            receiver.WalletNumber,
            existingTrx.Amount,
            existingTrx.Status,
            sender.Balance,
            sender.Balance,
            existingTrx.CompletedAtUtc ?? existingTrx.CreatedAtUtc));
        }
      }

      var senderBefore = sender.Balance;
      var receiverBefore = receiver.Balance;
      sender.Balance -= request.Amount;
      receiver.Balance += request.Amount;
      sender.UpdatedAtUtc = receiver.UpdatedAtUtc = now;

      var trx = new Transaction
      {
        ReferenceNo = ReferenceNumber.New("TRF", now),
        SenderWalletId = sender.Id,
        ReceiverWalletId = receiver.Id,
        Type = TransactionType.Transfer,
        Amount = request.Amount,
        Status = TransactionStatus.Success,
        Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
        IdempotencyKey = idempotencyKey,
        CreatedAtUtc = now,
        CompletedAtUtc = now,
        Mutations =
        [
          new WalletMutation { WalletId = sender.Id, Direction = MutationDirection.Out, Amount = request.Amount,
            BalanceBefore = senderBefore, BalanceAfter = sender.Balance, CreatedAtUtc = now },
          new WalletMutation { WalletId = receiver.Id, Direction = MutationDirection.In, Amount = request.Amount,
            BalanceBefore = receiverBefore, BalanceAfter = receiver.Balance, CreatedAtUtc = now },
        ],
      };
      transactions.Add(trx);

      await uow.SaveChangesAsync(ct);

      audit.Record(new AuditEntry(AuditActions.TransferCreated, AuditOutcome.Success, nameof(Transaction), trx.Id.ToString(),
        sender.UserId, trx.Id,
        $"Transfer {trx.ReferenceNo} sebesar {CurrencyFormatter.Rupiah(trx.Amount)} dari {sender.WalletNumber} ke {receiver.WalletNumber}."));
      await uow.SaveChangesAsync(ct);

      if (simulateFailure) throw new SimulatedFailureException();

      await dbTx.CommitAsync(ct);
      await cache.RemoveAsync($"wallet:info:{sender.Id}", ct);
      await cache.RemoveAsync($"wallet:info:{receiver.Id}", ct);
      _logger.LogInformation("Transfer {ReferenceNo} berhasil: SenderId {SenderId} -> WalletNumberId {WalletNumberId}", trx.ReferenceNo, trx.SenderWalletId, trx.ReceiverWalletId);

      var tfResponse = new TransferResponse(trx.Id, trx.ReferenceNo, sender.WalletNumber, receiver.WalletNumber, trx.Amount,
        trx.Status, senderBefore, sender.Balance, now);
      
      return Result<TransferResponse>.Ok(tfResponse);
    }
    catch (WalletException ex)
    {
      await LogRejectedAsync(sender, request, AuditOutcome.Rejected, ex.Message);
      throw;
    }
    catch (ConcurrencyConflictException)
    {
      await LogRejectedAsync(sender, request, AuditOutcome.Failed, "Konflik concurrency: saldo wallet diubah proses lain. Transfer dibatalkan.");
      throw;
    }
    catch (SimulatedFailureException ex)
    {
      await LogRejectedAsync(sender, request, AuditOutcome.Failed, ex.Message);
      throw;
    }
    catch (DataConstraintException)
    {
      await LogRejectedAsync(sender, request, AuditOutcome.Failed, "Transfer ditolak oleh constraint database dan dibatalkan.");
      throw;
    }
  }

  private Task LogRejectedAsync(Wallet? sender, TransferRequest request, AuditOutcome outcome, string reason){
    _logger.LogWarning("Pengirim {Sender} ke Penerima {Receiver} Amount {Amount} - Alasan : {Reason}", sender?.WalletNumber ?? request.SenderWalletId.ToString(), request.ReceiverWalletNumber, request.Amount, reason);
    return audit.RecordIndependentAsync(new AuditEntry(
      AuditActions.TransferRejected, outcome, nameof(Wallet), request.SenderWalletId.ToString(),
      sender?.UserId, null,
      $"Transfer {CurrencyFormatter.Rupiah(request.Amount)} ke {Truncate(request.ReceiverWalletNumber, 30)} ditolak: {reason}"));
  }

  private static string Truncate(string? s, int max) => s is null ? "-" : s.Length <= max ? s : s[..max];
}
