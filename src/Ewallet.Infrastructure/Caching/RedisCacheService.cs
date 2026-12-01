using System.Text.Json;
using Ewallet.Application.Interfaces;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;

namespace Ewallet.Infrastructure.Caching;

public sealed class RedisCacheService(
    IDistributedCache cache,
    ILogger<RedisCacheService> logger) : ICacheService
{
  public async Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
  {
    try
    {
      var json = await cache.GetStringAsync(key, ct);
      return json is null ? default : JsonSerializer.Deserialize<T>(json);
    }
    catch (Exception ex)
    {
      logger.LogWarning(ex, "Redis GET gagal untuk key {CacheKey}, fallback ke database.", key);
      return default;
    }
  }

  public async Task SetAsync<T>(string key, T value, TimeSpan? expiry = null, CancellationToken ct = default)
  {
    try
    {
      var options = new DistributedCacheEntryOptions
      {
          AbsoluteExpirationRelativeToNow = expiry ?? TimeSpan.FromMinutes(5)
      };
      var json = JsonSerializer.Serialize(value);
      await cache.SetStringAsync(key, json, options, ct);
    }
    catch (Exception ex)
    {
      logger.LogWarning(ex, "Redis SET gagal untuk key {CacheKey}.", key);
    }
  }

  public async Task RemoveAsync(string key, CancellationToken ct = default)
  {
    try
    {
      await cache.RemoveAsync(key, ct);
    }
    catch (Exception ex)
    {
      logger.LogWarning(ex, "Redis REMOVE gagal untuk key {CacheKey}.", key);
    }
  }
}