using System.Collections.Concurrent;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Ewallet.Application.Interfaces;
using Ewallet.Domain.Entities;
using Ewallet.Infrastructure.Identity;
using Ewallet.Infrastructure.Persistance;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Ewallet.IntegrationTests;

public class CustomWebApplicationFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string _dbName = $"EwalletTestDb_{Guid.NewGuid():N}";

    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", "Server=(localdb)\\mssqllocaldb;Database=EwalletTesting;Trusted_Connection=True;");
        builder.UseSetting("ConnectionStrings:Redis", "localhost:6379");
        builder.UseSetting("Jwt:Issuer", "Ewallet.Api.Testing");
        builder.UseSetting("Jwt:Audience", "Ewallet.Client.Testing");
        builder.UseSetting("Jwt:Key", "SuperSecretTestingJwtKeyAtLeast32CharsLong!");
        builder.UseSetting("Jwt:ExpiryMinutes", "60");
        builder.UseSetting("Jwt:RefreshTokenExpiryDays", "7");

        builder.ConfigureAppConfiguration((_, config) =>
        {
            var testConfigPath = Path.Combine(AppContext.BaseDirectory, "appsettings.Testing.json");
            config.AddJsonFile(testConfigPath, optional: false);
        });

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<AppDbContext>();

            services.AddDbContext<AppDbContext>(options =>
                options.UseInMemoryDatabase(_dbName)
                       .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));

            services.RemoveAll<ICacheService>();
            services.AddSingleton<ICacheService, FakeCacheService>();
        });
    }

    public async Task InitializeAsync()
    {
        using var scope = Services.CreateScope();
        var sp = scope.ServiceProvider;

        var db = sp.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();

        var roleManager = sp.GetRequiredService<RoleManager<IdentityRole<long>>>();
        var userManager = sp.GetRequiredService<UserManager<ApplicationUser>>();

        var rolePermissions = new Dictionary<string, string[]>
        {
            ["ADMIN"] = ["users.read", "users.manage", "auditlogs.read"],
            ["CUSTOMER"] = ["wallet.read", "wallet.transact"]
        };

        foreach (var (roleName, permissions) in rolePermissions)
        {
            var role = await roleManager.FindByNameAsync(roleName);
            if (role is null)
            {
                role = new IdentityRole<long>(roleName);
                await roleManager.CreateAsync(role);
            }

            var existingClaims = await roleManager.GetClaimsAsync(role);
            foreach (var perm in permissions)
            {
                if (!existingClaims.Any(c => c.Type == "permission" && c.Value == perm))
                    await roleManager.AddClaimAsync(role, new Claim("permission", perm));
            }
        }

        if (await userManager.FindByEmailAsync("admin@test.com") is null)
        {
            var admin = new ApplicationUser
            {
                FullName = "Test Admin",
                UserName = "admin",
                Email = "admin@test.com",
                EmailConfirmed = true,
                Status = UserStatus.Active,
                CreatedAtUtc = DateTime.UtcNow
            };
            await userManager.CreateAsync(admin, "Admin123!");
            await userManager.AddToRoleAsync(admin, "ADMIN");
        }

        if (!await db.PaymentMethods.AnyAsync())
        {
            db.PaymentMethods.Add(new PaymentMethod
            {
                Code = "QRIS",
                Name = "QRIS",
                ProviderName = "Simulated QRIS",
                IsActive = true,
                CreatedAtUtc = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }
    }

    public new Task DisposeAsync() => Task.CompletedTask;
}

internal sealed class FakeCacheService : ICacheService
{
    private readonly ConcurrentDictionary<string, string> _store = new();

    public Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
    {
        if (_store.TryGetValue(key, out var json))
            return Task.FromResult(JsonSerializer.Deserialize<T>(json));

        return Task.FromResult(default(T?));
    }

    public Task SetAsync<T>(string key, T value, TimeSpan? expiry = null, CancellationToken ct = default)
    {
        _store[key] = JsonSerializer.Serialize(value);
        return Task.CompletedTask;
    }

    public Task RemoveAsync(string key, CancellationToken ct = default)
    {
        _store.TryRemove(key, out _);
        return Task.CompletedTask;
    }
}
