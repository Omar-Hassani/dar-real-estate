using RealEstate.Application.Common.Interfaces;

namespace RealEstate.Infrastructure.AI;

/// <summary>Placeholder until the AI phase: no fraud analysis (listings go to manual review).</summary>
public sealed class NullFraudDetector : IFraudDetector
{
    public Task<FraudAnalysis?> AnalyzeAsync(Guid listingId, CancellationToken ct) => Task.FromResult<FraudAnalysis?>(null);
}

/// <summary>Placeholder until the AI phase: no price estimation.</summary>
public sealed class NullPriceEstimator : IPriceEstimator
{
    public Task<PriceEstimation?> EstimateAsync(Guid listingId, CancellationToken ct) => Task.FromResult<PriceEstimation?>(null);
}
