namespace Availync.Data.Availability;

public interface IAvailabilityRepository
{
    Task<IReadOnlyList<WeeklyRuleDto>> GetRulesAsync(int providerUserId, CancellationToken cancellationToken = default);
    Task ReplaceRulesAsync(int providerUserId, IReadOnlyCollection<WeeklyRuleDto> rules, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AvailabilityExceptionDto>> GetExceptionsAsync(int providerUserId, DateTime? fromUtc = null, DateTime? toUtc = null, CancellationToken cancellationToken = default);
    Task<int> AddExceptionAsync(int providerUserId, CreateAvailabilityExceptionCommand command, CancellationToken cancellationToken = default);
    Task<bool> DeleteExceptionAsync(int providerUserId, int exceptionId, CancellationToken cancellationToken = default);
    Task<ProviderAvailabilityDto?> GetAvailabilityAsync(int providerUserId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default);
}
