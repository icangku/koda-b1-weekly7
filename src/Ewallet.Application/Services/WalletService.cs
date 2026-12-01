using Ewallet.Application.Dtos.Common;
using Ewallet.Application.Dtos.History;
using Ewallet.Application.Dtos.Wallets;
using Ewallet.Application.Exceptions;
using Ewallet.Application.Interfaces;

namespace Ewallet.Application.Services;

public interface IWalletService
{
    Task<WalletResponse> GetInfoAsync(long walletId, CancellationToken ct = default);
    Task<WalletResponse> GetMyWalletAsync(CancellationToken ct = default);
    Task<PagedResponse<TransactionResponse>> GetTransactionsAsync(long walletId, HistoryQuery query, CancellationToken ct = default);
    Task<PagedResponse<MutationResponse>> GetMutationsAsync(long walletId, HistoryQuery query, CancellationToken ct = default);
}

public class WalletService(
    IWalletRepository wallets,
    ITransactionRepository transactions,
    IWalletMutationRepository mutations,
    ICurrentUser currentUser,
    ICacheService cache) : IWalletService
{
    private static readonly string[] SortFields = ["createdAt", "amount"];
    private static readonly string[] SortDirs = ["asc", "desc"];
    private static string CacheKey(long walletId) => $"wallet:info:{walletId}";

    public async Task<WalletResponse> GetInfoAsync(long walletId, CancellationToken ct = default)
    {
        await EnsureCanAccessWalletAsync(walletId, ct);
        return await GetCachedInfoAsync(walletId, ct);
    }

    public async Task<PagedResponse<TransactionResponse>> GetTransactionsAsync(long walletId, HistoryQuery query, CancellationToken ct = default)
    {
        await EnsureCanAccessWalletAsync(walletId, ct);
        await EnsureValidAsync(walletId, query, ct);
        return await transactions.GetHistoryAsync(walletId, query, ct);
    }

    public async Task<PagedResponse<MutationResponse>> GetMutationsAsync(long walletId, HistoryQuery query, CancellationToken ct = default)
    {
        await EnsureCanAccessWalletAsync(walletId, ct);
        await EnsureValidAsync(walletId, query, ct);
        return await mutations.GetHistoryAsync(walletId, query, ct);
    }

    private async Task EnsureValidAsync(long walletId, HistoryQuery q, CancellationToken ct)
    {
        if (!SortFields.Contains(q.SortBy, StringComparer.OrdinalIgnoreCase))
            throw new WalletException("sortBy harus salah satu dari: createdAt, amount.");
        if (!SortDirs.Contains(q.SortDir, StringComparer.OrdinalIgnoreCase))
            throw new WalletException("sortDir harus asc atau desc.");
        if (q.From is { } from && q.To is { } to && from > to)
            throw new WalletException("Parameter from tidak boleh lebih besar dari to.");
        if (!await wallets.ExistsAsync(walletId, ct)) throw new WalletNotFoundException();
    }
    private async Task EnsureCanAccessWalletAsync(long walletId, CancellationToken ct)
    {
        if (currentUser.IsAdmin) return;

        var userId = currentUser.UserId ?? throw new UnauthorizedException();
        var wallet = await wallets.GetByIdAsync(walletId, ct) ?? throw new WalletNotFoundException();

        if (wallet.UserId != userId)
            throw new UnauthorizedException("Anda tidak memiliki akses ke wallet ini.");
    }
    public async Task<WalletResponse> GetMyWalletAsync(CancellationToken ct = default)
    {
        var userId = currentUser.UserId ?? throw new UnauthorizedException();
        var wallet = await wallets.GetByUserIdAsync(userId, ct) ?? throw new WalletNotFoundException();
        return await GetCachedInfoAsync(wallet.Id, ct);
    }

    private async Task<WalletResponse> GetCachedInfoAsync(long walletId, CancellationToken ct)
    {
        var key = CacheKey(walletId);
        var cached = await cache.GetAsync<WalletResponse>(key, ct);
        if (cached is not null) return cached;

        var info = await wallets.GetInfoAsync(walletId, ct) ?? throw new WalletNotFoundException();
        await cache.SetAsync(key, info, TimeSpan.FromMinutes(2), ct);
        return info;
    }
}
