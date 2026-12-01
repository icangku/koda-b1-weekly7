using Ewallet.Application.Dtos.PaymentMethods;
using Ewallet.Application.Interfaces;

namespace Ewallet.Application.Services;

public interface IPaymentMethodService
{
    Task<List<PaymentMethodResponse>> GetActiveAsync(CancellationToken ct = default);
}
public class PaymentMethodService(IPaymentMethodRepository repo, ICacheService cache) : IPaymentMethodService
{
    private const string CacheKey = "payment-methods:active";

    public async Task<List<PaymentMethodResponse>> GetActiveAsync(CancellationToken ct = default)
    {
        var cached = await cache.GetAsync<List<PaymentMethodResponse>>(CacheKey, ct);
        if (cached is not null) return cached;

        var items = await repo.GetActiveAsync(ct);
        await cache.SetAsync(CacheKey, items, TimeSpan.FromMinutes(10), ct);
        return items;
    }
}