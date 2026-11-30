using Availync.Data;
using Availync.Data.Reviews;
using Microsoft.Data.SqlClient;

namespace Availync.Tests.Reviews;

public class ReviewsRepositoryValidationTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(6)]
    [InlineData(99)]
    public async Task CreateReview_InvalidRating_IsRejectedBeforeDatabaseAccess(
        int rating)
    {
        var repository = new ReviewsRepository(
            new DatabaseMustNotBeCalledConnectionFactory());

        var command = new CreateReviewCommand(
            JobId: 1,
            CustomerUserId: 1,
            Rating: rating,
            Comment: null);

        await Assert.ThrowsAsync<ReviewRuleException>(
            () => repository.CreateAsync(command));
    }

    private sealed class DatabaseMustNotBeCalledConnectionFactory
        : ISqlConnectionFactory
    {
        public SqlConnection Create()
        {
            throw new InvalidOperationException(
                "The database must not be accessed for an invalid rating.");
        }
    }
}
