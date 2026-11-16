namespace Availync.Tests;

/// <summary>
/// xUnit collection definition ensuring all integration tests against the localdb 'availync_test'
/// run sequentially to prevent trigger state collisions and data interference.
/// </summary>
[CollectionDefinition("DatabaseIntegrationTests", DisableParallelization = true)]
public class DatabaseIntegrationTestCollection
{
}
