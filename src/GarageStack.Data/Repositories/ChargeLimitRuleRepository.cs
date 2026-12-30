using GarageStack.Core.Interfaces;
using GarageStack.Core.Models;
using GarageStack.Data.Extensions;
using Microsoft.EntityFrameworkCore;

namespace GarageStack.Data.Repositories;

public class ChargeLimitRuleRepository(AppDbContext db) : IChargeLimitRuleRepository
{
    private const int MaxAttempts = 3;

    public Task<ChargeLimitRule?> GetAsync(int vehicleId, CancellationToken ct = default) =>
        db.ChargeLimitRules.AsNoTracking().FirstOrDefaultAsync(r => r.VehicleId == vehicleId, ct);

    public async Task<ChargeLimitRule> SaveAsync(
        int vehicleId, Action<ChargeLimitRule> change, CancellationToken ct = default)
    {
        for (var attempt = 1; ; attempt++)
        {
            var rule = await db.ChargeLimitRules.FirstOrDefaultAsync(r => r.VehicleId == vehicleId, ct);
            if (rule is null)
            {
                rule = new ChargeLimitRule { VehicleId = vehicleId };
                db.ChargeLimitRules.Add(rule);
            }

            change(rule);
            rule.Version++;
            try
            {
                await db.SaveChangesAsync(ct);
                return rule;
            }
            catch (DbUpdateConcurrencyException) when (attempt < MaxAttempts)
            {
                db.ChangeTracker.Clear();
            }
            catch (DbUpdateException ex) when (attempt < MaxAttempts && ex.IsUniqueViolation())
            {
                db.ChangeTracker.Clear();
            }
        }
    }
}
