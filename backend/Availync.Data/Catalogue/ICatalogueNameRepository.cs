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

    Task<IReadOnlyDictionary<int, IReadOnlyList<CatalogueName>>>
        GetActiveSkillsByCategoryAsync(
            CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CatalogueName>>
        GetActiveAreasAsync(
            CancellationToken cancellationToken = default);
}

// Defines read operations for active categories, skills, batched category-skill maps, and areas.
