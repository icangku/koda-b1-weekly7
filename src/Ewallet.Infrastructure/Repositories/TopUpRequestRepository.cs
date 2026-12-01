using Ewallet.Application.Interfaces;
using Ewallet.Data;
using Ewallet.Domain.Entities;
using Ewallet.Infrastructure.Persistance;
using Microsoft.EntityFrameworkCore;

namespace Ewallet.Infrastructure.Repositories;

public class TopUpRequestRepository(AppDbContext db) : ITopUpRequestRepository
{
  public void Add(TopUpRequest request) => db.TopUpRequests.Add(request);

  public Task<TopUpRequest?> GetForUpdateAsync(long id, CancellationToken ct = default)
    => db.TopUpRequests
      .Include(r => r.Transaction)
      .Include(r => r.Wallet)
      .Include(r => r.PaymentMethod)
      .FirstOrDefaultAsync(r => r.Id == id, ct);

  public Task<TopUpRequest?> GetDetailAsync(long id, CancellationToken ct = default)
    => db.TopUpRequests.AsNoTracking()
      .Include(r => r.Transaction)
      .Include(r => r.Wallet)
      .Include(r => r.PaymentMethod)
      .FirstOrDefaultAsync(r => r.Id == id, ct);
  
  public Task<TopUpRequest?> GetByIdempotencyKeyAsync(long walletId, string idempotencyKey, CancellationToken ct = default)
    => db.TopUpRequests.AsNoTracking()
        .Include(t => t.Transaction)
        .Include(t => t.Wallet)
        .Include(t => t.PaymentMethod)
        .FirstOrDefaultAsync(t => t.WalletId == walletId && t.IdempotencyKey == idempotencyKey, ct);
}
