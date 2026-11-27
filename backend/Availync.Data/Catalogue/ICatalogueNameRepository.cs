
namespace Availync.Data.Catalogue;

public interface ICatalogueNameRepository
{
    Task<IReadOnlyList<CatalogueName>>
        GetActiveCategoriesAsync(
            CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CatalogueName>>
        GetActiveSkillsForCategoryAsync(
            int categoryId,
            CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CatalogueName>>
        GetActiveAreasAsync(
            CancellationToken cancellationToken = default);
}
