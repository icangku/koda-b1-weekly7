using System.ComponentModel.DataAnnotations;
using Ewallet.Domain.Entities;

namespace Ewallet.Application.Dtos.Transfers;

public record TransferRequest(
    [Range(1, long.MaxValue)] long SenderWalletId,
    [Required] string ReceiverWalletNumber,
    decimal Amount,
    [StringLength(255)] string? Description,
    string? SenderRowVersion,
    string? IdempotencyKey = null);

public record TransferResponse(
    long TransactionId,
    string ReferenceNo,
    string SenderWalletNumber,
    string ReceiverWalletNumber,
    decimal Amount,
    TransactionStatus Status,
    decimal SenderBalanceBefore,
    decimal SenderBalanceAfter,
    DateTime CompletedAtUtc);
